using Content.Domain;
using Content.Domain.Bodies;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.IntegrationTests;

/// <summary>
/// A question is placed in the curriculum before it is written (at least the lesson), is saved only when its body
/// fits the schema, and goes to review only when nothing is missing: body, topic, primary outcome, difficulty.
/// </summary>
public sealed class QuestionItemTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Author = Guid.NewGuid();

    public const string Finished = """
        {"stem":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"1/2 + 1/4 = ?"}]}]},
         "parts":[{"id":"a","points":1,"interaction":{"type":"single","correct":"A","choices":[
           {"id":"A","content":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"3/4"}]}]}},
           {"id":"B","content":{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"2/6"}]}]}}]}}]}
        """;

    public const string Unfinished = """
        {"stem":{"type":"doc","content":[]},"parts":[{"id":"a","points":1,"interaction":{"type":"single","choices":[]}}]}
        """;

    public static ContentClassification Lesson() => ContentClassification.Empty with
    {
        Grade = 6, ExamCodes = ["lgs"], Lesson = new CurriculumRef(Guid.NewGuid(), "Matematik")
    };

    public static ContentClassification Placed() => Lesson() with
    {
        Unit = new CurriculumRef(Guid.NewGuid(), "Kesirlerle işlemler"),
        Topic = new CurriculumRef(Guid.NewGuid(), "Kesirlerle toplama"),
        Outcomes = [new OutcomeLink(Guid.NewGuid(), "M.6.1.3.2", "Kesirlerle toplama ve çıkarma işlemlerini yapar.", OutcomeRole.Primary)],
        Difficulty = 2, Bloom = BloomLevel.Apply, Purpose = QuestionPurpose.Practice
    };

    private static ContentItem Question(string body, ContentClassification classification) =>
        ContentItem.Create(Guid.NewGuid(), ContentType.Question, "Kesirlerde toplama", QuestionBody.SchemaVersion, body, Author, Now, classification);

    [Fact]
    public void A_question_cannot_be_started_without_a_lesson()
    {
        var error = Assert.Throws<BusinessRuleException>(() => Question(Finished, ContentClassification.Empty));
        Assert.Equal("Content.LessonRequired", error.Code);
    }

    [Fact]
    public void A_body_that_breaks_the_schema_is_not_saved_and_every_issue_comes_back()
    {
        var error = Assert.Throws<ContentBodyRejectedException>(() => Question("""{"stem":{"type":"doc","content":[{"type":"script"}]},"parts":"x"}""", Lesson()));

        Assert.Equal("Content.BodyStructure", error.Code);
        Assert.Contains(error.Issues, issue => issue.Code == "RichText.UnknownBlock");
        Assert.Contains(error.Issues, issue => issue.Code == "Question.PartsMissing");
    }

    [Fact]
    public void An_unfinished_draft_is_saved_and_lists_what_is_missing_but_cannot_go_to_review()
    {
        var item = Question(Unfinished, Lesson());

        var codes = item.ReviewIssues().Select(issue => issue.Code).ToArray();
        Assert.Contains("Question.StemEmpty", codes);
        Assert.Contains("Classification.TopicMissing", codes);
        Assert.Contains("Classification.PrimaryOutcomeMissing", codes);
        Assert.Contains("Classification.DifficultyMissing", codes);

        var error = Assert.Throws<ContentBodyRejectedException>(() => item.SubmitForReview(Now));
        Assert.Equal("Content.NotReadyForReview", error.Code);
        Assert.Equal(ContentStatus.Draft, item.Versions[0].Status);
    }

    [Fact]
    public void A_finished_and_placed_question_goes_to_review()
    {
        var item = Question(Unfinished, Lesson());
        item.EditDraft(QuestionBody.SchemaVersion, Finished, Now);
        item.Classify(Placed(), Now);

        Assert.Empty(item.ReviewIssues());
        item.SubmitForReview(Now);
        Assert.Equal(ContentStatus.InReview, item.Versions[0].Status);
    }

    [Fact]
    public void Classification_rules_hold()
    {
        Assert.Equal("Content.OnePrimaryOutcome", Assert.Throws<BusinessRuleException>(() => Placed() with
        {
            Outcomes =
            [
                new OutcomeLink(Guid.NewGuid(), "A", "a", OutcomeRole.Primary),
                new OutcomeLink(Guid.NewGuid(), "B", "b", OutcomeRole.Primary)
            ]
        }.Normalize()).Code);
        Assert.Equal("Content.DifficultyInvalid", Assert.Throws<BusinessRuleException>(() => (Placed() with { Difficulty = 6 }).Normalize()).Code);
        Assert.Equal("Content.LessonRequired", Assert.Throws<BusinessRuleException>(() =>
            (ContentClassification.Empty with { Topic = new CurriculumRef(Guid.NewGuid(), "x") }).Normalize()).Code);

        var normalized = (Placed() with { ExamCodes = ["lgs", "LGS", " tyt "], Keywords = ["kesir", "Kesir", ""] }).Normalize();
        Assert.Equal(["LGS", "TYT"], normalized.ExamCodes);
        Assert.Single(normalized.Keywords);

        var issues = new BodyIssueList();
        (Placed() with { Purpose = QuestionPurpose.PastExam }).CheckReadyForReview(ContentType.Question, issues);
        Assert.Equal(["Classification.PastExamSource"], issues.Items.Select(issue => issue.Code).ToArray());
    }
}
