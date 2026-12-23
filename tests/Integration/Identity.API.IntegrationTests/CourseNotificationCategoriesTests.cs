using FluentAssertions;
using Notification.Application.Services;

namespace Identity.API.IntegrationTests;

// Veli planı Aşama 6 (18.12.2026): every maxkampüs notification type belongs to one category the user can choose.
public sealed class CourseNotificationCategoriesTests
{
    [Theory]
    [InlineData("CourseManagement.GuardianAbsence", "CourseAbsence")]
    [InlineData("CourseManagement.GuardianAssignmentNew", "CourseAssignmentNew")]
    [InlineData("CourseManagement.GuardianAssignmentReviewed", "CourseAssignmentReview")]
    [InlineData("CourseManagement.GuardianLessonChanged", "CourseLessons")]
    [InlineData("CourseManagement.GuardianAnnouncement", "CourseAnnouncements")]
    [InlineData("CourseManagement.MessageReceived", "CourseMessages")]
    public void Guardian_kinds_fall_in_their_category(string type, string category)
    {
        CourseNotificationCategories.ForType(type)!.Key.Should().Be(category);
        CourseNotificationCategories.ForKey(category)!.Audience.Should().Contain("Guardian");
    }

    [Fact]
    public void Missing_attendance_is_a_staff_choice()
    {
        var category = CourseNotificationCategories.ForType("CourseManagement.AttendanceReminder")!;
        category.Key.Should().Be("CourseAttendance");
        category.Audience.Should().Be("Staff");
    }

    [Fact]
    public void Categories_are_unique_course_keys_and_types_belong_to_one_category()
    {
        var all = CourseNotificationCategories.All;
        all.Select(item => item.Key).Should().OnlyHaveUniqueItems().And.OnlyContain(key => key.StartsWith("Course") && key.Length <= 40);
        all.SelectMany(item => item.Types).Should().OnlyHaveUniqueItems().And.OnlyContain(type => type.StartsWith("CourseManagement."));
        CourseNotificationCategories.ForType("Coaching.MessageReceived").Should().BeNull();
        CourseNotificationCategories.IsGuardianType("CourseManagement.GuardianAbsence").Should().BeTrue();
        CourseNotificationCategories.IsGuardianType("CourseManagement.MessageReceived").Should().BeFalse();
    }

    [Fact]
    public void Guardian_and_staff_kinds_have_a_phone_text()
    {
        foreach (var type in CourseNotificationCategories.All.SelectMany(item => item.Types)
            .Where(type => CourseNotificationCategories.IsGuardianType(type) || type is "CourseManagement.MessageReceived" or "CourseManagement.AssignmentSubmitted"
                or "CourseManagement.AttendanceReminder"))
            CoursePushTexts.ForType(type).Should().NotBeNullOrWhiteSpace(type);
        CoursePushTexts.App.Should().Be("maxkampus");
    }
}
