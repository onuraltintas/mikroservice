using System.Text.Json;
using Ai.Application;
using Ai.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using static Ai.IntegrationTests.Unit.CompletionEngineTests;

namespace Ai.IntegrationTests.Unit;

/// <summary>ADR-005 A2: queue priority and budget shares in the engine, jobs, the evaluation gate and the verifiers.</summary>
public sealed class JobsEvalsVerifiersTests
{
    private sealed class MemoryJobs : IAiJobStore
    {
        public List<AiJob> Items = [];
        public UsageAverage Average = new(0, 0, 0);
        public Task<AiJob> AddAsync(AiJob job, CancellationToken cancellationToken)
        {
            var existing = Items.FirstOrDefault(item => item.CallerService == job.CallerService && item.IdempotencyKey == job.IdempotencyKey);
            if (existing is null) Items.Add(job);
            return Task.FromResult(existing ?? job);
        }
        public Task<AiJob?> FindAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Items.FirstOrDefault(item => item.Id == id));
        public Task<AiJob?> ClaimNextAsync(bool allowBatch, DateTimeOffset now, CancellationToken cancellationToken)
        {
            var next = Items.Where(item => item.Status == JobStatus.Queued && (allowBatch || item.Priority == JobPriority.Live))
                .OrderBy(item => item.Priority == JobPriority.Live ? 0 : 1).ThenBy(item => item.CreatedAt).FirstOrDefault();
            next?.Start(now);
            return Task.FromResult(next);
        }
        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlyList<AiJob>> ListAsync(JobStatus? status, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiJob>>(Items.Where(item => status is null || item.Status == status).Take(take).ToList());
        public Task<IReadOnlyList<AiJob>> FinishedAfterAsync(string callerService, DateTimeOffset after, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiJob>>(Items.Where(item => item.CallerService == callerService && item.FinishedAt > after).Take(take).ToList());
        public Task<IReadOnlyList<AiJob>> UnpublishedAsync(int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiJob>>(Items.Where(item => item.FinishedAt is not null && item.EventPublishedAt is null).ToList());
        public Task<int> CountAsync(JobStatus status, CancellationToken cancellationToken) => Task.FromResult(Items.Count(item => item.Status == status));
        public Task<int> RequeueRunningAsync(CancellationToken cancellationToken)
        {
            var running = Items.Where(item => item.Status == JobStatus.Running).ToList();
            running.ForEach(item => item.Requeue());
            return Task.FromResult(running.Count);
        }
        public Task<UsageAverage> AverageAsync(string useKey, Guid modelId, int lastCalls, CancellationToken cancellationToken) => Task.FromResult(Average);
    }

    private sealed class RecordingEvents : IJobEvents
    {
        public bool Down;
        public List<(Guid Id, JobStatus Status)> Sent = [];
        public Task PublishAsync(AiJob job, CancellationToken cancellationToken)
        {
            if (Down) throw new InvalidOperationException("broker is down");
            Sent.Add((job.Id, job.Status));
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryEvals(FakeStore world) : IAiEvalStore
    {
        public List<AiEvalCase> Cases = [];
        public List<AiEvalRun> Runs = [];
        public List<AiPromptVersion> Prompts = [];
        public Task<AiUse?> FindUseAsync(Guid useId, CancellationToken cancellationToken) => Task.FromResult(world.Use?.Id == useId ? world.Use : null);
        public Task<AiPromptVersion?> FindPromptAsync(Guid useId, int version, CancellationToken cancellationToken) =>
            Task.FromResult(Prompts.FirstOrDefault(item => item.UseId == useId && item.Version == version));
        public Task<IReadOnlyList<AiEvalCase>> CasesAsync(Guid useId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AiEvalCase>>(Cases.Where(item => item.UseId == useId).ToList());
        public Task<AiEvalCase?> FindCaseAsync(Guid useId, Guid caseId, CancellationToken cancellationToken) => Task.FromResult(Cases.FirstOrDefault(item => item.Id == caseId));
        public void Add(AiEvalCase item) => Cases.Add(item);
        public void Remove(AiEvalCase item) => Cases.Remove(item);
        public void Add(AiEvalRun run) => Runs.Add(run);
        public Task<AiEvalRun?> LatestRunAsync(Guid useId, int version, CancellationToken cancellationToken) =>
            Task.FromResult(Runs.LastOrDefault(item => item.UseId == useId && item.PromptVersion == version));
        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static AiJobs Jobs(MemoryJobs jobs, FakeStore store, IChatModel chat, IJobEvents events, LocalLoad load) =>
        new(jobs, store, Engine(store, chat, load: load), events, load, new AiOptions(), new FixedClock(), NullLogger<AiJobs>.Instance);

    private static SubmitJobRequest Submit(JobPriority? priority = null, string? correlation = null) => new("content.question-draft", Request(), priority, correlation);

    // ----- Engine: queue and budget share -----

    [Fact]
    public async Task When_our_server_is_busy_an_auto_request_goes_to_the_cloud_first_and_a_local_one_still_waits_for_our_server()
    {
        var (store, _, _) = World();
        var load = new LocalLoad();
        var slots = Enumerable.Range(0, 4).Select(_ => load.Enter()).ToList();
        var chat = new FakeChat(_ => new ChatResult(Good, 10, 5, 0, null));
        Assert.Equal("Claude", (await Engine(store, chat, load: load).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None)).Model);
        Assert.Equal("Qwen", (await Engine(store, chat, load: load).CompleteAsync("content", "content.question-draft", Request(RouteMode.Local), null, CancellationToken.None)).Model);

        slots.ForEach(slot => slot.Dispose());
        slots[0].Dispose();
        Assert.Equal(0, load.InFlight);
        Assert.Equal("Qwen", (await Engine(store, chat, load: load).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None)).Model);
        // The call itself holds a slot only while it runs.
        Assert.Equal(0, load.InFlight);
    }

    [Fact]
    public async Task The_panel_budget_replaces_the_deployment_default_and_a_use_can_have_its_own_share()
    {
        var (store, _, _) = World();
        var chat = new FakeChat(_ => new ChatResult(Good, 10, 5, 0, null));
        store.ApiCost = 500m;
        store.Settings = AiSettings.Default(10_000m);
        store.Settings.Change(400m, 4, 2, null, Now);
        Assert.Equal("Ai.BudgetSpent", (await Assert.ThrowsAsync<AiProblem>(() =>
            Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(RouteMode.Api), null, CancellationToken.None))).Code);

        store.Settings.Change(10_000m, 4, 2, null, Now);
        store.Use!.SetQuota(100m, Now);
        store.UseApiCost = 100m;
        Assert.Equal("Ai.BudgetSpent", (await Assert.ThrowsAsync<AiProblem>(() =>
            Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(RouteMode.Api), null, CancellationToken.None))).Code);
        // Our own server is not part of the budget.
        Assert.Equal("Qwen", (await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None)).Model);
        store.UseApiCost = 99m;
        Assert.Equal("Claude", (await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(RouteMode.Api), null, CancellationToken.None)).Model);
        Assert.Throws<AiProblem>(() => store.Settings.Change(-1m, 4, 2, null, Now));
        Assert.Throws<AiProblem>(() => store.Settings.Change(1m, 0, 2, null, Now));
    }

