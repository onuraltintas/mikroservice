using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Curriculum.Application;
using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace Curriculum.Infrastructure;

/// <summary>
/// The filtered target lists of Koçluk's first-login wizard and goal screens (ADR-003 B3.2b), moved with their rules from
/// Koçluk's CoachingStudentOnboardingService: school cities and types, the schools of a city (one entry per school for the
/// student's own school, one row per programme as an LGS target), the programme cities, universities and programmes of the
/// newest catalog year, and the programme fields. Never the whole catalog.
/// </summary>
public sealed class TargetListReader(CurriculumDbContext db) : ITargetLists
{
    public const int PageSize = 20;
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public async Task<IReadOnlyList<TargetListOption>> SchoolCitiesAsync(CancellationToken ct)
    {
        return await Options(db.TargetSchools.AsNoTracking().Where(x => x.IsActive).Select(x => x.City), ct, titleCase: true);
    }

    public async Task<IReadOnlyList<TargetListOption>> SchoolTypesAsync(string? city, CancellationToken ct)
    {
        var cities = await CitiesAsync(db.TargetSchools.AsNoTracking().Where(x => x.IsActive).Select(x => x.City), RequireText(city, "Şehri seç."), ct);
        return await Options(db.TargetSchools.AsNoTracking().Where(x => x.IsActive && Enumerable.Contains(cities, x.City)).Select(x => x.InstitutionType), ct);
    }

