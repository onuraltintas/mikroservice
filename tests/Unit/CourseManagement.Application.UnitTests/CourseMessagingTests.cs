using CourseManagement.Domain;

namespace CourseManagement.Application.UnitTests;

// Veli planı Aşama 5 (18.12.2026): conversations between teachers or the institution and guardians.
public sealed class CourseMessagingTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    private static CourseConversation Teacher(Guid? teacher = null) => CourseConversation.Create(Guid.NewGuid(), Guid.NewGuid(),
        CourseConversationKind.TeacherGuardian, Guid.NewGuid(), Guid.NewGuid(), teacher ?? Guid.NewGuid(), Now);

    [Fact]
    public void A_teacher_conversation_needs_a_teacher_and_an_institution_conversation_none()
    {
        Assert.Throws<ArgumentException>(() => CourseConversation.Create(Guid.NewGuid(), Guid.NewGuid(), CourseConversationKind.TeacherGuardian,
            Guid.NewGuid(), Guid.NewGuid(), null, Now));
        Assert.Throws<ArgumentException>(() => CourseConversation.Create(Guid.NewGuid(), Guid.NewGuid(), CourseConversationKind.InstitutionGuardian,
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Now));
        Assert.Throws<ArgumentException>(() => CourseConversation.Create(Guid.NewGuid(), Guid.NewGuid(), (CourseConversationKind)9,
            Guid.NewGuid(), Guid.NewGuid(), null, Now));
        Assert.Null(CourseConversation.Create(Guid.NewGuid(), Guid.NewGuid(), CourseConversationKind.InstitutionGuardian,
            Guid.NewGuid(), Guid.NewGuid(), null, Now).TeacherUserId);
    }

    [Fact]
    public void A_message_is_read_by_its_writer_and_unread_for_the_other_side_until_opened()
    {
        var conversation = Teacher();
        Assert.True(conversation.IsReadBy(CourseMessageSide.Guardian));

        var message = CourseMessage.Create(Guid.NewGuid(), conversation, CourseMessageSide.Staff, Guid.NewGuid(), "Merhaba", Now.AddMinutes(1));
        conversation.Record(message);

        Assert.Equal(1, conversation.MessageCount);
        Assert.Equal(Now.AddMinutes(1), conversation.LastMessageAt);
        Assert.True(conversation.IsReadBy(CourseMessageSide.Staff));
        Assert.False(conversation.IsReadBy(CourseMessageSide.Guardian));
        conversation.MarkRead(CourseMessageSide.Guardian, Now.AddMinutes(2));
        Assert.True(conversation.IsReadBy(CourseMessageSide.Guardian));
        Assert.Equal(Now.AddMinutes(2), conversation.ReadAtOf(CourseMessageSide.Guardian));
    }

    [Fact]
    public void A_message_cannot_be_recorded_in_another_conversation()
    {
        var message = CourseMessage.Create(Guid.NewGuid(), Teacher(), CourseMessageSide.Guardian, Guid.NewGuid(), "Merhaba", Now);
        Assert.Throws<InvalidOperationException>(() => Teacher().Record(message));
    }

    [Theory]
    [InlineData("  Merhaba  ", "Merhaba")]
    [InlineData("Satır bir\r\nSatır iki", "Satır bir\nSatır iki")]
    [InlineData("Sekme\tolur", "Sekme\tolur")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("Zil\u0007", null)]
    public void Message_text_is_trimmed_and_checked(string? written, string? stored) =>
        Assert.Equal(stored, CourseMessage.CleanBody(written));

    [Fact]
    public void A_message_is_at_most_4000_characters()
    {
        Assert.NotNull(CourseMessage.CleanBody(new string('a', 4000)));
        Assert.Null(CourseMessage.CleanBody(new string('a', 4001)));
        Assert.Throws<ArgumentException>(() => CourseMessage.Create(Guid.NewGuid(), Teacher(), CourseMessageSide.Staff, Guid.NewGuid(),
            new string('a', 4001), Now));
    }

    [Theory]
    [InlineData("kısa", false)]
    [InlineData("Veli şikâyet etti, yazışmaya bakıyorum.", true)]
    [InlineData("Gerekçe\nsatır sonuyla yazılmış", false)]
    public void A_review_needs_a_reason_of_10_to_500_characters(string reason, bool accepted)
    {
        Assert.Equal(accepted, CourseConversationAccess.CleanReason(reason) is not null);
        if (accepted) Assert.Equal(reason, CourseConversationAccess.Create(Guid.NewGuid(), Teacher(), Guid.NewGuid(), reason, Now).Reason);
        else Assert.Throws<ArgumentException>(() => CourseConversationAccess.Create(Guid.NewGuid(), Teacher(), Guid.NewGuid(), reason, Now));
    }
}
