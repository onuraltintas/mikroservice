using System.Text.Json.Nodes;
using Content.Domain;
using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.IntegrationTests;

/// <summary>ADR-002 F2: the test body (assessment/1) and the template rules.</summary>
public sealed class AssessmentBodyTests
{
    private static readonly Guid Q1 = Guid.NewGuid(), Q2 = Guid.NewGuid();

    private static JsonObject Form(params JsonObject[] items) => new()
    {
        ["kind"] = "test",
        ["settings"] = new JsonObject { ["wrongPenalty"] = 0.25, ["shuffleItems"] = true },
        ["sections"] = new JsonArray(new JsonObject { ["id"] = "s1", ["title"] = "Matematik", ["items"] = new JsonArray(items.Select(i => (JsonNode)i).ToArray()) })
    };

    private static JsonObject Item(Guid id, int version = 1) => new() { ["contentId"] = id.ToString(), ["versionNo"] = version };

    private static string[] Codes(BodyIssueList issues, BodyIssueLevel level) => issues.Items.Where(i => i.Level == level).Select(i => i.Code).ToArray();

    [Fact]
    public void A_finished_form_has_no_issues_and_lists_its_items_in_order()
    {
        var body = Form(Item(Q2, 3), Item(Q1));
        Assert.Empty(AssessmentBody.Check(body).Items);
        Assert.Equal(new[] { (Q2, 3), (Q1, 1) }, AssessmentBody.Items(body).ToArray());
    }

    [Fact]
    public void Broken_forms_are_structure_issues_and_an_empty_section_only_keeps_it_out_of_review()
    {
        var repeated = Form(Item(Q1), Item(Q1, 2));
        repeated["kind"] = "quiz";
        repeated["settings"]!["wrongPenalty"] = 2;
        Assert.Equal(new[] { "Assessment.Kind", "Assessment.Penalty", "Assessment.ItemRepeated" }, Codes(AssessmentBody.Check(repeated), BodyIssueLevel.Structure));
        Assert.Equal(new[] { "Assessment.SectionEmpty" }, Codes(AssessmentBody.Check(Form()), BodyIssueLevel.Completeness));
        Assert.Contains("Assessment.ItemRef", Codes(AssessmentBody.Check(Form(new JsonObject { ["contentId"] = "x" })), BodyIssueLevel.Structure));
    }

    [Fact]
    public void A_template_needs_a_lesson_and_a_count_for_each_section()
    {
        var now = DateTime.UtcNow;
        var lgs = AssessmentTemplate.Create("LGS-Sayisal", "LGS sayısal", "lgs", 80, 1.0 / 3, [new("Matematik", Guid.NewGuid(), 20), new("Fen", Guid.NewGuid(), 20)], now);
        Assert.Equal("lgs-sayisal", lgs.Code);
        Assert.Equal(40, lgs.QuestionCount);
        Assert.Equal(0.3333, lgs.WrongPenalty);
        Assert.Throws<BusinessRuleException>(() => AssessmentTemplate.Create("x", "Kısa kod", null, null, 0, [new("M", Guid.NewGuid(), 1)], now));
        Assert.Throws<BusinessRuleException>(() => AssessmentTemplate.Create("bos", "Ders yok", null, null, 0, [new("M", Guid.Empty, 1)], now));
        Assert.Throws<BusinessRuleException>(() => AssessmentTemplate.Create("cok", "Çok", null, null, 0, [new("M", Guid.NewGuid(), 301)], now));
    }
}
