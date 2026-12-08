using TargetSchool = Curriculum.Domain.TargetSchool;
using TargetUniversityProgram = Curriculum.Domain.TargetUniversityProgram;

namespace Identity.API.IntegrationTests;

/// <summary>ADR-003 B4c-2: the target catalog is the curriculum service's; its entity keeps the rules Koçluk once had.</summary>
public sealed class CoachingTargetCatalogTests
{
    [Theory]
    [InlineData("DİL","lisans","YDT","Bachelor")]
    [InlineData("dil","LİSANS","YDT","Bachelor")]
    [InlineData("SÖZ","önlisans","SOZ","Associate")]
    public void TurkishCatalogLabelsUseValidUnicode(string score,string degree,string expectedScore,string expectedDegree)
    {
        var program=TargetUniversityProgram.Create("code","University","Program",null,degree,score);
        Assert.Equal(expectedScore,program.ScoreType);Assert.Equal(expectedDegree,program.ProgramType);
    }
    [Fact]
    public void UniversityProgramStoresIdentityOnlyAndNormalizesLanguageProgramsToYdt()
    {
        var program = TargetUniversityProgram.Create("106510077", "University", "Program", "Engineering Faculty", "Bachelor", "DİL");
        Assert.False(program.IsActive);
        Assert.Equal("106510077", program.ProgramCode);
        Assert.Equal("YDT", program.ScoreType);
        Assert.Equal("Engineering Faculty", program.FacultyName);
        Assert.Equal("Bachelor", program.ProgramType);
    }

    [Fact]
    public void School_PreservesLocationAndUnknownScore()
    {
        var school = TargetSchool.Create("catalog", "s1", "School", "ADANA", "CEYHAN", null);
        Assert.False(school.IsActive);
        Assert.Null(school.MinimumScore);
        Assert.Null(school.ScoreYear);
        Assert.Equal("CEYHAN", school.District);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(501)]
    public void School_RejectsInvalidScore(int score) => Assert.Throws<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(
        () => TargetSchool.Create("catalog", "s1", "School", "City", "District", score));

    [Fact]
    public void Program_RejectsMissingIdentityAndUnknownProgramType()
    {
        Assert.Throws<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(() => TargetUniversityProgram.Create("", "University", "Program", null, "Bachelor", "SAY"));
        Assert.Throws<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(() => TargetUniversityProgram.Create("code", " ", "Program", null, "Bachelor", "SAY"));
        Assert.Throws<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(() => TargetUniversityProgram.Create("code", "University", "Program", null, "Certificate", "SAY"));
    }
}
