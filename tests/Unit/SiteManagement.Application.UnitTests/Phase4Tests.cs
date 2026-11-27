using FluentAssertions;
using SiteManagement.Application;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>MT940 statements (card payments, reminders and statement matching are covered by the integration tests).</summary>
public sealed class Phase4Tests
{
    [Fact]
    public void Mt940Parser_ParsesIncomingCreditsAndOutgoingDebits()
    {
        var mt940 = """
            :20:STMT20261126
            :61:2611261126C1450,00NTRFNONREF
            :86:Zeynep Kaya Daire 2 Kasim Aidati
            :61:2611251125D8420,50NTRFNONREF
            :86:BEDAS Ortak Alan Elektrik Faturasi
            """;

        var lines = Mt940Parser.Parse(mt940);
        lines.Should().HaveCount(2);
        lines[0].IsIncoming.Should().BeTrue();
        lines[0].AmountMinorUnits.Should().Be(145_000);
        lines[1].IsIncoming.Should().BeFalse();
        lines[1].AmountMinorUnits.Should().Be(842_050);
    }
}
