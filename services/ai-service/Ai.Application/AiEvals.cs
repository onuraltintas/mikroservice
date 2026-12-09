using System.Text.Json;
using Ai.Domain;

namespace Ai.Application;

// ----- Evaluation sets and the publish gate (ADR-005 decision 8, A2) -----

public sealed record EvalCaseRequest(string Name, Dictionary<string, string>? Variables, string? MustContain, string? MustNotContain, bool IsActive = true);

public sealed record EvalCaseResponse(Guid Id, string Name, IReadOnlyDictionary<string, string> Variables, IReadOnlyList<string> MustContain,
    IReadOnlyList<string> MustNotContain, bool IsActive);

public sealed record EvalCaseResult(string Name, bool Passed, IReadOnlyList<string> Problems);

/// <param name="CurrentText">False when the prompt was edited after this run: the result no longer opens the gate.</param>
public sealed record EvalRunResponse(Guid Id, int PromptVersion, DateTimeOffset At, int Total, int Passed, bool AllPassed, bool CurrentText, string Model,
    IReadOnlyList<EvalCaseResult> Cases);

public interface IAiEvalStore
{
    Task<AiUse?> FindUseAsync(Guid useId, CancellationToken cancellationToken);
    Task<AiPromptVersion?> FindPromptAsync(Guid useId, int version, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiEvalCase>> CasesAsync(Guid useId, CancellationToken cancellationToken);
    Task<AiEvalCase?> FindCaseAsync(Guid useId, Guid caseId, CancellationToken cancellationToken);
    void Add(AiEvalCase item);
    void Remove(AiEvalCase item);
    void Add(AiEvalRun run);
    Task<AiEvalRun?> LatestRunAsync(Guid useId, int version, CancellationToken cancellationToken);
    Task SaveAsync(CancellationToken cancellationToken);
}

public interface IAiEvals
{
    Task<IReadOnlyList<EvalCaseResponse>> ListAsync(Guid useId, CancellationToken cancellationToken);
    Task<EvalCaseResponse> SaveAsync(Guid useId, Guid? caseId, EvalCaseRequest request, CancellationToken cancellationToken);
    Task DeleteAsync(Guid useId, Guid caseId, CancellationToken cancellationToken);
    Task<EvalRunResponse> RunAsync(Guid useId, int version, Guid? by, CancellationToken cancellationToken);
    Task<EvalRunResponse?> LatestAsync(Guid useId, int version, CancellationToken cancellationToken);
    /// <summary>ADR-005 decision 8: the admin always may; an editor only when the prompt is not locked and its current text passed every example.</summary>
    Task EnsureMayPublishAsync(Guid useId, int version, bool isAdmin, CancellationToken cancellationToken);
    /// <summary>A locked prompt is the admin's alone.</summary>
    Task EnsureMayEditAsync(Guid useId, bool isAdmin, CancellationToken cancellationToken);
}

public sealed class AiEvals(IAiEvalStore store, IAiCompletions completions, TimeProvider clock) : IAiEvals
{
    public const string Caller = "ai-eval";
    public const int MaxCases = 50;

    public async Task<IReadOnlyList<EvalCaseResponse>> ListAsync(Guid useId, CancellationToken cancellationToken) =>
        (await store.CasesAsync(useId, cancellationToken)).Select(ToResponse).ToList();

    public async Task<EvalCaseResponse> SaveAsync(Guid useId, Guid? caseId, EvalCaseRequest request, CancellationToken cancellationToken)
    {
        _ = await store.FindUseAsync(useId, cancellationToken) ?? throw AiProblem.NotFound("Ai.UseUnknown", "Kullanım alanı bulunamadı.");
        var variables = JsonSerializer.Serialize(request.Variables ?? []);
        AiEvalCase item;
        if (caseId is { } id)
        {
            item = await store.FindCaseAsync(useId, id, cancellationToken) ?? throw AiProblem.NotFound("Ai.EvalUnknown", "Örnek bulunamadı.");
            item.Change(request.Name, variables, request.MustContain, request.MustNotContain, request.IsActive);
        }
        else
        {
            if ((await store.CasesAsync(useId, cancellationToken)).Count >= MaxCases) throw AiProblem.Invalid("Ai.EvalTooMany", $"Bir kullanım alanında en çok {MaxCases} örnek olabilir.");
            item = AiEvalCase.Create(useId, request.Name, variables, request.MustContain, request.MustNotContain, clock.GetUtcNow());
            if (!request.IsActive) item.Change(item.Name, item.VariablesJson, item.MustContain, item.MustNotContain, false);
            store.Add(item);
        }
        await store.SaveAsync(cancellationToken);
        return ToResponse(item);
    }

