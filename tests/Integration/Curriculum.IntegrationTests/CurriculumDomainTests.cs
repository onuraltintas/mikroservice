using Curriculum.Domain;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Curriculum.IntegrationTests;

/// <summary>The tree keeps Koçluk's rules and ids (ADR-003).</summary>
public sealed class CurriculumDomainTests
{
    private static string Code(Action action) => Assert.Throws<BusinessRuleException>(action).Code;

    [Fact]
    public void Records_keep_the_id_they_are_given_and_refuse_an_empty_one()
    {
        var id = Guid.NewGuid();
        Assert.Equal(id, CurriculumExam.Create(id, "ags", "Akademi Giriş Sınavı", 5).Id);
        Assert.Equal("Curriculum.IdRequired", Code(() => CurriculumExam.Create(Guid.Empty, "AGS", "AGS", 5)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("YÖKDİL")]
    [InlineData("OABT-TUR")]
    [InlineData("ABCDEFGHIJK")]
    public void An_exam_code_is_1_to_10_of_A_to_Z_digits_and_underscore(string code) =>
        Assert.Equal("Curriculum.ExamCodeInvalid", Code(() => CurriculumExam.Create(Guid.NewGuid(), code, "Ad", 0)));

    [Fact]
    public void Exam_codes_are_upper_case_and_a_lesson_normalises_its_exam_code()
    {
        Assert.Equal("OABT_TUR", CurriculumExam.Create(Guid.NewGuid(), " oabt_tur ", "ÖABT Türkçe", 6).Code);
        var lesson = CurriculumLesson.Create(Guid.NewGuid(), "km3", "l1", "Türkçe", null, "tyt", null, true);
        Assert.Equal("TYT", lesson.ExamCode);
        Assert.Equal("Curriculum.LessonInvalid", Code(() => CurriculumLesson.Create(Guid.NewGuid(), "km3", "l2", "Türkçe", 13, null, null, true)));
    }

    [Fact]
    public void A_topic_cannot_be_its_own_parent_and_needs_its_lesson_and_unit()
    {
        var id = Guid.NewGuid();
        Assert.Equal("Curriculum.TopicInvalid",
            Code(() => CurriculumTopic.Create(id, "s", "t", Guid.NewGuid(), Guid.NewGuid(), id, "Konu", 1, true)));
        Assert.Equal("Curriculum.TopicInvalid",
            Code(() => CurriculumTopic.Create(Guid.NewGuid(), "s", "t", Guid.Empty, Guid.NewGuid(), null, "Konu", 1, true)));
    }

    [Fact]
    public void An_official_outcome_needs_its_page_and_an_exam_skill_outcome_its_link()
    {
        var edition = Guid.NewGuid(); var topic = Guid.NewGuid();
        Assert.Equal(12, CurriculumOutcome.Create(Guid.NewGuid(), edition, topic, null, "M.8.1.1", "Kazanım", null, 12,
            OutcomeSourceKinds.Official, null, 1, false).SourcePage);
        Assert.Equal("Curriculum.OutcomeInvalid", Code(() => CurriculumOutcome.Create(Guid.NewGuid(), edition, topic, null, "M.8.1.2", "Kazanım",
            null, null, OutcomeSourceKinds.Official, null, 1, false)));
        Assert.Equal("Curriculum.OutcomeInvalid", Code(() => CurriculumOutcome.Create(Guid.NewGuid(), edition, topic, null, "S.1", "Beceri",
            null, null, OutcomeSourceKinds.ExamSkill, null, 1, false)));
        Assert.Equal("Curriculum.OutcomeInvalid", Code(() => CurriculumOutcome.Create(Guid.NewGuid(), edition, topic, null, "S.2", "Beceri",
            null, null, OutcomeSourceKinds.ExamSkill, "http://osym.gov.tr/", 1, false)));
    }

    [Fact]
    public void A_micro_outcome_hangs_under_another_outcome_but_never_under_itself()
    {
        var parent = Guid.NewGuid(); var id = Guid.NewGuid();
        var micro = CurriculumOutcome.Create(id, Guid.NewGuid(), Guid.NewGuid(), parent, "M.8.1.1.a", "Alt kazanım", null, 12,
            OutcomeSourceKinds.Official, null, 1, false);
        Assert.Equal(parent, micro.ParentOutcomeId);
        Assert.Equal("Curriculum.OutcomeInvalid", Code(() => CurriculumOutcome.Create(id, Guid.NewGuid(), Guid.NewGuid(), id, "X", "X",
            null, 1, OutcomeSourceKinds.Official, null, 1, false)));
    }

    [Theory]
    [InlineData("AYT", "TYT", "AYT.MAT", null)]
    [InlineData("YDT", "DIL", "YDT.EN", null)]
    [InlineData("TYT", "TYT", "TYT.MAT", "English")]
    [InlineData("TYT", "TYT", "AYT.MAT", null)]
    public void A_yks_scope_keeps_the_exam_score_type_test_and_language_rules(string exam, string score, string test, string? language) =>
        Assert.Equal("Curriculum.YksScopeInvalid", Code(() => YksScope.Create(Guid.NewGuid(), exam, score, test, language, "ÖSYM 2026")));

    [Fact]
    public void Approving_a_link_records_the_reviewer_and_clears_a_rejection()
    {
        var link = TopicOutcome.Create(Guid.NewGuid(), Guid.NewGuid(), "KM2 eşleme");
        var reviewer = Guid.NewGuid(); var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        link.Reject(reviewer, now);
        link.Approve(reviewer, now);
        Assert.True(link.IsApproved);
        Assert.False(link.IsRejected);
        Assert.Equal((reviewer, now), (link.ReviewedBy!.Value, link.ReviewedAt!.Value));
    }
}
