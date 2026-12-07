using Curriculum.Application;
using Curriculum.Domain;
using Curriculum.Infrastructure;
using EduPlatform.Shared.Kernel.Exceptions;
using Microsoft.EntityFrameworkCore;
using Shared.IntegrationTests.Fixtures;

namespace Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B3.2b: the first-login wizard's target lists moved from Koçluk's onboarding service. Koçluk's tests run them on an
/// in-memory database (Shared.Curriculum.Testing); these run the same queries on PostgreSQL.
/// </summary>
public sealed class TargetListReaderTests : IAsyncLifetime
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

    private TargetListReader Lists => new(_db);

    private TargetSchool School(string name, string city, string district, string? type, bool active = true)
    {
        var school = TargetSchool.Create("meb", Guid.NewGuid().ToString(), name, city, district, 400);
        school.SetProgramDetails(type, null, null); school.SetActive(active); _db.TargetSchools.Add(school);
        return school;
    }

    private TargetUniversityProgram Program(string name, string university, string city, string scoreType, string programType = "Bachelor")
    {
        var program = TargetUniversityProgram.Create(Guid.NewGuid().ToString("N")[..9], university, name, "Fakülte", programType, scoreType);
        program.UpdateDetails(new(program.ProgramCode!, university, name, scoreType, city, null, "Devlet", programType, null, null, null, null,
            50, 50, 400, 450, 1000, null), 2026, 2025, null, "https://yokatlas.yok.gov.tr");
        program.SetActive(true); _db.TargetPrograms.Add(program);
        return program;
    }

    [Fact]
    public async Task Schools_are_listed_by_folded_city_with_one_entry_per_own_school_and_the_home_district_first()
    {
        // The catalog has one row per type, programme and language of a school; the student's own school is one school.
        var first = School("Balgat Mesleki ve Teknik Anadolu Lisesi", "ANKARA", "ÇANKAYA", "Mesleki ve Teknik Anadolu Lisesi");
        School("Balgat Mesleki ve Teknik Anadolu Lisesi", "ANKARA", "ÇANKAYA", "Mesleki ve Teknik Anadolu Lisesi");
        School("Keçiören Anadolu Lisesi", "ANKARA", "KEÇİÖREN", "Anadolu Lisesi");
        School("Ankara Fen Lisesi", "ANKARA", "ÇANKAYA", "Fen Lisesi");
        School("Kapanan Lise", "ANKARA", "ÇANKAYA", "Anadolu Lisesi", active: false);
        School("İzmir Fen Lisesi", "İZMİR", "BORNOVA", "Fen Lisesi");
        await _db.SaveChangesAsync();

        var cities = await Lists.SchoolCitiesAsync(default);
        Assert.Equal([("ANKARA", "Ankara", 4), ("İZMİR", "İzmir", 1)], cities.Select(x => (x.Value, x.Label, x.Count)));
        Assert.Equal(["Anadolu Lisesi", "Fen Lisesi", "Mesleki ve Teknik Anadolu Lisesi"],
            (await Lists.SchoolTypesAsync("Ankara", default)).Select(x => x.Value));

        var own = await Lists.SchoolsAsync("ankara", null, null, 1, default, district: "Keçiören");
        Assert.Equal(3, own.Total);
        Assert.Equal(("Keçiören Anadolu Lisesi", "Keçiören", true), (own.Items[0].Name, own.Items[0].District, own.Items[0].InHomeDistrict));
        Assert.Single(own.Items, x => x.Name.StartsWith("Balgat") && x.Type == "Mesleki ve Teknik Anadolu Lisesi");
        Assert.Equal("Mesleki ve Teknik Anadolu Lisesi", await Lists.OwnSchoolTypeAsync(first.Id, default));

        var targets = await Lists.SchoolsAsync("Ankara", "Fen Lisesi", null, 1, default);
        Assert.Equal(("Ankara Fen Lisesi", (decimal?)400), (targets.Items.Single().Name, targets.Items.Single().MinimumScore));
        Assert.Equal("Ankara Fen Lisesi", (await Lists.SchoolsAsync("Ankara", null, "fen ankara", 1, default)).Items.Single().Name);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Lists.SchoolsAsync(" ", null, null, 1, default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Lists.SchoolsAsync("Ankara", null, null, 0, default));
    }

    [Fact]
    public async Task Programmes_of_the_newest_year_are_listed_without_nationality_quotas_and_fields_group_variants()
    {
        Program("Bilgisayar Mühendisliği", "Ankara Üniversitesi", "ANKARA", "SAY");
        Program("Bilgisayar Mühendisliği (İngilizce)", "Ankara Üniversitesi", "ANKARA", "SAY");
        Program("Hukuk", "Ankara Üniversitesi", "ANKARA", "EA");
        Program("Ergoterapi (KKTC Uyruklu)", "Ankara Üniversitesi", "ANKARA", "SAY");
        Program("Tıp", "Girne Üniversitesi", "KIBRIS", "SAY");
        Program("Bilgisayar Programcılığı", "Ankara Üniversitesi", "ANKARA", "TYT", programType: "Associate");
        await _db.SaveChangesAsync();

        Assert.Equal(["ANKARA", "KIBRIS"], (await Lists.ProgramCitiesAsync("Bachelor", "SAY", default)).Select(x => x.Value));
        Assert.Equal(["Ankara Üniversitesi"], (await Lists.UniversitiesAsync("Bachelor", null, "Ankara", "ankara", default)).Select(x => x.Value));
        var programs = await Lists.ProgramsAsync("Bachelor", "SAY", "Ankara", "Ankara Üniversitesi", null, 1, default);
        Assert.DoesNotContain(programs.Items, x => x.Name.Contains("Uyruklu"));
        Assert.Contains(programs.Items, x => x.Name == "Bilgisayar Mühendisliği" && x.ScoreType == "SAY" && x.Rank == 1000);
        Assert.Equal(["Bilgisayar Programcılığı"],
            (await Lists.ProgramsAsync("Associate", "TYT", "Ankara", "Ankara Üniversitesi", null, 1, default)).Items.Select(x => x.Name));

        // One field per name and score type; variants are the same programme; önlisans is not listed.
        Assert.Equal([("Bilgisayar Mühendisliği", "SAY")], (await Lists.ProgramFieldsAsync("bilgisayar", default)).Select(x => (x.Name, x.ScoreType)));
        Assert.Empty(await Lists.ProgramFieldsAsync("..", default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Lists.ProgramCitiesAsync("Master", null, default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Lists.ProgramCitiesAsync("Bachelor", "XYZ", default));
    }
}
