using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Ai.Domain;

/// <summary>
/// ADR-005 decision 8 (A2): one example a prompt must handle. The variables are what a service would send; the answer
/// must keep the use's output contract and may be asked to contain or avoid some words.
/// </summary>
public sealed class AiEvalCase
{
    public const int MaxNameLength = 120;
    public const int MaxListLength = 2000;
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private AiEvalCase() { }

    public Guid Id { get; private set; }
    public Guid UseId { get; private set; }
    public string Name { get; private set; } = "";
    /// <summary>A JSON object of the prompt's variables.</summary>
    public string VariablesJson { get; private set; } = "{}";
    /// <summary>One phrase a line; the answer must contain each.</summary>
    public string MustContain { get; private set; } = "";
    /// <summary>One phrase a line; the answer must contain none.</summary>
    public string MustNotContain { get; private set; } = "";
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static AiEvalCase Create(Guid useId, string name, string variablesJson, string? mustContain, string? mustNotContain, DateTimeOffset now)
    {
        var item = new AiEvalCase { Id = Guid.NewGuid(), UseId = useId, CreatedAt = now };
        item.Change(name, variablesJson, mustContain, mustNotContain, true);
        return item;
    }

    public void Change(string name, string variablesJson, string? mustContain, string? mustNotContain, bool isActive)
    {
        name = (name ?? "").Trim();
        if (name.Length is 0 or > MaxNameLength) throw AiProblem.Invalid("Ai.EvalName", $"Örneğin adı 1–{MaxNameLength} karakter olmalı.");
        if (string.IsNullOrWhiteSpace(variablesJson) || variablesJson.Length > 100_000) throw AiProblem.Invalid("Ai.EvalVariables", "Değişkenler bir JSON nesnesi olmalı.");
        var (contain, avoid) = (Lines(mustContain), Lines(mustNotContain));
        if (contain.Length > MaxListLength || avoid.Length > MaxListLength) throw AiProblem.Invalid("Ai.EvalChecks", "Denetim listesi çok uzun.");
        (Name, VariablesJson, MustContain, MustNotContain, IsActive) = (name, variablesJson, contain, avoid, isActive);
    }

    /// <summary>What is wrong with an answer, in words for the editor; empty when it passes.</summary>
    public IReadOnlyList<string> Check(string answer)
    {
        var text = (answer ?? "").ToLower(Turkish);
        var problems = new List<string>();
        foreach (var phrase in Split(MustContain))
            if (!text.Contains(phrase.ToLower(Turkish), StringComparison.Ordinal)) problems.Add($"\"{phrase}\" geçmiyor");
        foreach (var phrase in Split(MustNotContain))
            if (text.Contains(phrase.ToLower(Turkish), StringComparison.Ordinal)) problems.Add($"\"{phrase}\" geçiyor");
        return problems;
    }

    private static string[] Split(string list) => list.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Lines(string? list) => string.Join("\n", Split((list ?? "").Replace("\r", "")).Distinct());
}

/// <summary>One run of a prompt version over the use's examples. A later edit of the draft changes its hash, so an old pass no longer counts.</summary>
public sealed class AiEvalRun
{
    private AiEvalRun() { }

    public Guid Id { get; private set; }
    public Guid UseId { get; private set; }
    public int PromptVersion { get; private set; }
    public string PromptHash { get; private set; } = "";
    public DateTimeOffset At { get; private set; }
    public Guid? By { get; private set; }
    public int Total { get; private set; }
    public int Passed { get; private set; }
    public string ModelName { get; private set; } = "";
    /// <summary>Per example: name, passed, problems. No answer text is kept.</summary>
    public string DetailsJson { get; private set; } = "[]";

    public bool AllPassed => Total > 0 && Passed == Total;

    public static AiEvalRun Record(AiPromptVersion prompt, int total, int passed, string modelName, string detailsJson, Guid? by, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), UseId = prompt.UseId, PromptVersion = prompt.Version, PromptHash = HashOf(prompt), At = now, By = by, Total = total, Passed = passed,
        ModelName = modelName.Length > 80 ? modelName[..80] : modelName, DetailsJson = detailsJson
    };

    public static string HashOf(AiPromptVersion prompt) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(prompt.SystemText + "\u001f" + prompt.UserTemplate + (prompt.VariantsJson.Length > 2 ? "\u001f" + prompt.VariantsJson : ""))));

    /// <summary>ADR-005 decision 8: an editor may publish only a prompt whose current text passed every example.</summary>
    public bool Allows(AiPromptVersion prompt) => AllPassed && PromptVersion == prompt.Version && PromptHash == HashOf(prompt);
}
