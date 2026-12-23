using CourseManagement.API;
using Xunit;

namespace CourseManagement.IntegrationTests;

public sealed class LessonAttendancesRequestTests
{
    private static readonly Guid Student = Guid.NewGuid();

    [Fact]
    public void A_class_with_each_student_once_and_known_marks_is_valid() =>
        Assert.True(new UpdateLessonAttendancesRequest([new(Student, 1), new(Guid.NewGuid(), 4)]).IsValid());

    [Fact]
    public void Empty_repeated_or_unknown_marks_are_refused()
    {
        Assert.False(new UpdateLessonAttendancesRequest(null).IsValid());
        Assert.False(new UpdateLessonAttendancesRequest([]).IsValid());
        Assert.False(new UpdateLessonAttendancesRequest([null!]).IsValid());
        Assert.False(new UpdateLessonAttendancesRequest([new(Guid.Empty, 1)]).IsValid());
        Assert.False(new UpdateLessonAttendancesRequest([new(Student, 0)]).IsValid());
        Assert.False(new UpdateLessonAttendancesRequest([new(Student, 5)]).IsValid());
        Assert.False(new UpdateLessonAttendancesRequest([new(Student, 1), new(Student, 2)]).IsValid());
        Assert.False(new UpdateLessonAttendancesRequest(Enumerable.Range(0, 501).Select(_ => new LessonAttendanceItem(Guid.NewGuid(), 1)).ToArray()).IsValid());
    }
}
