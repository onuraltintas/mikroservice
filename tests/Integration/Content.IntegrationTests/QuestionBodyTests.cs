using System.Text.Json.Nodes;
using Content.Domain.Bodies;

namespace Content.IntegrationTests;

/// <summary>
/// The question body schema 1: rich text limited to the editor's nodes, and one interaction per part with its
/// correct answer. Structure issues block saving; completeness issues only block sending to review.
/// </summary>
public sealed class QuestionBodyTests
{
    private static JsonNode Doc(string text) => JsonNode.Parse($$"""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"{{text}}"}]}]}""")!;

    private static JsonObject Question(JsonObject interaction, JsonNode? stem = null) => new()
    {
        ["stem"] = stem ?? Doc("Soru"),
        ["parts"] = new JsonArray(new JsonObject { ["id"] = "a", ["points"] = 1, ["interaction"] = interaction.DeepClone() })
    };

    private static JsonObject Choices(params string[] texts) => new()
    {
        ["type"] = "single",
        ["choices"] = new JsonArray(texts.Select((text, i) => (JsonNode)new JsonObject { ["id"] = ((char)('A' + i)).ToString(), ["content"] = Doc(text) }).ToArray())
    };

    private static string[] Codes(BodyIssueList issues, BodyIssueLevel level) =>
        issues.Items.Where(item => item.Level == level).Select(item => item.Code).ToArray();

    [Fact]
    public void A_finished_single_choice_question_has_no_issues()
    {
        var interaction = Choices("3/4", "2/6");
        interaction["correct"] = "A";
        var stem = JsonNode.Parse("""
            {"type":"doc","content":[{"type":"paragraph","content":[
              {"type":"text","text":"Toplam: ","marks":[{"type":"bold"}]},
              {"type":"inlineMath","attrs":{"latex":"\\frac{1}{2}+\\frac{1}{4}"}},
              {"type":"inlineMath","attrs":{"latex":"\\ce{2H2 + O2 -> 2H2O}"}}]},
              {"type":"premiseList","content":[{"type":"listItem","content":[{"type":"paragraph","content":[{"type":"text","text":"I. öncül"}]}]}]},
              {"type":"image","attrs":{"assetId":"5f7a1c2e-0000-4000-8000-000000000001","alt":"Pasta dilimleri","width":60}}]}
            """);

        var issues = QuestionBody.Check(Question(interaction, stem));

        Assert.Empty(issues.Items);
    }

    [Fact]
    public void A_draft_without_a_correct_answer_and_with_an_empty_choice_can_be_saved_but_not_reviewed()
    {
        var issues = QuestionBody.Check(Question(Choices("3/4", "")));

        Assert.False(issues.HasStructureIssues);
        Assert.Contains("Question.CorrectMissing", Codes(issues, BodyIssueLevel.Completeness));
        Assert.Contains("Question.ItemEmpty", Codes(issues, BodyIssueLevel.Completeness));
        Assert.Contains(issues.Items, item => item.Path == "$.parts[0].interaction.choices[1].content");
    }

    [Fact]
    public void Unknown_nodes_marks_and_interaction_types_are_structure_issues()
    {
        var stem = JsonNode.Parse("""{"type":"doc","content":[{"type":"iframe"},{"type":"paragraph","content":[{"type":"text","text":"x","marks":[{"type":"color"}]}]}]}""");
        var issues = QuestionBody.Check(Question(new JsonObject { ["type"] = "slotMachine" }, stem));

        Assert.Contains("RichText.UnknownBlock", Codes(issues, BodyIssueLevel.Structure));
        Assert.Contains("RichText.UnknownMark", Codes(issues, BodyIssueLevel.Structure));
        Assert.Contains("Question.InteractionType", Codes(issues, BodyIssueLevel.Structure));
    }

    [Fact]
    public void An_image_without_alternative_text_is_not_finished()
    {
        var stem = JsonNode.Parse("""{"type":"doc","content":[{"type":"image","attrs":{"assetId":"5f7a1c2e-0000-4000-8000-000000000001"}}]}""");
        var interaction = Choices("a", "b");
        interaction["correct"] = "A";

        var issues = QuestionBody.Check(Question(interaction, stem));

        Assert.Equal(["RichText.AltMissing"], Codes(issues, BodyIssueLevel.Completeness));
    }

    [Fact]
    public void Gaps_in_the_text_and_gap_answers_must_match()
    {
        var stem = JsonNode.Parse("""
            {"type":"doc","content":[{"type":"paragraph","content":[
              {"type":"text","text":"Suyun formülü "},{"type":"gap","attrs":{"id":"g1"}},{"type":"text","text":", tuzun "},{"type":"gap","attrs":{"id":"g2"}}]}]}
            """);
        var interaction = new JsonObject
        {
            ["type"] = "gapText",
            ["gaps"] = new JsonArray(
                new JsonObject { ["id"] = "g1", ["accepted"] = new JsonArray("H2O", "H₂O") },
                new JsonObject { ["id"] = "g9", ["accepted"] = new JsonArray("NaCl") })
        };

        var issues = QuestionBody.Check(Question(interaction, stem));

        var incomplete = Codes(issues, BodyIssueLevel.Completeness);
        Assert.Contains("Question.GapNotInText", incomplete);
        Assert.Contains("Question.GapUndefined", incomplete);
    }

