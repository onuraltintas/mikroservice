// ADR-003 B4c: Koçluk's old curriculum copy, kept only for the tests. The curriculum service owns the curriculum; tests build
// theirs with these familiar types in a TestCatalog (and, for migrations of old schemas, in the old tables via LegacyRows).
using Coaching.Domain.Profiles;
using EduPlatform.Shared.Kernel.Primitives;

namespace Coaching.Domain.Entities;

public sealed class CurriculumVersion : AggregateRoot
{
    private CurriculumVersion() { }
    public string Code { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string VersionLabel { get; private set; } = "";
    public int ValidFromYear { get; private set; }
    public int ValidToYear { get; private set; }
    public string Source { get; private set; } = "";
    public string? SourceUrl { get; private set; }
    public bool IsPublished { get; private set; }
    public static CurriculumVersion Create(string code, string name, string versionLabel, int from, int to, string source, string? sourceUrl)
    {
        if (from is < 2000 or > 2200 || to < from || to > 2200) throw new ArgumentException("Programın geçerlilik yıllarını kontrol edin.");
        if (sourceUrl is not null && (!Uri.TryCreate(sourceUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https"))
            throw new ArgumentException("Kaynak adresi HTTPS olmalıdır.");
        return new() { Code = StudyCatalogText.Require(code, 100), Name = StudyCatalogText.Require(name, 300),
            VersionLabel = StudyCatalogText.Require(versionLabel, 100), ValidFromYear = from, ValidToYear = to,
            Source = StudyCatalogText.Require(source, 300), SourceUrl = sourceUrl is null ? null : StudyCatalogText.Require(sourceUrl, 1000) };
    }
    public void SetPublished(bool published) { IsPublished = published; UpdatedAt = DateTime.UtcNow; }
    public void RecordActor(Guid actor)
    { CreatedBy ??= actor.ToString(); UpdatedBy = actor.ToString(); }
}

