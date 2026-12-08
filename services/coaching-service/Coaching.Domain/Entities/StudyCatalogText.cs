namespace Coaching.Domain.Entities;

internal static class StudyCatalogText
{
    internal static string Require(string value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > maxLength)
            throw new ArgumentException($"Catalog text must contain 1 to {maxLength} characters.");
        return value.Trim();
    }
}
