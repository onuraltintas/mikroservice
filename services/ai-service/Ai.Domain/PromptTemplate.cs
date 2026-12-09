using System.Text.RegularExpressions;

namespace Ai.Domain;

/// <summary>
/// Fills {variables} in a prompt. Variable names are letters, digits and underscores; "{{" and "}}" are literal braces
/// (so a JSON example can stay in the prompt). A variable the caller did not send is an error, never an empty string:
/// a silent gap would change what the model is asked.
/// </summary>
public static partial class PromptTemplate
{
    [GeneratedRegex(@"\{\{|\}\}|\{([A-Za-z_][A-Za-z0-9_]*)\}")]
    private static partial Regex Token();

    public static IReadOnlyList<string> Variables(string template) =>
        Token().Matches(template ?? "").Where(match => match.Groups[1].Success).Select(match => match.Groups[1].Value).Distinct().ToList();

    public static string Render(string template, IReadOnlyDictionary<string, string> variables)
    {
        var missing = Variables(template).Where(name => !variables.ContainsKey(name)).ToList();
        if (missing.Count > 0)
            throw AiProblem.Invalid("Ai.PromptVariables", $"İstem değişkenleri eksik: {string.Join(", ", missing)}.");
        return Token().Replace(template ?? "", match => match.Value switch
        {
            "{{" => "{",
            "}}" => "}",
            _ => variables[match.Groups[1].Value]
        });
    }
}
