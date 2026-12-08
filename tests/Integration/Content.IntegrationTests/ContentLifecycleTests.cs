using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.IntegrationTests;

/// <summary>
/// Draft → In review → Approved → Published → Retired. Changes requested send an item back to draft; a published
/// version never changes, so a correction is a new draft version (plan, "Yaşam döngüsü").
/// </summary>
public sealed class ContentLifecycleTests
{
    [Theory]
    [InlineData(ContentStatus.Draft, ContentStatus.InReview)]
    [InlineData(ContentStatus.InReview, ContentStatus.Draft)]
    [InlineData(ContentStatus.InReview, ContentStatus.Approved)]
    [InlineData(ContentStatus.Approved, ContentStatus.Published)]
    [InlineData(ContentStatus.Published, ContentStatus.Retired)]
    public void Allowed_moves(ContentStatus from, ContentStatus to)
    {
        Assert.True(ContentLifecycle.CanMove(from, to));
        Assert.Equal(to, ContentLifecycle.Move(from, to));
    }

    [Theory]
    [InlineData(ContentStatus.Draft, ContentStatus.Approved)]
    [InlineData(ContentStatus.Draft, ContentStatus.Published)]
    [InlineData(ContentStatus.InReview, ContentStatus.Published)]
    [InlineData(ContentStatus.Published, ContentStatus.Draft)]
    [InlineData(ContentStatus.Published, ContentStatus.InReview)]
    [InlineData(ContentStatus.Retired, ContentStatus.Published)]
    [InlineData(ContentStatus.Retired, ContentStatus.Draft)]
    [InlineData(ContentStatus.Draft, ContentStatus.Draft)]
    public void Other_moves_are_refused_with_a_code(ContentStatus from, ContentStatus to)
    {
        Assert.False(ContentLifecycle.CanMove(from, to));
        var error = Assert.Throws<BusinessRuleException>(() => ContentLifecycle.Move(from, to));
        Assert.Equal("Content.StatusMoveNotAllowed", error.Code);
    }

    [Fact]
    public void Only_a_published_version_is_frozen()
    {
        Assert.True(ContentLifecycle.IsFrozen(ContentStatus.Published));
        Assert.True(ContentLifecycle.IsFrozen(ContentStatus.Retired));
        Assert.False(ContentLifecycle.IsFrozen(ContentStatus.Draft));
        Assert.False(ContentLifecycle.IsFrozen(ContentStatus.InReview));
        Assert.False(ContentLifecycle.IsFrozen(ContentStatus.Approved));
    }

    [Fact]
    public void The_ten_content_types_of_the_plan_are_known_and_each_has_a_turkish_name()
    {
        Assert.Equal(10, Enum.GetValues<ContentType>().Length);
        foreach (var type in Enum.GetValues<ContentType>())
            Assert.False(string.IsNullOrWhiteSpace(ContentTypes.DisplayName(type)));
        Assert.Equal("Soru", ContentTypes.DisplayName(ContentType.Question));
        Assert.Equal("HTML5 etkinlik", ContentTypes.DisplayName(ContentType.Html5Activity));
    }
}
