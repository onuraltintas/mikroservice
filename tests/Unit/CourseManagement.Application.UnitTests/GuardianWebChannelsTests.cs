using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

// Veli planı Aşama 6 (18.12.2026): guardian notices, files in messages and the payer mark.
public sealed class GuardianWebChannelsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_guardian_notice_needs_its_details_and_is_handled_once()
    {
        Assert.Throws<ArgumentException>(() => CourseGuardianNotice.Create(Guid.Empty, CourseGuardianNoticeKind.Absence, Guid.NewGuid(),
            Guid.NewGuid(), "absence:a:b", Now));
        Assert.Throws<ArgumentException>(() => CourseGuardianNotice.Create(Guid.NewGuid(), (CourseGuardianNoticeKind)9, Guid.NewGuid(),
            Guid.NewGuid(), "x", Now));
        Assert.Throws<ArgumentException>(() => CourseGuardianNotice.Create(Guid.NewGuid(), CourseGuardianNoticeKind.Absence, Guid.NewGuid(),
            Guid.NewGuid(), new string('k', CourseGuardianNotice.MaxDedupKeyLength + 1), Now));

        var notice = CourseGuardianNotice.Create(Guid.NewGuid(), CourseGuardianNoticeKind.AssignmentNew, Guid.NewGuid(), Guid.NewGuid(),
            "assignment:a:b", Now);
        Assert.Equal(CourseGuardianNoticeStatus.Pending, notice.Status);

        notice.MarkSent(Now.AddMinutes(1));
        notice.Skip(Now.AddMinutes(2));
        Assert.Equal(CourseGuardianNoticeStatus.Sent, notice.Status);
        Assert.Equal(Now.AddMinutes(1), notice.HandledAt);
    }

    [Fact]
    public void A_message_may_carry_only_a_file_but_not_be_empty_without_one()
    {
        var conversation = CourseConversation.Create(Guid.NewGuid(), Guid.NewGuid(), CourseConversationKind.InstitutionGuardian,
            Guid.NewGuid(), Guid.NewGuid(), null, Now);
        Assert.Throws<ArgumentException>(() => CourseMessage.Create(Guid.NewGuid(), conversation, CourseMessageSide.Staff, Guid.NewGuid(), " ", Now));

        var message = CourseMessage.Create(Guid.NewGuid(), conversation, CourseMessageSide.Guardian, Guid.NewGuid(), null, Now, withAttachment: true);
        Assert.Equal(string.Empty, message.Body);

        var id = Guid.NewGuid();
        var key = CourseMessageAttachment.KeyFor(conversation.WorkspaceId, conversation.Id, id);
        var file = CourseMessageAttachment.Create(id, message, @"C:\belgeler\karne.pdf", "application/pdf", 1200, "abc", key, Now);
        Assert.Equal("karne.pdf", file.FileName);
        Assert.Equal(message.Id, file.MessageId);
        Assert.Equal(conversation.Id, file.ConversationId);
        Assert.StartsWith($"messages/{conversation.WorkspaceId:N}/", file.StorageKey);
        Assert.Throws<ArgumentException>(() => CourseMessageAttachment.Create(Guid.NewGuid(), message, "a.pdf", "application/pdf", 0, "abc", key, Now));
        Assert.Throws<ArgumentException>(() => CourseMessageAttachment.Create(Guid.NewGuid(), message, " ", "application/pdf", 10, "abc", key, Now));
    }

    [Fact]
    public void A_removed_guardian_is_no_longer_the_payer()
    {
        var link = StudentGuardianLink.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), GuardianRelationship.Mother, Now);
        Assert.False(link.IsPayer);
        link.SetPayer(true);
        Assert.True(link.IsPayer);
        link.Deactivate();
        Assert.False(link.IsPayer);
    }

    [Fact]
    public void Email_references_are_read_from_their_stored_form()
    {
        var id = Guid.NewGuid();
        Assert.Empty(CourseEmail.ParseReferences(null));
        Assert.Equal([id], CourseEmail.ParseReferences($"[\"{id}\"]"));
    }
}
