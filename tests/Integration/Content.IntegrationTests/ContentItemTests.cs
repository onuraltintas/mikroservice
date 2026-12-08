using Content.Domain;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.IntegrationTests;

/// <summary>
/// A content item keeps its id for ever; each change is a numbered version. One version is open at a time, published
/// versions never change, and the body hash does not depend on key order (plan, "Domain modeli", "Sürüm politikası").
/// The lifecycle is the same for every type, so these tests use a document (no body rules); question rules are in
/// <see cref="QuestionItemTests"/>.
/// </summary>
public sealed class ContentItemTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Author = Guid.NewGuid();

    private static ContentItem NewQuestion(string body = """{"stem":"2+2=?","choices":["3","4"]}""") =>
        ContentItem.Create(Guid.NewGuid(), ContentType.Document, "Toplama", 1, body, Author, Now);

    private static ContentItem Published()
    {
        var item = NewQuestion();
        item.SubmitForReview(Now);
        item.Approve(Now);
        item.Publish(Author, Now);
        return item;
    }

    [Fact]
    public void A_new_item_starts_with_draft_version_one_and_the_eduivme_license()
    {
        var item = NewQuestion();

        var version = Assert.Single(item.Versions);
        Assert.Equal(1, version.VersionNo);
        Assert.Equal(ContentStatus.Draft, version.Status);
        Assert.Same(version, item.OpenVersion);
        Assert.Null(item.PublishedVersionNo);
        Assert.Equal(ContentSourceKind.Original, item.SourceKind);
        Assert.Equal(ContentItem.OriginalLicense, item.License);
    }

    [Fact]
    public void The_hash_is_the_same_whatever_the_key_order()
    {
        var a = NewQuestion("""{"stem":"x","choices":[{"id":"a","text":"1"}]}""");
        var b = NewQuestion("""{ "choices": [ { "text": "1", "id": "a" } ], "stem": "x" }""");

        Assert.Equal(a.Versions[0].Body, b.Versions[0].Body);
        Assert.Equal(a.Versions[0].ContentHash, b.Versions[0].ContentHash);
        Assert.Equal(64, a.Versions[0].ContentHash.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    public void The_body_must_be_a_json_object(string body)
    {
        var error = Assert.Throws<BusinessRuleException>(() => NewQuestion(body));
        Assert.Equal("Content.BodyInvalid", error.Code);
    }

    [Fact]
    public void Publishing_follows_review_and_freezes_the_version()
    {
        var item = NewQuestion();
        Assert.Throws<BusinessRuleException>(() => item.Publish(Author, Now));

        item.SubmitForReview(Now);
        Assert.Throws<BusinessRuleException>(() => item.EditDraft(1, """{"stem":"y"}""", Now));
        item.RequestChanges(Now);
        item.EditDraft(1, """{"stem":"y"}""", Now);
        item.SubmitForReview(Now);
        item.Approve(Now);
        var published = item.Publish(Author, Now);

        Assert.Equal(ContentStatus.Published, published.Status);
        Assert.Equal(1, item.PublishedVersionNo);
        Assert.Equal(Author, published.PublishedBy);
        Assert.Null(item.OpenVersion);
        Assert.Throws<BusinessRuleException>(() => item.EditDraft(1, """{"stem":"z"}""", Now));
    }

    [Fact]
    public void A_correction_is_a_new_draft_and_the_old_published_version_stays_as_it_was()
    {
        var item = Published();
        var first = item.Versions[0];

        var draft = item.StartNewDraft(Author, Now);
        Assert.Equal(2, draft.VersionNo);
        Assert.Equal(first.Body, draft.Body);
        Assert.Throws<BusinessRuleException>(() => item.StartNewDraft(Author, Now));

        item.EditDraft(1, """{"stem":"2+2=?","choices":["4","5"]}""", Now);
        Assert.Equal(1, item.PublishedVersionNo);
        item.SubmitForReview(Now);
        item.Approve(Now);
        item.Publish(Author, Now);

        Assert.Equal(2, item.PublishedVersionNo);
        Assert.Equal(ContentStatus.Published, first.Status);
        Assert.NotEqual(first.ContentHash, item.PublishedVersion!.ContentHash);
    }

    [Fact]
    public void External_content_needs_a_source_link_and_a_license()
    {
        var item = NewQuestion();

        Assert.Equal("Content.SourceUrlInvalid", Assert.Throws<BusinessRuleException>(() =>
            item.SetSource(ContentSourceKind.External, "ftp://x", "CC BY 4.0", Now)).Code);
        Assert.Equal("Content.LicenseRequired", Assert.Throws<BusinessRuleException>(() =>
            item.SetSource(ContentSourceKind.External, "https://ogmmateryal.eba.gov.tr/x", " ", Now)).Code);

        item.SetSource(ContentSourceKind.External, "https://ogmmateryal.eba.gov.tr/x", "CC BY 4.0", Now);
        Assert.Equal("CC BY 4.0", item.License);

        item.SetSource(ContentSourceKind.Original, "https://ignored", "ignored", Now);
        Assert.Null(item.SourceUrl);
        Assert.Equal(ContentItem.OriginalLicense, item.License);
    }

    [Fact]
    public void Retiring_needs_no_open_version_and_then_blocks_every_change()
    {
        var item = Published();
        item.StartNewDraft(Author, Now);
        Assert.Equal("Content.RetireWithOpenVersion",
            Assert.Throws<BusinessRuleException>(() => item.Retire(Now)).Code);

        var other = Published();
        other.Retire(Now);

        Assert.True(other.IsRetired);
        Assert.Null(other.PublishedVersionNo);
        Assert.Equal(ContentStatus.Retired, other.Versions[0].Status);
        Assert.Equal("Content.Retired", Assert.Throws<BusinessRuleException>(() => other.StartNewDraft(Author, Now)).Code);
    }

    [Fact]
    public void An_item_needs_a_library_and_a_title()
    {
        Assert.Throws<BusinessRuleException>(() =>
            ContentItem.Create(Guid.Empty, ContentType.Document, "x", 1, "{}", Author, Now));
        Assert.Throws<BusinessRuleException>(() =>
            ContentItem.Create(Guid.NewGuid(), ContentType.Document, "  ", 1, "{}", Author, Now));
        Assert.Throws<BusinessRuleException>(() =>
            ContentItem.Create(Guid.NewGuid(), ContentType.Document, "x", 0, "{}", Author, Now));
    }
}