    // ----- Jobs -----

    [Fact]
    public async Task A_job_is_accepted_once_per_key_runs_live_work_first_and_announces_its_end()
    {
        var (store, _, _) = World();
        var jobs = new MemoryJobs();
        var events = new RecordingEvents();
        var chat = new FakeChat(_ => new ChatResult(Good, 10, 5, 0, null));
        var service = Jobs(jobs, store, chat, events, new LocalLoad());

        var batch = await service.SubmitAsync("content", Submit(correlation: "item-7"), "key-1", CancellationToken.None);
        Assert.Equal((JobStatus.Queued, JobPriority.Batch, "item-7"), (batch.Status, batch.Priority, batch.CorrelationId));
        Assert.Equal(batch.Id, (await service.SubmitAsync("content", Submit(), "key-1", CancellationToken.None)).Id);
        var live = await service.SubmitAsync("content", Submit(JobPriority.Live), "key-2", CancellationToken.None);
        Assert.Equal("Ai.JobKey", (await Assert.ThrowsAsync<AiProblem>(() => service.SubmitAsync("content", Submit(), " ", CancellationToken.None))).Code);
        Assert.Equal("Ai.UseOwner", (await Assert.ThrowsAsync<AiProblem>(() => service.SubmitAsync("coaching", Submit(), "key-3", CancellationToken.None))).Code);
        Assert.Equal("Ai.DataClassMismatch", (await Assert.ThrowsAsync<AiProblem>(() => service.SubmitAsync("content",
            new SubmitJobRequest("content.question-draft", Request(dataClass: DataClass.D2), null, null), "key-4", CancellationToken.None))).Code);

        Assert.True(await service.RunNextAsync(CancellationToken.None));
        Assert.Equal(JobStatus.Completed, (await service.GetAsync("content", live.Id, CancellationToken.None)).Status);
        Assert.Equal(JobStatus.Queued, (await service.GetAsync("content", batch.Id, CancellationToken.None)).Status);
        Assert.True(await service.RunNextAsync(CancellationToken.None));
        Assert.False(await service.RunNextAsync(CancellationToken.None));

        var done = await service.GetAsync("content", batch.Id, CancellationToken.None);
        Assert.Equal("Qwen", done.Result!.Model);
        Assert.Equal("Basınç nedir?", done.Result.Json!.Value.GetProperty("questions")[0].GetProperty("stem").GetString());
        Assert.Equal([(live.Id, JobStatus.Completed), (batch.Id, JobStatus.Completed)], events.Sent);
        // Another service's job looks like a missing one; the caller's feed lists its own finished jobs.
        Assert.Equal("Ai.JobUnknown", (await Assert.ThrowsAsync<AiProblem>(() => service.GetAsync("coaching", batch.Id, CancellationToken.None))).Code);
        Assert.Equal(2, (await service.FeedAsync("content", null, 50, CancellationToken.None)).Count);
        Assert.Empty(await service.FeedAsync("coaching", null, 50, CancellationToken.None));
        // The panel's list never carries answers.
        Assert.All((await service.ListAsync(null, 50, CancellationToken.None)).Items, item => Assert.Null(item.Result));
    }