    [Fact]
    public void Matching_classification_and_ordering_check_their_answers()
    {
        static JsonArray Items(params string[] ids) => new(ids.Select(id => (JsonNode)new JsonObject { ["id"] = id, ["content"] = Doc(id) }).ToArray());

        var match = new JsonObject
        {
            ["type"] = "match", ["left"] = Items("l1", "l2"), ["right"] = Items("r1", "r2"),
            ["pairs"] = new JsonArray(new JsonObject { ["left"] = "l1", ["right"] = "r1" }, new JsonObject { ["left"] = "l1", ["right"] = "r2" })
        };
        Assert.Contains("Question.PairOneToOne", Codes(QuestionBody.Check(Question(match)), BodyIssueLevel.Structure));

        var classify = new JsonObject
        {
            ["type"] = "classify", ["categories"] = Items("canli", "cansiz"), ["items"] = Items("kedi", "tas"),
            ["correct"] = new JsonObject { ["kedi"] = "canli" }
        };
        Assert.Contains("Question.CorrectMissing", Codes(QuestionBody.Check(Question(classify)), BodyIssueLevel.Completeness));

        var order = new JsonObject { ["type"] = "order", ["items"] = Items("a", "b", "c"), ["correctOrder"] = new JsonArray("c", "a", "b") };
        Assert.Empty(QuestionBody.Check(Question(order)).Items);
    }

    [Fact]
    public void Numeric_answers_take_a_tolerance_and_a_unit_and_formulas_need_parameters()
    {
        var numeric = new JsonObject { ["type"] = "numeric", ["answer"] = 9.8, ["tolerance"] = 0.1, ["toleranceKind"] = "absolute", ["unit"] = "m/s²" };
        Assert.Empty(QuestionBody.Check(Question(numeric)).Items);

        var formula = new JsonObject { ["type"] = "numeric", ["answer"] = new JsonObject { ["formula"] = "a*b" } };
        Assert.Contains("Question.FormulaWithoutParameters", Codes(QuestionBody.Check(Question(formula)), BodyIssueLevel.Structure));

        var withParameters = Question(formula);
        withParameters["parameters"] = new JsonArray(
            new JsonObject { ["name"] = "a", ["min"] = 1, ["max"] = 9, ["step"] = 1 },
            new JsonObject { ["name"] = "b", ["min"] = 2, ["max"] = 2, ["step"] = 1 });
        Assert.Equal(["Question.ParameterRange"], Codes(QuestionBody.Check(withParameters), BodyIssueLevel.Structure));
    }

    [Fact]
    public void Stem_graphs_molecules_and_drawing_answers_are_checked()
    {
        var stem = JsonNode.Parse("""
            {"type":"doc","content":[
              {"type":"graph","attrs":{"board":{"xMin":-5,"xMax":5,"yMin":-5,"yMax":5},"alt":"y = x² parabolü"}},
              {"type":"molecule","attrs":{"structure":"","alt":"Etanol"}}]}
            """);
        var plot = new JsonObject
        {
            ["type"] = "plot",
            ["board"] = new JsonObject { ["xMin"] = 5, ["xMax"] = -5, ["yMin"] = -5, ["yMax"] = 5 },
            ["expected"] = new JsonArray(new JsonObject { ["kind"] = "parabola", ["vertex"] = new JsonArray(0, 0), ["a"] = 1 })
        };

        var issues = QuestionBody.Check(Question(plot, stem));

        Assert.Contains("RichText.MoleculeEmpty", Codes(issues, BodyIssueLevel.Completeness));
        Assert.Contains("Question.BoardWindow", Codes(issues, BodyIssueLevel.Structure));
    }

    [Fact]
    public void A_multi_part_question_needs_unique_part_ids_and_each_part_its_own_interaction()
    {
        var single = Choices("x", "y");
        single["correct"] = "A";
        var body = new JsonObject
        {
            ["stem"] = Doc("Deney düzeneği"),
            ["parts"] = new JsonArray(
                new JsonObject { ["id"] = "a", ["points"] = 2, ["interaction"] = single },
                new JsonObject { ["id"] = "a", ["points"] = 0, ["interaction"] = new JsonObject { ["type"] = "essay", ["rubric"] = new JsonArray() } })
        };

        var codes = Codes(QuestionBody.Check(body), BodyIssueLevel.Structure);

        Assert.Contains("Question.PartIdTaken", codes);
        Assert.Contains("Question.PointsRange", codes);
    }

    [Fact]
    public void Every_catalogue_type_is_known_and_people_score_only_essays_audio_and_uploads()
    {
        Assert.Equal(26, QuestionBody.Interactions.Count);
        Assert.Equal(["essay", "audio", "upload"], QuestionBody.Interactions.Where(pair => !pair.Value).Select(pair => pair.Key).ToArray());
    }
}
