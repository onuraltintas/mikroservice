using Xunit;
using SiteManagement.Application;

namespace SiteManagement.Application.UnitTests;

/// <summary>07.12.2026: units and blocks are listed in the order people count them.</summary>
public sealed class NaturalComparerTests
{
    [Fact]
    public void Numbers_inside_names_count_as_numbers()
    {
        string[] units = ["H-10", "H-9", "H-1", "12A", "2", "12", "1", "H-16", "h-2", "B Blok", "A Blok", "Ç Blok", "C Blok", "007"];
        var ordered = units.Order(NaturalComparer.Instance).ToArray();
        Assert.Equal(["1", "2", "007", "12", "12A", "A Blok", "B Blok", "C Blok", "Ç Blok", "H-1", "h-2", "H-9", "H-10", "H-16"], ordered);
    }

    [Fact]
    public void Equal_texts_and_nulls_have_a_stable_order()
    {
        Assert.Equal(0, NaturalComparer.Instance.Compare("A-1", "A-1"));
        Assert.True(NaturalComparer.Instance.Compare(null, "1") < 0);
        Assert.True(NaturalComparer.Instance.Compare("01", "1") != 0);
    }
}
