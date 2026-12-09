using Content.Application;

namespace Content.IntegrationTests;

/// <summary>ADR-002 F5: AI answers become question/1 drafts, or are reported.</summary>
public sealed class AiDraftParserTests
{
    [Fact]
    public void A_model_answer_becomes_drafts_with_formulas_and_what_is_wrong_is_listed()
    {
        var text = """
            Taslaklar aşağıda:
            {"questions":[
              {"title":"Kesir toplama","stem":"$\\frac{1}{2}+\\frac{1}{4}$ kaçtır?","choices":["1/4","3/4","1","2/6"],"correct":"B","solution":"Paydalar eşitlenir."},
              {"title":"Eksik","stem":"Soru","choices":["a"],"correct":"A"}
            ]}
            """;
        var drafts = AiDraftParser.Parse(text, "single");
        Assert.Equal(2, drafts.Count);
        Assert.Empty(drafts[0].Issues);
        var raw = drafts[0].Body.GetRawText();
        Assert.Contains("inlineMath", raw);
        Assert.Contains("\"correct\":\"B\"", raw);
        Assert.Contains("Şık sayısı yetersiz.", drafts[1].Issues);
        Assert.Empty(AiDraftParser.Parse("yanıt yok", "single"));
        var tf = AiDraftParser.Parse("""{"questions":[{"title":"t","stem":"Güneş bir yıldızdır.","correct":true}]}""", "trueFalse");
        Assert.Contains("\"correct\":true", tf[0].Body.GetRawText());
    }
}