    public async Task DeleteAsync(Guid useId, Guid caseId, CancellationToken cancellationToken)
    {
        var item = await store.FindCaseAsync(useId, caseId, cancellationToken) ?? throw AiProblem.NotFound("Ai.EvalUnknown", "Örnek bulunamadı.");
        store.Remove(item);
        await store.SaveAsync(cancellationToken);
    }

    public async Task<EvalRunResponse> RunAsync(Guid useId, int version, Guid? by, CancellationToken cancellationToken)
    {
        var use = await store.FindUseAsync(useId, cancellationToken) ?? throw AiProblem.NotFound("Ai.UseUnknown", "Kullanım alanı bulunamadı.");
        var prompt = await store.FindPromptAsync(useId, version, cancellationToken) ?? throw AiProblem.NotFound("Ai.PromptUnknown", "İstem sürümü bulunamadı.");
        var cases = (await store.CasesAsync(useId, cancellationToken)).Where(item => item.IsActive).ToList();
        if (cases.Count == 0) throw AiProblem.Invalid("Ai.EvalEmpty", "Ölçüm için en az bir açık örnek gerekli.");
        var results = new List<EvalCaseResult>();
        var model = "";
        foreach (var item in cases)
        {
            try
            {
                var variables = JsonSerializer.Deserialize<Dictionary<string, string>>(item.VariablesJson) ?? [];
                // The engine checks the output contract itself; an answer that breaks it fails the example.
                var answer = await completions.CompleteAsync(Caller, use.Key, new CompleteRequest(variables, null, null, DataClass.D0, null, null, null), null,
                    cancellationToken, new CompletionOptions(prompt, AnyCaller: true));
                model = answer.Model;
                var problems = item.Check(answer.Text);
                results.Add(new EvalCaseResult(item.Name, problems.Count == 0, problems));
            }
            catch (AiProblem problem)
            {
                results.Add(new EvalCaseResult(item.Name, false, [problem.Message]));
            }
        }
        var run = AiEvalRun.Record(prompt, results.Count, results.Count(result => result.Passed), model, JsonSerializer.Serialize(results, AiJobs.Json), by, clock.GetUtcNow());
        store.Add(run);
        await store.SaveAsync(cancellationToken);
        return ToResponse(run, prompt);
    }

    public async Task<EvalRunResponse?> LatestAsync(Guid useId, int version, CancellationToken cancellationToken)
    {
        var prompt = await store.FindPromptAsync(useId, version, cancellationToken) ?? throw AiProblem.NotFound("Ai.PromptUnknown", "İstem sürümü bulunamadı.");
        var run = await store.LatestRunAsync(useId, version, cancellationToken);
        return run is null ? null : ToResponse(run, prompt);
    }

    public async Task EnsureMayPublishAsync(Guid useId, int version, bool isAdmin, CancellationToken cancellationToken)
    {
        if (isAdmin) return;
        await EnsureMayEditAsync(useId, false, cancellationToken);
        var prompt = await store.FindPromptAsync(useId, version, cancellationToken) ?? throw AiProblem.NotFound("Ai.PromptUnknown", "İstem sürümü bulunamadı.");
        // Rolling back to an old version is the admin's; an editor publishes the draft they measured.
        if (prompt.Status != PromptStatus.Draft) throw AiProblem.Forbidden("Ai.PublishAdminOnly", "Eski bir sürüme yalnız yönetici dönebilir.");
        var run = await store.LatestRunAsync(useId, version, cancellationToken);
        if (run is null || !run.Allows(prompt))
            throw AiProblem.Forbidden("Ai.EvalRequired", "Bu taslağın şimdiki metni ölçümden geçmedi. Ölçümü çalıştırın; bütün örnekler geçerse yayımlayabilirsiniz.");
    }

    public async Task EnsureMayEditAsync(Guid useId, bool isAdmin, CancellationToken cancellationToken)
    {
        if (isAdmin) return;
        var use = await store.FindUseAsync(useId, cancellationToken) ?? throw AiProblem.NotFound("Ai.UseUnknown", "Kullanım alanı bulunamadı.");
        if (use.PromptLocked) throw AiProblem.Forbidden("Ai.PromptLocked", "Bu istemi yönetici kilitledi; değiştirilemez ve yayımlanamaz.");
    }

    private static EvalCaseResponse ToResponse(AiEvalCase item) => new(item.Id, item.Name, JsonSerializer.Deserialize<Dictionary<string, string>>(item.VariablesJson) ?? [],
        Lines(item.MustContain), Lines(item.MustNotContain), item.IsActive);

    private static EvalRunResponse ToResponse(AiEvalRun run, AiPromptVersion prompt) => new(run.Id, run.PromptVersion, run.At, run.Total, run.Passed, run.AllPassed,
        run.PromptHash == AiEvalRun.HashOf(prompt), run.ModelName, JsonSerializer.Deserialize<List<EvalCaseResult>>(run.DetailsJson, AiJobs.Json) ?? []);

    private static string[] Lines(string list) => list.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}