    [Fact]
    public async Task Batch_work_waits_while_our_server_is_busy_a_refusal_fails_the_job_and_a_missed_event_is_sent_later()
    {
        var (store, _, _) = World();
        var jobs = new MemoryJobs();
        var events = new RecordingEvents { Down = true };
        var load = new LocalLoad();
        var service = Jobs(jobs, store, new FakeChat(_ => throw new ChatModelException("Ai.ProviderError", "kapalı")), events, load);
        var batch = await service.SubmitAsync("content", Submit(), "key-1", CancellationToken.None);

        var slots = Enumerable.Range(0, 4).Select(_ => load.Enter()).ToList();
        Assert.False(await service.RunNextAsync(CancellationToken.None));
        slots.ForEach(slot => slot.Dispose());

        Assert.True(await service.RunNextAsync(CancellationToken.None));
        var failed = await service.GetAsync("content", batch.Id, CancellationToken.None);
        Assert.Equal((JobStatus.Failed, "Ai.AllModelsFailed"), (failed.Status, failed.ErrorCode));
        Assert.Empty(events.Sent);
        events.Down = false;
        Assert.Equal(1, await service.PublishPendingAsync(CancellationToken.None));
        Assert.Equal(0, await service.PublishPendingAsync(CancellationToken.None));
        Assert.Equal([(batch.Id, JobStatus.Failed)], events.Sent);

        // Only a queued job can be cancelled; a job found running after a restart is queued again.
        Assert.Equal("Ai.JobState", (await Assert.ThrowsAsync<AiProblem>(() => service.CancelAsync(batch.Id, CancellationToken.None))).Code);
        var waiting = await service.SubmitAsync("content", Submit(), "key-2", CancellationToken.None);
        Assert.Equal(JobStatus.Cancelled, (await service.CancelAsync(waiting.Id, CancellationToken.None)).Status);
        var stuck = await service.SubmitAsync("content", Submit(), "key-3", CancellationToken.None);
        jobs.Items.Single(item => item.Id == stuck.Id).Start(Now);
        Assert.Equal(1, await service.RecoverAsync(CancellationToken.None));
        Assert.Equal(JobStatus.Queued, (await service.GetAsync("content", stuck.Id, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task An_estimate_names_the_model_that_would_answer_and_uses_the_last_calls_of_that_use()
    {
        var (store, _, _) = World();
        var jobs = new MemoryJobs();
        var service = Jobs(jobs, store, new FakeChat(_ => new ChatResult(Good, 1, 1, 0, null)), new RecordingEvents(), new LocalLoad());
        var unknown = await service.EstimateAsync("content", "content.question-draft", null, CancellationToken.None);
        Assert.Equal((0, null, null, "Qwen", ProviderHosting.SelfHosted, 0), (unknown.QueueAhead, unknown.Seconds, unknown.Cost, unknown.Model, unknown.Hosting, unknown.BasedOnCalls));

        jobs.Average = new UsageAverage(20, 8000, 1.5m);
        await service.SubmitAsync("content", Submit(), "a", CancellationToken.None);
        await service.SubmitAsync("content", Submit(), "b", CancellationToken.None);
        var known = await service.EstimateAsync("content", "content.question-draft", Request(RouteMode.Api), CancellationToken.None);
        // Two jobs ahead, two at a time: one round of 8 s, then the job itself.
        Assert.Equal((2, 16, 1.5m, "Claude", ProviderHosting.Cloud, 20), (known.QueueAhead, known.Seconds, known.Cost, known.Model, known.Hosting, known.BasedOnCalls));
        Assert.Equal("Ai.UseOwner", (await Assert.ThrowsAsync<AiProblem>(() => service.EstimateAsync("coaching", "content.question-draft", null, CancellationToken.None))).Code);
    }

    // ----- Evaluation and the publish gate -----

    [Fact]
    public async Task An_editor_publishes_only_a_draft_whose_current_text_passed_every_example_and_never_a_locked_prompt()
    {
        var (store, _, _) = World();
        var use = store.Use!;
        var evals = new MemoryEvals(store);
        var draft = AiPromptVersion.Draft(use.Id, 4, "Rol", "{count} soru yaz: {lesson}", null, null, Now);
        evals.Prompts.Add(draft);
        var chat = new FakeChat(request => new ChatResult(request.UserText.Contains("Kimya") ? "{\"questions\":[{\"stem\":\"Asit nedir?\"}]}" : Good, 10, 5, 0, null));
        var service = new AiEvals(evals, Engine(store, chat), new FixedClock());

        Assert.Equal("Ai.EvalEmpty", (await Assert.ThrowsAsync<AiProblem>(() => service.RunAsync(use.Id, 4, null, CancellationToken.None))).Code);
        Assert.Equal("Ai.EvalRequired", (await Assert.ThrowsAsync<AiProblem>(() => service.EnsureMayPublishAsync(use.Id, 4, false, CancellationToken.None))).Code);
        await service.EnsureMayPublishAsync(use.Id, 4, true, CancellationToken.None);

        var physics = await service.SaveAsync(use.Id, null, new EvalCaseRequest("Fizik", new() { ["count"] = "1", ["lesson"] = "Fizik" }, "BASINÇ", "hepsi\nhiçbiri"), CancellationToken.None);
        var chemistry = await service.SaveAsync(use.Id, null, new EvalCaseRequest("Kimya", new() { ["count"] = "1", ["lesson"] = "Kimya" }, "baz", null), CancellationToken.None);
        Assert.Equal(["BASINÇ"], physics.MustContain);

        var first = await service.RunAsync(use.Id, 4, null, CancellationToken.None);
        Assert.Equal((2, 1, false, "Qwen"), (first.Total, first.Passed, first.AllPassed, first.Model));
        Assert.Equal(["\"baz\" geçmiyor"], first.Cases.Single(item => item.Name == "Kimya").Problems);
        // The draft ran, not the published version; evaluation calls are in the ledger under their own caller.
        Assert.Equal("1 soru yaz: Fizik", chat.Calls[0].Request.UserText);
        Assert.All(store.Ledger, line => Assert.Equal("ai-eval", line.CallerService));
        Assert.Equal("Ai.EvalRequired", (await Assert.ThrowsAsync<AiProblem>(() => service.EnsureMayPublishAsync(use.Id, 4, false, CancellationToken.None))).Code);

        await service.SaveAsync(use.Id, chemistry.Id, new EvalCaseRequest("Kimya", new() { ["count"] = "1", ["lesson"] = "Kimya" }, "asit", null), CancellationToken.None);
        var second = await service.RunAsync(use.Id, 4, null, CancellationToken.None);
        Assert.True(second.AllPassed && second.CurrentText);
        await service.EnsureMayPublishAsync(use.Id, 4, false, CancellationToken.None);

        // An edit after the run closes the gate again; so does the admin's lock.
        draft.Edit("Rol", "{count} soru yaz, kısa: {lesson}", null);
        Assert.False((await service.LatestAsync(use.Id, 4, CancellationToken.None))!.CurrentText);
        Assert.Equal("Ai.EvalRequired", (await Assert.ThrowsAsync<AiProblem>(() => service.EnsureMayPublishAsync(use.Id, 4, false, CancellationToken.None))).Code);
        await service.RunAsync(use.Id, 4, null, CancellationToken.None);
        use.LockPrompt(true, Now);
        Assert.Equal("Ai.PromptLocked", (await Assert.ThrowsAsync<AiProblem>(() => service.EnsureMayPublishAsync(use.Id, 4, false, CancellationToken.None))).Code);
        Assert.Equal("Ai.PromptLocked", (await Assert.ThrowsAsync<AiProblem>(() => service.EnsureMayEditAsync(use.Id, false, CancellationToken.None))).Code);
        await service.EnsureMayEditAsync(use.Id, true, CancellationToken.None);

        // A case with a missing variable fails that example instead of stopping the run.
        use.LockPrompt(false, Now);
        await service.SaveAsync(use.Id, null, new EvalCaseRequest("Eksik", new() { ["count"] = "1" }, null, null), CancellationToken.None);
        var third = await service.RunAsync(use.Id, 4, null, CancellationToken.None);
        Assert.Equal((3, 2), (third.Total, third.Passed));
        await service.DeleteAsync(use.Id, physics.Id, CancellationToken.None);
        Assert.Equal(2, (await service.ListAsync(use.Id, CancellationToken.None)).Count);
    }

    // ----- Verifiers -----

    private static (FakeStore Store, AiUse Use) VerifierWorld(string key, string path, string template)
    {
        var (store, local, claude) = World();
        var use = AiUse.Create(key, "Doğrulayıcı", "ai", DataClass.D0, Now);
        use.Configure(RouteMode.Auto, [local.Id, claude.Id], 4000, 0, false, true, [path], true, Now);
        var prompt = AiPromptVersion.Draft(use.Id, 1, "", template, null, null, Now);
        prompt.Publish(null, Now);
        store.Use = use;
        store.Prompt = prompt;
        return (store, use);
    }

    [Fact]
    public async Task The_blind_solver_never_sees_the_key_runs_in_the_other_world_and_lists_the_questions_it_answers_differently()
    {
        var (store, _) = VerifierWorld(AiVerifiers.BlindSolveUse, "answers", "Çöz: {questions}");
        var chat = new FakeChat(_ => new ChatResult("""{"answers":[{"id":"q1","answer":"b)","reason":"hesap"},{"id":"q2","answer":"A"},{"id":"q3","answer":true}]}""", 50, 20, 0, null));
        var verifiers = new AiVerifiers(Engine(store, chat));
        var response = await verifiers.BlindSolveAsync("content", new BlindSolveRequest(
        [
            new BlindQuestion("q1", "2 + 2 kaçtır?", ["3", "4"], "B"),
            new BlindQuestion("q2", "Başkent neresidir?", ["İstanbul", "Ankara"], "B"),
            new BlindQuestion("q3", "Su 100 derecede kaynar.", null, "Doğru"),
            new BlindQuestion("q4", "Yanıtsız kalan soru", null, "x")
        ], ProviderHosting.SelfHosted), "t", CancellationToken.None);

        Assert.Equal(["q2", "q4"], response.Mismatches);
        Assert.Equal((true, true), (response.Answers[0].Matches, response.Answers[2].Matches));
        // Written on our server, so Claude solves; the caller is recorded although the use belongs to ai-service.
        Assert.Equal(("Claude", ProviderHosting.Cloud), (response.Model, response.Hosting));
        Assert.Equal("content", Assert.Single(store.Ledger).CallerService);
        var sent = chat.Calls[0].Request.UserText;
        Assert.Contains("\"A) 3\"", sent);
        Assert.Contains("Başkent neresidir?", sent);
        Assert.DoesNotContain("correct", sent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Doğru", sent);

        Assert.Equal("Ai.VerifyQuestions", (await Assert.ThrowsAsync<AiProblem>(() => verifiers.BlindSolveAsync("content", new BlindSolveRequest([], null), null, CancellationToken.None))).Code);
        Assert.Equal("Ai.VerifyQuestions", (await Assert.ThrowsAsync<AiProblem>(() => verifiers.BlindSolveAsync("content",
            new BlindSolveRequest([new BlindQuestion("a", "x", null, "1"), new BlindQuestion("a", "y", null, "2")], null), null, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task The_grounding_check_counts_a_claim_as_supported_only_by_a_source_that_was_sent()
    {
        var (store, _) = VerifierWorld(AiVerifiers.GroundingUse, "claims", "Yanıt: {answer}\nKaynaklar: {sources}");
        var chat = new FakeChat(_ => new ChatResult("""
            {"claims":[{"text":"Basınç kuvvetin alana oranıdır.","supported":true,"sourceId":"k1"},
                       {"text":"Birimi paskaldır.","supported":true,"sourceId":"uydurma"},
                       {"text":"Newton bulmuştur.","supported":false}]}
            """, 80, 30, 0, null));
        var verifiers = new AiVerifiers(Engine(store, chat));
        var response = await verifiers.GroundingAsync("learning", new GroundingRequest("Basınç kuvvetin alana oranıdır. Birimi paskaldır. Newton bulmuştur.",
            [new GroundingSource("k1", "Basınç, birim yüzeye etki eden dik kuvvettir.")], ProviderHosting.Cloud), null, CancellationToken.None);

        Assert.Equal(["Birimi paskaldır.", "Newton bulmuştur."], response.Unsupported);
        Assert.Equal("k1", response.Claims[0].SourceId);
        Assert.Equal("Qwen", response.Model);
        Assert.Contains("[k1]\nBasınç, birim yüzeye", chat.Calls[0].Request.UserText);
        Assert.Equal("Ai.VerifySources", (await Assert.ThrowsAsync<AiProblem>(() => verifiers.GroundingAsync("learning", new GroundingRequest("x", [], null), null, CancellationToken.None))).Code);
    }

    [Fact]
    public async Task A_model_with_its_own_variant_gets_that_wording_and_a_variant_cannot_ask_for_a_variable_nobody_sends()
    {
        var (store, local, claude) = World();
        var prompt = AiPromptVersion.Draft(store.Use!.Id, 5, "Rol", "{count} soru yaz: {lesson}", null, null, Now);
        var before = AiEvalRun.HashOf(prompt);
        prompt.SetVariants([new PromptVariant(local.Id, " Kısa rol ", " Yalnız JSON ver. {count} soru: {lesson} ")]);
        Assert.NotEqual(before, AiEvalRun.HashOf(prompt));
        Assert.Equal("Ai.PromptVariantVariables", Assert.Throws<AiProblem>(() => prompt.SetVariants([new PromptVariant(claude.Id, "", "{count} {grade}")])).Code);
        Assert.Equal("Ai.PromptVariants", Assert.Throws<AiProblem>(() => prompt.SetVariants([new PromptVariant(local.Id, "", "{count}"), new PromptVariant(local.Id, "", "{lesson}")])).Code);
        Assert.Equal("Ai.PromptEmpty", Assert.Throws<AiProblem>(() => prompt.SetVariants([new PromptVariant(local.Id, "", " ")])).Code);
        Assert.Equal(("Kısa rol", "Yalnız JSON ver. {count} soru: {lesson}"), prompt.TextFor(local.Id));
        Assert.Equal(("Rol", "{count} soru yaz: {lesson}"), prompt.TextFor(claude.Id));
        prompt.Publish(null, Now);
        Assert.Throws<AiProblem>(() => prompt.SetVariants([]));
        store.Prompt = prompt;

        // Our server answers badly, so the request falls to Claude: each got its own wording.
        var chat = new FakeChat(request => request.UserText.StartsWith("Yalnız JSON") ? throw new ChatModelException("Ai.ProviderError", "kapalı") : new ChatResult(Good, 10, 5, 0, null));
        var answer = await Engine(store, chat).CompleteAsync("content", "content.question-draft", Request(), null, CancellationToken.None);
        Assert.Equal("Claude", answer.Model);
        Assert.Equal(("Kısa rol", "Yalnız JSON ver. 2 soru: Fizik"), (chat.Calls[0].Request.SystemText, chat.Calls[0].Request.UserText));
        Assert.Equal(("Rol", "2 soru yaz: Fizik"), (chat.Calls[^1].Request.SystemText, chat.Calls[^1].Request.UserText));
    }

    [Fact]
    public void A_job_keeps_its_state_rules()
    {
        var job = AiJob.Queue("content", "Content.Question-Draft", JobPriority.Batch, "{}", " k ", " ", Now);
        Assert.Equal(("content.question-draft", "k", null), (job.UseKey, job.IdempotencyKey, job.CorrelationId));
        Assert.Throws<AiProblem>(() => job.Complete("{}", Now));
        job.Start(Now);
        Assert.Throws<AiProblem>(() => job.Start(Now));
        Assert.Throws<AiProblem>(() => job.Cancel(Now));
        job.Fail(new string('x', 200), new string('y', 900), Now);
        Assert.Equal((80, 500, true), (job.ErrorCode!.Length, job.ErrorMessage!.Length, job.IsFinished));
        Assert.Throws<AiProblem>(() => AiJob.Queue("content", "u", JobPriority.Live, "{}", new string('k', 101), null, Now));
    }
}
