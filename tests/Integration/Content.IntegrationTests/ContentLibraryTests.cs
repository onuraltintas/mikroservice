using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.IntegrationTests;

/// <summary>A library is the ownership and permission scope of content (ADR-002, decision 8).</summary>
public sealed class ContentLibraryTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_platform_library_keeps_a_lowercase_code_and_a_trimmed_name()
    {
        var library = ContentLibrary.CreatePlatform("  LGS-Matematik ", "  LGS Matematik soru havuzu ", Now);

        Assert.Equal("lgs-matematik", library.Code);
        Assert.Equal("LGS Matematik soru havuzu", library.Name);
        Assert.Equal(LibraryOwnerType.Platform, library.OwnerType);
        Assert.Null(library.InstitutionId);
        Assert.True(library.IsActive);
        Assert.Equal(Now, library.CreatedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("lgs matematik")]
    [InlineData("-lgs")]
    [InlineData("lgs-")]
    [InlineData("lgş")]
    [InlineData("abcdefghijabcdefghijabcdefghijabcdefghijabcdefghijabcdefghij1")]
    public void A_code_is_2_to_60_lowercase_letters_digits_and_inner_hyphens(string code)
    {
        var error = Assert.Throws<BusinessRuleException>(() => ContentLibrary.CreatePlatform(code, "Ad", Now));
        Assert.Equal("Content.LibraryCodeInvalid", error.Code);
    }

    [Fact]
    public void A_name_is_required_and_at_most_200_characters()
    {
        Assert.Equal("Content.LibraryNameInvalid",
            Assert.Throws<BusinessRuleException>(() => ContentLibrary.CreatePlatform("lgs", " ", Now)).Code);
        Assert.Equal("Content.LibraryNameInvalid",
            Assert.Throws<BusinessRuleException>(() => ContentLibrary.CreatePlatform("lgs", new string('a', 201), Now)).Code);
    }

    [Fact]
    public void An_institution_library_belongs_to_one_institution()
    {
        var institution = Guid.NewGuid();
        var library = ContentLibrary.CreateForInstitution("kurum-sorulari", "Kurum soruları", institution, Now);

        Assert.Equal(LibraryOwnerType.Institution, library.OwnerType);
        Assert.Equal(institution, library.InstitutionId);
        Assert.Equal("Content.LibraryInstitutionRequired",
            Assert.Throws<BusinessRuleException>(() => ContentLibrary.CreateForInstitution("kurum", "Kurum", Guid.Empty, Now)).Code);
    }

    [Fact]
    public void Renaming_and_deactivating_record_the_time()
    {
        var library = ContentLibrary.CreatePlatform("tyt", "TYT", Now);
        var later = Now.AddHours(1);

        library.Rename("TYT soru havuzu", later);
        library.Deactivate(later);

        Assert.Equal("TYT soru havuzu", library.Name);
        Assert.False(library.IsActive);
        Assert.Equal(later, library.UpdatedAt);
    }
}