    /// <summary>
    /// City: a catalog value or a place name from the Identity directory ("Adıyaman"); both match the catalog's spelling. Without a
    /// type it is the student's own school: one entry per school (E2 #16); with a type, the LGS target list: one row per programme.
    /// </summary>
    public async Task<TargetPage<TargetSchoolListItem>> SchoolsAsync(string? city, string? type, string? search, int page, CancellationToken ct,
        string? district = null)
    {
        var cities = await CitiesAsync(db.TargetSchools.AsNoTracking().Where(x => x.IsActive).Select(x => x.City), RequireText(city, "Şehri seç."), ct);
        // Without a type: every school of the city (the student's own high school in step 1).
        var kind = string.IsNullOrWhiteSpace(type) ? null : RequireText(type, "Okul türünü seç.");
        var query = db.TargetSchools.AsNoTracking().Where(x => x.IsActive && Enumerable.Contains(cities, x.City) && (kind == null || x.InstitutionType == kind));
        // G4 (#43): every word must be in the name or the district, in any order ("karşıyaka anadolu").
        if (Search(search) is not null) query = query.WhereEveryWord(search, x => x.Name, x => x.District);
        // Paket C: the student's own district comes first (a sort, not a filter); the catalog spells districts in capitals.
        string[] home = string.IsNullOrWhiteSpace(district) ? [] : await CitiesAsync(query.Select(x => x.District), RequireText(district, "İlçeyi seç."), ct);
        var searched = Search(search) is null ? null : search;
        if (kind is null) return await OwnSchoolsAsync(query, home, page, ct, searched);
        var options = query.OrderBy(x => Enumerable.Contains(home, x.District) ? 0 : 1).ThenBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new TargetSchoolListItem(x.Id, x.Name, x.District, x.MinimumScore, x.ScoreYear) { InHomeDistrict = Enumerable.Contains(home, x.District), Type = x.InstitutionType });
        TargetPage<TargetSchoolListItem> result;
        if (searched is null) result = await PageAsync(options, page, ct);
        else
        {
            // G4 (#43): a search narrows the list to one city and type (a few hundred rows at most); the schools where every word
            // starts a word come first ("lise 7": Lise 7 before Lise 17), then the order above.
            if (page is < 1 or > 10000) throw new BusinessRuleException("Targets.Invalid", "Geçerli bir sayfa seç.");
            var all = (await options.ToListAsync(ct)).OrderBy(x => TurkishSearch.EveryWordStarts(searched, x.Name, x.District) ? 0 : 1).ToList();
            result = new(all.Skip((page - 1) * PageSize).Take(PageSize).ToList(), all.Count, page, PageSize);
        }
        // G4 (#43): the catalog writes districts in capitals; they are shown as names ("Karşıyaka").
        return result with { Items = result.Items.Select(x => x with { District = PlaceName(x.District) }).ToList() };
    }

    /// <summary>
    /// E2 (#16): the catalog has one row per school type, programme and language ("Balgat Mesleki ve Teknik Anadolu Lisesi" four
    /// times); the student's own school is one school. One entry per school (name, district, city; folded), represented by its
    /// smallest id (stable); the type is shown only when every row of the school has the same one. Scores are left out (the own
    /// school is not a target). A city has at most a few hundred rows, so they are grouped and paged here.
    /// </summary>
    private static async Task<TargetPage<TargetSchoolListItem>> OwnSchoolsAsync(IQueryable<TargetSchool> query, string[] home, int page, CancellationToken ct,
        string? search = null)
    {
        if (page is < 1 or > 10000) throw new BusinessRuleException("Targets.Invalid", "Geçerli bir sayfa seç.");
        var rows = await query.Select(x => new { x.Id, x.Name, x.City, x.District, x.InstitutionType }).ToListAsync(ct);
        var schools = rows.GroupBy(x => (Fold(x.Name), Fold(x.City ?? ""), Fold(x.District ?? "")))
            .Select(group =>
            {
                var first = group.MinBy(x => x.Id)!;
                var types = group.Select(x => x.InstitutionType).Distinct().ToArray();
                return new TargetSchoolListItem(first.Id, first.Name, PlaceName(first.District), null, null)
                    { InHomeDistrict = home.Contains(first.District), Type = types.Length == 1 ? types[0] : null };
            })
            // G4 (#43): with a search, the schools where every word starts a word come first ("lise 7": Lise 7 before Lise 17).
            .OrderBy(x => search is null || TurkishSearch.EveryWordStarts(search, x.Name, x.District) ? 0 : 1)
            .ThenBy(x => x.InHomeDistrict ? 0 : 1).ThenBy(x => x.Name, StringComparer.Create(Turkish, false)).ThenBy(x => x.Id).ToList();
        return new(schools.Skip((page - 1) * PageSize).Take(PageSize).ToList(), schools.Count, page, PageSize);
    }

    /// <summary>E2 (#16): the type saved with the student's own school: the school's only type, or none when its rows differ.</summary>
    public async Task<string?> OwnSchoolTypeAsync(TargetSchool school, CancellationToken ct)
    {
        var name = Fold(school.Name); var district = Fold(school.District ?? "");
        var types = (await db.TargetSchools.AsNoTracking().Where(x => x.IsActive && x.City == school.City)
                .Select(x => new { x.Name, x.District, x.InstitutionType }).ToListAsync(ct))
            .Where(x => Fold(x.Name) == name && Fold(x.District ?? "") == district).Select(x => x.InstitutionType).Distinct().ToArray();
        return types.Length == 1 ? types[0] : null;
    }

    public async Task<IReadOnlyList<TargetListOption>> ProgramCitiesAsync(string? programType, string? scoreType, CancellationToken ct)
    {
        return await Options((await Programs(programType, scoreType, ct)).Select(x => x.City), ct, titleCase: true);
    }

    public async Task<IReadOnlyList<TargetListOption>> UniversitiesAsync(string? programType, string? scoreType, string? city, string? search, CancellationToken ct)
    {
        var programs = await Programs(programType, scoreType, ct);
        var cities = await CitiesAsync(programs.Select(x => x.City), RequireText(city, "Şehri seç."), ct);
        var query = programs.Where(x => Enumerable.Contains(cities, x.City));
        if (Search(search) is { } text) query = query.Where(x => x.UniversityName.ToUpper().Replace("İ", "I").Contains(text));
        return await Options(query.Select(x => x.UniversityName), ct);
    }

    public async Task<TargetPage<TargetProgramListItem>> ProgramsAsync(string? programType, string? scoreType, string? city, string? university,
        string? search, int page, CancellationToken ct)
    {
        var programs = await Programs(programType, scoreType, ct);
        var cities = await CitiesAsync(programs.Select(x => x.City), RequireText(city, "Şehri seç."), ct);
        var school = RequireText(university, "Üniversiteyi seç.");
        var query = programs.Where(x => Enumerable.Contains(cities, x.City) && x.UniversityName == school);
        if (Search(search) is { } text) query = query.Where(x => x.Name.ToUpper().Replace("İ", "I").Contains(text) || (x.FacultyName ?? "").ToUpper().Replace("İ", "I").Contains(text));
        return await PageAsync(query.OrderBy(x => x.Name).ThenBy(x => x.FacultyName).ThenBy(x => x.Id)
            .Select(x => new TargetProgramListItem(x.Id, x.Name, x.UniversityName, x.FacultyName, x.ScoreType, x.ProgramType, x.MinimumScore, x.Rank,
                x.ScoreYear, x.EducationType, x.Scholarship, x.Language)), page, ct);
    }

    /// <summary>The most programme names <see cref="ProgramFieldsAsync"/> lists (the student narrows the search for more).</summary>
    public const int ProgramFieldLimit = 20;
    private static readonly Regex Variant = new(@"\s*\([^()]*\)\s*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Paket H6 (09.11.2026): "Emin değil misin? Bölümüne göre bulalım": the score types of the undergraduate programmes whose name has
    /// every word searched, across the country (no level, city or university). One entry per name and score type; the parenthesised
    /// variants of a name ("(İngilizce)", "(Burslu)") are the same programme. Önlisans programmes (TYT) are not listed. A search
    /// without a word of at least two letters lists nothing.
    /// </summary>
    public async Task<IReadOnlyList<TargetProgramField>> ProgramFieldsAsync(string? search, CancellationToken ct)
    {
        // PR 137 review: words, not characters: separators alone ("..", "--") leave no word, and no word would filter nothing.
        IReadOnlyList<string> words = Search(search) is null ? [] : TurkishSearch.Words(search);
        if (!words.Any(x => x.Length >= 2)) return [];
        var query = (await Programs("Bachelor", null, ct)).Where(x => x.ScoreType == "SAY" || x.ScoreType == "EA" || x.ScoreType == "SOZ" || x.ScoreType == "YDT")
            .WhereEveryWord(search, x => x.Name);
        var rows = await query.Select(x => new { x.Name, ScoreType = x.ScoreType! }).Distinct().ToListAsync(ct);
        string BaseName(string name) { var text = name.Trim(); while (Variant.IsMatch(text)) text = Variant.Replace(text, ""); return text.Length > 0 ? text : name.Trim(); }
        return rows.Select(x => new TargetProgramField(BaseName(x.Name), x.ScoreType))
            // A word found only in a variant ("ingilizce" in "Bilgisayar Mühendisliği (İngilizce)") does not list the programme.
            .Where(x => words.All(word => TurkishSearch.Fold(x.Name).Contains(word, StringComparison.Ordinal)))
            .GroupBy(x => (TurkishSearch.Fold(x.Name), x.ScoreType)).Select(g => g.OrderBy(x => x.Name, StringComparer.Ordinal).First())
            .OrderBy(x => TurkishSearch.EveryWordStarts(search, x.Name) ? 0 : 1).ThenBy(x => x.Name, StringComparer.Create(Turkish, true))
            .ThenBy(x => ScoreTypeOrder(x.ScoreType)).Take(ProgramFieldLimit).ToArray();
    }
    private static int ScoreTypeOrder(string type) => type switch { "SAY" => 0, "EA" => 1, "SOZ" => 2, _ => 3 };

    private async Task<IQueryable<TargetUniversityProgram>> Programs(string? programType, string? scoreType, CancellationToken ct)
    {
        if (programType is not ("Bachelor" or "Associate")) throw new BusinessRuleException("Targets.Invalid", "Lisans ya da önlisans seç.");
        var type = scoreType?.Trim().ToUpperInvariant() switch
        {
            null or "" => null, "DIL" or "DİL" or "YDT" => "YDT", "SÖZ" or "SOZ" => "SOZ", "SAY" => "SAY", "EA" => "EA", "TYT" => "TYT",
            _ => throw new BusinessRuleException("Targets.Invalid", "Puan türünü seç.")
        };
        // The catalog of the newest year in use (older imports stay readable for existing targets).
        var year = await db.TargetPrograms.AsNoTracking().Where(x => x.IsActive).MaxAsync(x => x.CatalogYear, ct);
        // E2 (#17): nationality-restricted quotas ("(KKTC Uyruklu)") are not offered.
        var query = db.TargetPrograms.AsNoTracking().Where(x => !x.Name.ToUpper().Contains("UYRUKLU"))
            .Where(x => x.IsActive && x.ProgramType == programType && (x.CatalogYear == null || x.CatalogYear == year));
        return type is null ? query : query.Where(x => x.ScoreType == type);
    }

    /// <summary>
    /// Paket C review: the catalog writes cities in capitals ("ADIYAMAN", "İSTANBUL"); the Identity directory writes them as names
    /// ("Adıyaman" since E2; before it "Adiyaman", "Afyonkarahi̇sar" with a combining dot). All are folded (Turkish lower case,
    /// marks removed, ı → i) to match.
    /// </summary>
    private static async Task<string[]> CitiesAsync(IQueryable<string?> cities, string requested, CancellationToken ct)
    {
        var key = Fold(requested);
        return (await cities.Where(x => x != null).Distinct().ToListAsync(ct)).Where(x => Fold(x!) == key).Select(x => x!).ToArray();
    }

    public static string Fold(string value)
    {
        var lower = value.Trim().ToLower(Turkish).Normalize(NormalizationForm.FormD);
        var text = new StringBuilder(lower.Length);
        foreach (var c in lower) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) text.Append(c == 'ı' ? 'i' : c);
        return text.ToString();
    }

    private static string TitleCase(string value) => Turkish.TextInfo.ToTitleCase(value.ToLower(Turkish));

    /// <summary>
    /// G4 (#43): the school catalog writes cities and districts in capitals ("KARŞIYAKA"); they are shown and stored as names
    /// ("Karşıyaka"), like the corrected location directory. A name that is not all capitals is kept as it is.
    /// </summary>
    public static string? PlaceName(string? value) =>
        string.IsNullOrWhiteSpace(value) || value != value.ToUpper(Turkish) ? value : TitleCase(value.Trim());

    private static async Task<IReadOnlyList<TargetListOption>> Options(IQueryable<string?> values, CancellationToken ct, bool titleCase = false) =>
        (await values.Where(x => x != null && x != "").GroupBy(x => x!).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct))
            .OrderBy(x => x.Key, StringComparer.Create(Turkish, true))
            .Select(x => new TargetListOption(x.Key, x.Count) { Label = titleCase ? TitleCase(x.Key) : x.Key }).ToArray();

    private static async Task<TargetPage<T>> PageAsync<T>(IQueryable<T> query, int page, CancellationToken ct)
    {
        if (page is < 1 or > 10000) throw new BusinessRuleException("Targets.Invalid", "Geçerli bir sayfa seç.");
        var count = await query.CountAsync(ct);
        return new(await query.Skip((page - 1) * PageSize).Take(PageSize).ToListAsync(ct), count, page, PageSize);
    }

    private static string RequireText(string? value, string message) =>
        string.IsNullOrWhiteSpace(value) || value.Length > 300 ? throw new BusinessRuleException("Targets.Invalid", message) : value.Trim();

    private static string? Search(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.Length > 100) throw new BusinessRuleException("Targets.Invalid", "Arama en fazla 100 karakter olabilir.");
        // Turkish dotted and dotless i fold to I on both sides, whatever the database collation upper-cases them to.
        return value.Trim().ToUpper(Turkish).Replace('İ', 'I');
    }

    public async Task<string?> OwnSchoolTypeAsync(Guid schoolId, CancellationToken ct)
    {
        var school = await db.TargetSchools.AsNoTracking().SingleOrDefaultAsync(x => x.Id == schoolId, ct);
        return school is null ? null : await OwnSchoolTypeAsync(school, ct);
    }
}
