using System.Globalization;
using Curriculum.Application;
using Curriculum.Domain;
using Curriculum.Infrastructure;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B3.0: the student-facing target search moved from Koçluk with its tests (TargetAdmissionSearchTests,
/// TargetAdmissionTurkishSearchTests). Same filters, facets and Turkish folding, now on the curriculum database.
/// </summary>
public sealed class TargetAdmissionSearchTests : IAsyncLifetime
{
    private readonly PostgresFixture _postgres = new();
    private CurriculumDbContext _db = null!;

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        _db = new CurriculumDbContext(new DbContextOptionsBuilder<CurriculumDbContext>().UseCurriculumDatabase(_postgres.ConnectionString).Options);
        await _db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private TargetReader Reader => new(_db);

    [Fact]
    public async Task Lgs_search_keeps_distinct_programmes_and_unknown_source_fields_and_offers_facets()
    {
        TargetSchool School(string source, string city, string language, bool active = true)
        {
            var school = TargetSchool.Create(source, Guid.NewGuid().ToString(), "Fen Lisesi", city, "MERKEZ", 450);
            school.SetProgramDetails("Fen Lisesi", language, null);
            school.SetActive(active);
            _db.Add(school);
            return school;
        }
        var english = School("mebi-lgs", "ANKARA", "İngilizce");
        var german = School("mebi-lgs", "ANKARA", "Almanca");
        School("admin-manual", "İSTANBUL", "İngilizce");
        School("mebi-lgs", "ANKARA", "İngilizce", false);
        School("approved-catalog", "ANKARA", "İngilizce", false);
        await _db.SaveChangesAsync();

        var all = await Reader.AdmissionsAsync(new("LGS"), default);
        Assert.Equal(3, all.Total);
        Assert.Contains(all.Items, x => x.TargetId == english.Id);
        Assert.All(all.Items, x =>
        {
            Assert.Null(x.Year); Assert.Null(x.Stage); Assert.Null(x.Field); Assert.Null(x.Quota);
            Assert.Null(x.Percentile); Assert.Null(x.Rank); Assert.Equal(450, x.MinimumScore);
            Assert.Equal(x.TargetId, x.Id); Assert.Contains("ogmmateryal.eba.gov.tr", x.SourceUrl);
        });
        var filter = new TargetAdmissionFilter("LGS", City: "ANKARA", Language: "Almanca", InstitutionType: "Fen Lisesi");
        Assert.Equal(german.Id, Assert.Single((await Reader.AdmissionsAsync(filter, default)).Items).TargetId);
        var facets = await Reader.AdmissionFacetsAsync(filter, default);
        Assert.Equal(new[] { "ANKARA" }, facets["city"]);
        Assert.Contains("İngilizce", facets["language"]);
        Assert.Contains("Almanca", facets["language"]);
        Assert.Empty(facets["field"]);
        Assert.Throws<BusinessRuleException>(() => TargetReader.Validate(new("YKS", Language: "Almanca")));
    }

    [Fact]
    public async Task University_filters_match_the_catalog_fields_and_return_only_active_programmes_of_the_year()
    {
        var target = TargetUniversityProgram.Create("1001", "Example University", "Computer Science", "Engineering Faculty", "Bachelor", "DIL");
        target.SetActive(true);
        var other = TargetUniversityProgram.Create("1002", "Example University", "Mathematics", "Science Faculty", "Bachelor", "SAY");
        other.SetActive(true);
        var quota = TargetUniversityProgram.Create("1003", "Example University", "Computer Science (KKTC Uyruklu)", "Engineering Faculty", "Bachelor", "DIL");
        quota.SetActive(true);
        target.UpdateDetails(Row("1001", "Computer Science", "YDT", "Engineering Faculty"), 2026, 2026, "Main", "https://osym.gov.tr/2026");
        other.UpdateDetails(Row("1002", "Mathematics", "SAY", "Science Faculty"), 2026, null, null, "https://ogmmateryal.eba.gov.tr/mebi");
        _db.AddRange(target, other, quota);
        await _db.SaveChangesAsync();

        var filter = new TargetAdmissionFilter("YKS", 2026, ProgramType: "Bachelor", University: "example", Faculty: "engineering",
            ProgramName: "computer", ScoreType: "YDT");
        var result = await Reader.AdmissionsAsync(filter, default);
        var item = Assert.Single(result.Items);
        Assert.Equal((target.Id, "Engineering Faculty", "Bachelor", 1), (item.TargetId, item.Field, item.Degree, result.Total));

        var facets = await Reader.AdmissionFacetsAsync(filter, default);
        Assert.Contains("Bachelor", facets["programType"]);
        Assert.Contains("YDT", facets["scoreType"]);
        Assert.Equal(2, facets.Count);
    }

    [Theory]
    [InlineData("Ankara Üniversitesi", "Hukuk Fakültesi", "Hukuk")]
    [InlineData("ankara üniversitesi", "hukuk fakültesi", "hukuk")]
    [InlineData("ANKARA ÜNİVERSİTESİ", "HUKUK FAKÜLTESİ", "HUKUK")]
    [InlineData("ANKARA ÜNIVERSITESI", "HUKUK FAKÜLTESI", "Hukuk")]
    [InlineData("ankara universitesi", "hukuk fakultesi", "hukuk")]
    public async Task University_faculty_and_programme_match_whatever_the_Turkish_case_and_marks(string university, string faculty, string program)
    {
        using var culture = new InvariantCultureScope();
        var law = await Seed();
        var result = await Reader.AdmissionsAsync(new("YKS", 2026, ProgramType: "Bachelor", University: university, Faculty: faculty,
            ProgramName: program, ScoreType: "EA"), default);
        Assert.Equal(law.Id, Assert.Single(result.Items).TargetId);
    }

    [Theory]
    [InlineData("fen lisesi")]
    [InlineData("Işıklar")]
    [InlineData("ışıklar fen")]
    [InlineData("isiklar fen")]
    [InlineData("ISIKLAR")]
    [InlineData("Işıklar Fen Lİsesi")]
    public async Task School_names_match_whatever_the_Turkish_case_and_marks(string search)
    {
        using var culture = new InvariantCultureScope();
        await Seed();
        Assert.Equal("IŞIKLAR FEN LİSESİ", Assert.Single((await Reader.AdmissionsAsync(new("LGS", Search: search), default)).Items).Name);
    }

    [Theory]
    [InlineData("afyonkarahisar")]
    [InlineData("AFYONKARAHİSAR")]
    [InlineData("Afyonkarahisar Sosyal")]
    public async Task Names_with_a_combining_dot_match(string search)
    {
        using var culture = new InvariantCultureScope();
        var school = TargetSchool.Create("mebi-lgs", Guid.NewGuid().ToString(), "Afyonkarahi̇sar Sosyal Bilimler Lisesi", "AFYONKARAHİSAR", "MERKEZ", 430m);
        school.SetActive(true);
        _db.Add(school);
        await _db.SaveChangesAsync();
        Assert.Single((await Reader.AdmissionsAsync(new("LGS", Search: search), default)).Items);
    }

    [Fact]
    public async Task Every_word_may_be_in_any_column_and_order()
    {
        using var culture = new InvariantCultureScope();
        await Seed();
        foreach (var (name, district) in new[] { ("Karşıyaka Cihat Kora Anadolu Lisesi", "KARŞIYAKA"), ("Cihat Kora Anadolu Lisesi", "KARŞIYAKA"),
                     ("Bornova Anadolu Lisesi", "BORNOVA"), ("Kâzım Dirik (Kız) Lisesi", "BORNOVA") })
        {
            var school = TargetSchool.Create("mebi-lgs", Guid.NewGuid().ToString(), name, "İZMİR", district, 400m);
            school.SetActive(true);
            _db.Add(school);
        }
        await _db.SaveChangesAsync();
        async Task<string[]> Names(string search) => await _db.TargetSchools.AsNoTracking()
            .WhereEveryWord(search, x => x.Name, x => x.District).Select(x => x.Name).OrderBy(x => x).ToArrayAsync();
        Assert.Equal(new[] { "Cihat Kora Anadolu Lisesi", "Karşıyaka Cihat Kora Anadolu Lisesi" }, await Names("karsiyaka anadolu"));
        Assert.Equal(new[] { "Cihat Kora Anadolu Lisesi", "Karşıyaka Cihat Kora Anadolu Lisesi" }, await Names("ANADOLU KARŞIYAKA"));
        Assert.Equal(new[] { "Kâzım Dirik (Kız) Lisesi" }, await Names("kazim (kiz)"));
        Assert.Equal(new[] { "IŞIKLAR FEN LİSESİ" }, await Names("isiklar fen lisesi"));
        Assert.Empty(await Names("karsiyaka bornova"));
        Assert.Empty(await Names("50% [a]"));
    }

    [Fact]
    public void Mebi_five_field_filters_accept_YDT_and_legacy_language_aliases()
    {
        TargetReader.Validate(new("YKS", 2026, ProgramType: "Bachelor", University: "Ankara", Faculty: "Engineering", ProgramName: "Computer", ScoreType: "YDT"));
        TargetReader.Validate(new("YKS", 2026, ScoreType: "DİL"));
        Assert.Throws<BusinessRuleException>(() => TargetReader.Validate(new("YKS", 2026, ProgramType: "Doctorate")));
        Assert.Throws<BusinessRuleException>(() => TargetReader.Validate(new("YKS", 2026, Search: "legacy search")));
    }

    [Fact]
    public void Folding_removes_Turkish_marks_like_the_client()
    {
        Assert.Equal("karsiyaka cagdas gogus ozel umit", TurkishSearch.Fold("KARŞIYAKA Çağdaş Göğüs Özel Ümİt"));
        Assert.Equal("kazim", TurkishSearch.Fold("Kâzım"));
        Assert.Equal("afyonkarahisar", TurkishSearch.Fold("Afyonkarahi̇sar"));
    }

    private async Task<TargetUniversityProgram> Seed()
    {
        var law = TargetUniversityProgram.Create("101110001", "ANKARA ÜNİVERSİTESİ", "Hukuk", "HUKUK FAKÜLTESİ", "Bachelor", "EA");
        law.SetActive(true);
        var other = TargetUniversityProgram.Create("101110002", "ANKARA ÜNİVERSİTESİ", "Matematik", "FEN FAKÜLTESİ", "Bachelor", "SAY");
        other.SetActive(true);
        var school = TargetSchool.Create("mebi-lgs", Guid.NewGuid().ToString(), "IŞIKLAR FEN LİSESİ", "ANKARA", "ÇANKAYA", 475.14m);
        var another = TargetSchool.Create("mebi-lgs", Guid.NewGuid().ToString(), "ATATÜRK ANADOLU LİSESİ", "ANKARA", "ÇANKAYA", 400m);
        school.SetActive(true);
        another.SetActive(true);
        _db.AddRange(law, other, school, another);
        await _db.SaveChangesAsync();
        return law;
    }

    private static TargetAdmissionData Row(string code, string name, string scoreType, string faculty) =>
        new TargetAdmissionData(code, "Example University", name, scoreType, null, null, "DEVLET", "Bachelor", "İngilizce", null,
            null, null, 20, 20, 400, 450, null, null) with { Field = faculty };

    /// <summary>The containers run with the invariant culture, where "i".ToUpper() is "I" (never "İ").</summary>
    private sealed class InvariantCultureScope : IDisposable
    {
        private readonly CultureInfo culture = CultureInfo.CurrentCulture;
        public InvariantCultureScope() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        public void Dispose() => CultureInfo.CurrentCulture = culture;
    }
}
