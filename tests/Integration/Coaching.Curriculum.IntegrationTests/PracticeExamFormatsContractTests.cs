using Coaching.Domain.Entities;
using Curriculum.Domain;
using Shared.Curriculum.Testing;

namespace Coaching.Curriculum.IntegrationTests;

/// <summary>
/// ADR-003 B4 (08.12.2026): Koçluk enters and scores practice exams with its own section rules (<see cref="PracticeExamRules"/>,
/// fixed in code, no table), and the curriculum service publishes the same exam shapes as <c>exam-formats</c> (B2 moved them there
/// with the same codes). The two must not drift apart: a section added or recounted on one side would score a student's practice
/// exam against a shape the curriculum no longer has.
/// </summary>
public sealed class PracticeExamFormatsContractTests
{
    private static string Shape(string code, string name, int divisor, IEnumerable<(string Code, string Name, int Count)> sections) =>
        $"{code}|{name}|{divisor}|" + string.Join(";", sections.Select(x => $"{x.Code}:{x.Name}:{x.Count}"));

    private static string[] Koçluk() => PracticeExamRules.Profiles
        .Select(x => Shape(x.Code, x.Name, x.WrongAnswerDivisor, x.Sections.Select(s => (s.Code, s.Name, s.QuestionCount)))).ToArray();

    [Fact]
    public void Koçluk_practice_profiles_match_the_curriculum_exam_formats()
    {
        var curriculum = ExamFormats.All
            .Select(x => Shape(x.Code, x.Name, x.WrongAnswerDivisor, x.Sections.Select(s => (s.Code, s.Name, s.QuestionCount)))).ToArray();
        Assert.Equal(curriculum, Koçluk());
    }

    [Fact]
    public async Task What_the_curriculum_service_sends_as_exam_formats_matches_Koçluk_too()
    {
        var sent = await new InMemoryCurriculumClient().ListExamFormatsAsync(default);
        var wire = sent.Select(x => Shape(x.Code, x.Name, x.WrongAnswerDivisor, x.Sections.Select(s => (s.Code, s.Name, s.QuestionCount)))).ToArray();
        Assert.Equal(wire, Koçluk());
    }

    [Theory]
    [InlineData(40, 8, 4)]
    [InlineData(17, 5, 3)]
    [InlineData(60, 20, 0)]
    [InlineData(0, 3, 4)]
    public void Both_sides_compute_the_same_net(int correct, int wrong, int divisor) =>
        Assert.Equal(ExamFormats.Net(correct, wrong, divisor), PracticeExamRules.Net(correct, wrong, divisor));

    [Fact]
    public void Both_sides_agree_on_which_exams_are_language_exams()
    {
        foreach (var format in ExamFormats.All)
            Assert.Equal(ExamFormats.IsLanguageExam(format.Code), LanguageScoreRules.IsLanguageExam(format.Code));
    }
}
