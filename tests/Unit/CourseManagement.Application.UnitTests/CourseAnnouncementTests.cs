using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

/// <summary>Written announcements by e-mail (MaxKampüs veli planı, Aşama 1, 18.12.2026).</summary>
public sealed class CourseAnnouncementTests
{
    private static readonly Guid WorkspaceId = Guid.Parse("8ae5aaed-08f6-4d4a-a9a3-5cbeb6c9b125");
    private static readonly Guid OwnerId = Guid.Parse("f9dcfd6b-7932-47e8-9f51-7ca0738fa983");
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private static CourseAnnouncement Create(string? title = "Veli toplantısı", string? body = "Cuma 18:00'de.",
        CourseAnnouncementTarget target = CourseAnnouncementTarget.Workspace, Guid? targetId = null, int studentCount = 3) =>
        CourseAnnouncement.Create(Guid.NewGuid(), WorkspaceId, OwnerId, title, body, target, targetId, CourseEmailAudience.Guardians,
            studentCount, Now);

    [Fact]
    public void Title_and_text_are_trimmed_and_line_endings_unified()
    {
        var announcement = Create("  Veli toplantısı  ", "  İlk paragraf\r\nikinci satır.\r\n\r\n  İkinci paragraf.  ");

        Assert.Equal("Veli toplantısı", announcement.Title);
        Assert.Equal("İlk paragraf\nikinci satır.\n\n  İkinci paragraf.", announcement.Body);
        Assert.Equal(["İlk paragraf\nikinci satır.", "İkinci paragraf."], announcement.Paragraphs);
    }

    [Theory]
    [InlineData(null, "Metin")]
    [InlineData("   ", "Metin")]
    [InlineData("Başlık\niki satır", "Metin")]
    [InlineData("Başlık", null)]
    [InlineData("Başlık", "  ")]
    [InlineData("Başlık", "Gizli\u0007karakter")]
    public void Empty_or_unsafe_title_and_text_are_rejected(string? title, string? body)
    {
        Assert.Throws<ArgumentException>(() => Create(title, body));
    }

    [Fact]
    public void Title_and_text_have_length_limits()
    {
        Assert.NotNull(Create(new string('a', CourseAnnouncement.MaxTitleLength), new string('b', CourseAnnouncement.MaxBodyLength)));
        Assert.Throws<ArgumentException>(() => Create(new string('a', CourseAnnouncement.MaxTitleLength + 1)));
        Assert.Throws<ArgumentException>(() => Create(body: new string('b', CourseAnnouncement.MaxBodyLength + 1)));
    }

    [Fact]
    public void Only_a_course_group_or_student_target_names_its_record()
    {
        var groupId = Guid.NewGuid();

        Assert.Equal(groupId, Create(target: CourseAnnouncementTarget.Group, targetId: groupId).TargetId);
        Assert.Null(Create().TargetId);
        Assert.Throws<ArgumentException>(() => Create(targetId: groupId));
        Assert.Throws<ArgumentException>(() => Create(target: CourseAnnouncementTarget.Student));
        Assert.Throws<ArgumentException>(() => Create(target: CourseAnnouncementTarget.Course, targetId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => Create(target: (CourseAnnouncementTarget)9, targetId: groupId));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(studentCount: 0));
    }

    [Fact]
    public void Each_student_has_one_email_key_under_the_announcement()
    {
        var announcementId = Guid.NewGuid();
        var first = CourseAnnouncement.EmailKey(announcementId, Guid.NewGuid());
        var second = CourseAnnouncement.EmailKey(announcementId, Guid.NewGuid());

        Assert.NotEqual(first, second);
        Assert.StartsWith(CourseAnnouncement.KeyPrefix(announcementId), first);
        Assert.StartsWith(CourseAnnouncement.KeyPrefix(announcementId), second);
        Assert.True(first.Length <= 200);
        Assert.DoesNotContain(CourseAnnouncement.KeyPrefix(Guid.NewGuid()), first);
    }

    [Fact]
    public void An_announcement_is_not_a_setting_and_needs_only_the_consent_statement()
    {
        var settings = WorkspaceEmailSettings.CreateDefault(WorkspaceId, Now);

        Assert.DoesNotContain(CourseEmailKind.Announcement, WorkspaceEmailSettings.RuleKinds);
        Assert.DoesNotContain(settings.Rules, rule => rule.Kind == CourseEmailKind.Announcement);
        Assert.False(settings.IsEnabled(CourseEmailKind.Announcement));
        Assert.Throws<ArgumentException>(() => settings.Update(
            [new CourseEmailRule(CourseEmailKind.Announcement, true, CourseEmailAudience.Guardians, null)], 3, true, 3, 9, null, true, OwnerId, Now));

        settings.Update([], 3, true, 3, 9, null, true, OwnerId, Now);

        Assert.True(settings.IsEnabled(CourseEmailKind.Announcement));
        Assert.All(WorkspaceEmailSettings.RuleKinds, kind => Assert.False(settings.IsEnabled(kind)));
    }
}
