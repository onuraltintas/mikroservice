using System.Text.Json.Nodes;
using Content.Domain.Bodies;

namespace Content.IntegrationTests;

/// <summary>ADR-002 F5: answers are scored on the server.</summary>
public sealed class QuestionScoringTests
{
    private static JsonNode Body(string interaction, double points = 2) =>
        JsonNode.Parse($$$"""{"stem":{"type":"doc","content":[]},"parts":[{"id":"p1","points":{{{points}}},"interaction":{{{interaction}}}}]}""")!;
    private static QuestionScore Score(string interaction, string answer, double points = 2) =>
        QuestionScoring.Score(Body(interaction, points), JsonNode.Parse($$$"""{"parts":{"p1":{{{answer}}}}}"""));

    [Fact]
    public void Choices_true_false_and_tables()
    {
        Assert.Equal(2.0, Score("""{"type":"single","correct":"B"}""", "\"B\"").Score);
        Assert.Equal(0.0, Score("""{"type":"single","correct":"B"}""", "\"C\"").Score);
        Assert.Equal(0.0, Score("""{"type":"multiple","correct":["A","C"],"scoring":"allOrNothing"}""", """["A"]""").Score);
        Assert.Equal(1.0, Score("""{"type":"multiple","correct":["A","C"],"scoring":"partial"}""", """["A"]""").Score);
        Assert.Equal(0.0, Score("""{"type":"multiple","correct":["A","C"],"scoring":"partial"}""", """["A","B"]""").Score);
        Assert.Equal(2.0, Score("""{"type":"trueFalse","correct":false}""", "false").Score);
        Assert.Equal(1.0, Score("""{"type":"trueFalseTable","correct":{"s1":true,"s2":false},"scoring":"partial"}""", """{"s1":true,"s2":true}""").Score);
    }

    [Fact]
    public void Written_and_numeric_answers()
    {
        Assert.True(Score("""{"type":"shortText","accepted":["İstanbul"]}""", "\"  istanbul \"").Parts[0].Correct);
        Assert.False(Score("""{"type":"shortText","accepted":["Çanakkale"]}""", "\"canakkale\"").Parts[0].Correct);
        Assert.True(Score("""{"type":"shortText","accepted":["Çanakkale"],"ignoreTurkishLetters":true}""", "\"canakkale\"").Parts[0].Correct);
        Assert.Equal(2.0, Score("""{"type":"numeric","answer":3.14,"tolerance":0.01}""", "\"3,145\"").Score);
        Assert.Equal(0.0, Score("""{"type":"numeric","answer":100,"tolerance":5,"toleranceKind":"percent"}""", "106").Score);
    }

    [Fact]
    public void Gaps_matching_ordering_and_manual_parts()
    {
        Assert.Equal(1.0, Score("""{"type":"gapText","gaps":[{"id":"g1","accepted":["pay"]},{"id":"g2","accepted":["payda"]}]}""", """{"g1":"pay","g2":"x"}""").Score);
        Assert.Equal(2.0, Score("""{"type":"gapSelect","gaps":[{"id":"g1","options":["a","b"],"correct":1}]}""", """{"g1":1}""").Score);
        Assert.Equal(2.0, Score("""{"type":"match","pairs":[{"left":"l1","right":"r1"},{"left":"l2","right":"r2"}],"scoring":"partial"}""", """[{"left":"l1","right":"r1"},{"left":"l2","right":"r2"}]""").Score);
        Assert.Equal(1.0, Score("""{"type":"order","correctOrder":["a","b","c","d"],"scoring":"partial"}""", """["a","b","d","c"]""").Score);
        Assert.Equal(2.0, Score("""{"type":"chemFormula","answer":"2H2 + O2 -> 2H2O","check":"sameSpecies"}""", "\"O2+2H2->2H2O\"").Score);
        var essay = Score("""{"type":"essay","rubric":[]}""", "\"metin\"");
        Assert.True(essay.NeedsManual);
        Assert.True(Score("""{"type":"expression","answer":"2x+2","check":"equivalent"}""", "\"2(x+1)\"").NeedsManual);
        Assert.False(Score("""{"type":"expression","answer":"2x+2","check":"equivalent"}""", "\"2x + 2\"").NeedsManual);
    }

    [Fact]
    public void An_unanswered_part_scores_zero_and_the_parts_add_up()
    {
        var body = JsonNode.Parse("""{"parts":[{"id":"a","points":1,"interaction":{"type":"single","correct":"A"}},{"id":"b","points":3,"interaction":{"type":"trueFalse","correct":true}}]}""");
        var score = QuestionScoring.Score(body, JsonNode.Parse("""{"parts":{"b":true}}"""));
        Assert.Equal((3.0, 4.0), (score.Score, score.Max));
        Assert.Equal(false, score.Parts[0].Correct);
    }
}
