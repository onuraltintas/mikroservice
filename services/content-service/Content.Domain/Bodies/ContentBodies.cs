using System.Text.Json.Nodes;
using EduPlatform.Shared.Kernel.Exceptions;

namespace Content.Domain.Bodies;

/// <summary>The body rules of each content type and schema number. A type without rules yet takes any JSON object.</summary>
public static class ContentBodies
{
    public static BodyIssueList Check(ContentType type, int schemaVersion, string body)
    {
        var node = JsonNode.Parse(body);
        switch (type, schemaVersion)
        {
            case (ContentType.Question, QuestionBody.SchemaVersion):
                return QuestionBody.Check(node);
            case (ContentType.Question, _):
                return Unknown(type, schemaVersion);
            case (ContentType.Stimulus, 1):
                return StimulusBody(node);
            case (ContentType.Stimulus, _):
                return Unknown(type, schemaVersion);
            case (ContentType.AssessmentForm, AssessmentBody.SchemaVersion):
                return AssessmentBody.Check(node);
            case (ContentType.AssessmentForm, _):
                return Unknown(type, schemaVersion);
            case (ContentType.Video, 1): return MediaBodies.Video(node);
            case (ContentType.Audio, 1): return MediaBodies.Audio(node);
            case (ContentType.Document, 1): return MediaBodies.Document(node);
            case (ContentType.Lesson, 1): return MediaBodies.Lesson(node);
            case (ContentType.Html5Activity, 1): return ActivityBodies.Html5(node);
            case (ContentType.H5P, 1): return ActivityBodies.H5P(node);
            case (ContentType.Game, 1): return ActivityBodies.Game(node);
            case (ContentType.Video or ContentType.Audio or ContentType.Document or ContentType.Lesson
                or ContentType.Html5Activity or ContentType.H5P or ContentType.Game, _):
                return Unknown(type, schemaVersion);
            default:
                return new BodyIssueList();
        }
    }

    /// <summary>
    /// A stimulus (bağlam): shared text, table, graph or picture that several questions point at.
    /// <c>{ "content": doc, "lineNumbers": bool? }</c>
    /// </summary>
    private static BodyIssueList StimulusBody(JsonNode? node)
    {
        var issues = new BodyIssueList();
        if (node is not JsonObject root)
        {
            issues.Structure("$", "Stimulus.NotObject", "Bağlam gövdesi bir nesne olmalıdır.");
            return issues;
        }
        RichText.Check(root["content"], "$.content", issues);
        if (root["content"] is JsonObject && RichText.IsEmpty(root["content"])) issues.Incomplete("$.content", "Stimulus.Empty", "Bağlam metni boş.");
        if (root["lineNumbers"] is not null and not JsonValue)
            issues.Structure("$.lineNumbers", "Stimulus.LineNumbers", "Satır numarası açık ya da kapalı (true/false) olmalıdır.");
        return issues;
    }

    private static BodyIssueList Unknown(ContentType type, int schemaVersion)
    {
        var issues = new BodyIssueList();
        issues.Structure("$", "Content.SchemaUnknown", $"{ContentTypes.DisplayName(type)} için {schemaVersion} numaralı şema yok.");
        return issues;
    }
}

/// <summary>A body or classification the rules turned down; carries every issue so the editor can show them all.</summary>
public sealed class ContentBodyRejectedException(string code, string message, IReadOnlyList<BodyIssue> issues)
    : DomainException(code, message)
{
    public IReadOnlyList<BodyIssue> Issues { get; } = issues;
}
