using TargetSchool = Curriculum.Domain.TargetSchool;
using TargetUniversityProgram = Curriculum.Domain.TargetUniversityProgram;
using Coaching.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Identity.API.IntegrationTests;

public sealed class CoachingSchoolVerifiedLocationTests
{
    private static TargetSchool School() => TargetSchool.Create("source", "school", "School", "ANKARA", "ÇANKAYA (MERKEZ)", null);

    [Fact]
    public void LegacySchoolDoesNotInferLocationIdentifiers()
    {
        var school = School();
        Assert.Null(school.ProvinceId);
        Assert.Null(school.DistrictId);
        Assert.Equal("ÇANKAYA (MERKEZ)", school.District);
    }

    [Fact]
    public void VerifiedIdentifiersAreStoredTogetherWithoutChangingSourceNames()
    {
        var school = School();
        school.SetVerifiedLocation("TUR006", "TUR006007");
        Assert.Equal("TUR006", school.ProvinceId);
        Assert.Equal("TUR006007", school.DistrictId);
        Assert.Equal("ANKARA", school.City);
        Assert.Equal("ÇANKAYA (MERKEZ)", school.District);
    }

    [Theory]
    [InlineData("", "district")]
    [InlineData("province", " ")]
    public void InvalidIdentifiersCannotPartiallyChangeLocation(string province, string district)
    {
        var school = School();
        Assert.Throws<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(() => school.SetVerifiedLocation(province, district));
        Assert.Null(school.ProvinceId);
        Assert.Null(school.DistrictId);
    }

    [Fact]
    public void KoclukKeepsNoSchoolCatalog()
    {
        // ADR-003 B4c-2: schools are the curriculum service's (these rules are its entity's); Koçluk stores only the chosen id.
        using var db = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>()
            .UseNpgsql("Host=localhost;Database=unused;Username=unused;Password=unused").Options);
        Assert.DoesNotContain(db.Model.GetEntityTypes(), x => x.GetTableName() is "target_catalog" or "score_models" or "score_model_versions");
    }
}
