using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ai.Domain;

/// <summary>
/// The output contract of a use: paths that must be present in the model's JSON answer. "a.b" is a property of a
/// property; "items[].stem" means every element of the array "items" has "stem". A present value may not be null.
/// </summary>
public static partial class JsonContract
{
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\[\])?(\.[A-Za-z_][A-Za-z0-9_]*(\[\])?)*$")]
    private static partial Regex PathPattern();

    public static bool IsValidPath(string path) => !string.IsNullOrWhiteSpace(path) && path.Length <= 200 && PathPattern().IsMatch(path);

    /// <summary>
    /// Finds the JSON object in a model answer: the text itself, a fenced block, or the outermost braces. Models
    /// sometimes wrap JSON in prose or a code fence; anything else is not JSON.
    /// </summary>
    public static bool TryExtract(string text, out JsonDocument? document)
    {
        document = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return false;
        try
        {
            document = JsonDocument.Parse(text[start..(end + 1)]);
            if (document.RootElement.ValueKind == JsonValueKind.Object) return true;
            document.Dispose();
            document = null;
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The required paths that the answer lacks; empty when the contract is kept.</summary>
    public static IReadOnlyList<string> Missing(JsonElement root, IEnumerable<string> requiredPaths) =>
        requiredPaths.Where(path => !Has(root, path.Split('.'), 0)).ToList();

    private static bool Has(JsonElement element, string[] segments, int index)
    {
        if (index == segments.Length) return element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
        var segment = segments[index];
        var isArray = segment.EndsWith("[]", StringComparison.Ordinal);
        var name = isArray ? segment[..^2] : segment;
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return false;
        if (!isArray) return Has(value, segments, index + 1);
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0) return false;
        foreach (var item in value.EnumerateArray())
        {
            if (!Has(item, segments, index + 1)) return false;
        }
        return true;
    }
}
