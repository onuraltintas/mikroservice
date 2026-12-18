using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

public sealed class CourseAssignmentTests
{
    private static readonly Guid WorkspaceId = Guid.Parse("8ae5aaed-08f6-4d4a-a9a3-5cbeb6c9b125");
    private static readonly Guid CourseId = Guid.Parse("6daf47a6-78d8-40a2-bdb4-6de916478a8b");
    private static readonly Guid GroupId = Guid.Parse("0bdde331-54cc-450f-9ef7-ceb177102b62");
    private static readonly Guid TeacherId = Guid.Parse("f9dcfd6b-7932-47e8-9f51-7ca0738fa983");

    [Fact]
    public void Create_preserves_group_target_and_required_due_date()
    {
        var dueAt = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var assignment = CourseAssignment.Create(Guid.NewGuid(), WorkspaceId, CourseId, GroupId, null,
            TeacherId, "Kesirler", "Çözümleri gösterin", dueAt, dueAt.AddDays(-1));

        Assert.Equal(GroupId, assignment.GroupId);
        Assert.Null(assignment.StudentId);
        Assert.Equal(dueAt, assignment.DueAt);
    }

    [Fact]
    public void Create_requires_exactly_one_group_or_student_target()
    {
        var dueAt = DateTimeOffset.UtcNow.AddDays(1);

        Assert.Throws<ArgumentException>(() => CourseAssignment.Create(Guid.NewGuid(), WorkspaceId, CourseId,
            null, null, TeacherId, "Ödev", null, dueAt, DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => CourseAssignment.Create(Guid.NewGuid(), WorkspaceId, CourseId,
            GroupId, Guid.NewGuid(), TeacherId, "Ödev", null, dueAt, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_requires_a_due_date()
    {
        Assert.Throws<ArgumentException>(() => CourseAssignment.Create(Guid.NewGuid(), WorkspaceId, CourseId,
            GroupId, null, TeacherId, "Ödev", null, default, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Teacher_reviews_the_homework_record_without_a_submission()
    {
        var now = DateTimeOffset.UtcNow;
        var recipient = CourseAssignmentRecipient.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), Guid.NewGuid());

        Assert.True(recipient.Review(87.5m, "  Güzel çalışma.  ", TeacherId, now));

        Assert.Equal(87.5m, recipient.Score);
        Assert.Equal("Güzel çalışma.", recipient.Feedback);
        Assert.Equal(TeacherId, recipient.ReviewedByUserId);
        Assert.Equal(now, recipient.ReviewedAt);
        Assert.False(recipient.Review(87.5m, "Güzel çalışma.", TeacherId, now.AddMinutes(1)), "the same review changes nothing");
        Assert.True(recipient.Review(null, "Yalnızca not.", TeacherId, now.AddMinutes(2)));
        Assert.Null(recipient.Score);
    }

    [Fact]
    public void Revised_submission_clears_the_previous_review()
    {
        var recipient = CourseAssignmentRecipient.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), Guid.NewGuid());
        recipient.Review(95, "Doğru çözüm.", TeacherId, DateTimeOffset.UtcNow);

        recipient.ClearReview();

        Assert.Null(recipient.Score);
        Assert.Null(recipient.Feedback);
        Assert.Null(recipient.ReviewedByUserId);
        Assert.Null(recipient.ReviewedAt);
    }

    [Theory]
    [InlineData(101d, "Geri bildirim")]
    [InlineData(-1d, null)]
    [InlineData(80.555, null)]
    [InlineData(null, " ")]
    [InlineData(null, null)]
    public void Review_rejects_scores_outside_the_scale_and_empty_reviews(double? score, string? feedback)
    {
        var recipient = CourseAssignmentRecipient.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(), Guid.NewGuid());
        var value = score is null ? (decimal?)null : (decimal)score.Value;

        Assert.False(CourseAssignmentRecipient.IsValidReview(value, feedback));
        Assert.Throws<ArgumentException>(() => recipient.Review(value, feedback, TeacherId, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Review_accepts_two_decimals_and_long_feedback_up_to_the_limit()
    {
        Assert.True(CourseAssignmentRecipient.IsValidReview(99.99m, null));
        Assert.True(CourseAssignmentRecipient.IsValidReview(0, null));
        Assert.True(CourseAssignmentRecipient.IsValidReview(null, new string('a', CourseAssignmentRecipient.MaxFeedbackLength)));
        Assert.False(CourseAssignmentRecipient.IsValidReview(null, new string('a', CourseAssignmentRecipient.MaxFeedbackLength + 1)));
    }

    [Fact]
    public void Assignment_attachment_expires_180_days_after_the_assignment_due_date()
    {
        var dueAt = new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
        var attachment = CourseAssignmentAttachment.Create(Guid.NewGuid(), WorkspaceId, Guid.NewGuid(),
            null, null, CourseAssignmentAttachmentPurpose.TeacherMaterial, "worksheet.pdf", "application/pdf",
            128, new string('A', 64), "workspace/assignment/file.pdf", TeacherId, dueAt.AddDays(-1), dueAt);

        Assert.Equal("worksheet.pdf", attachment.FileName);
        Assert.Equal(dueAt.AddDays(180), attachment.ExpiresAt);
    }

    [Fact]
    public void Assignment_attachment_rejects_oversized_files_and_invalid_purpose_links()
    {
        var dueAt = DateTimeOffset.UtcNow.AddDays(1);

        Assert.Throws<ArgumentOutOfRangeException>(() => CourseAssignmentAttachment.Create(Guid.NewGuid(),
            WorkspaceId, Guid.NewGuid(), null, null, CourseAssignmentAttachmentPurpose.TeacherMaterial,
            "worksheet.pdf", "application/pdf", 10 * 1024 * 1024 + 1, new string('A', 64),
            "workspace/assignment/file.pdf", TeacherId, DateTimeOffset.UtcNow, dueAt));
        Assert.Throws<ArgumentException>(() => CourseAssignmentAttachment.Create(Guid.NewGuid(),
            WorkspaceId, Guid.NewGuid(), null, null, CourseAssignmentAttachmentPurpose.StudentSubmission,
            "answer.pdf", "application/pdf", 128, new string('A', 64), "workspace/assignment/file.pdf",
            TeacherId, DateTimeOffset.UtcNow, dueAt));
    }
}
