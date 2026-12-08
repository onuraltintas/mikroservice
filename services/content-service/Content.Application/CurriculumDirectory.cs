using Content.Domain;

namespace Content.Application;

/// <summary>A curriculum node as curriculum-service gives it. The content service keeps only the id.</summary>
public sealed record CurriculumNode(Guid Id, string Kind, string? Code, string Name, bool IsActive, string Path, Guid? LessonId,
    int? GradeNumber, string? ExamCode, Guid? ParentOutcomeId);

/// <param name="Field">lesson, unit, topic or outcomes[i], as curriculum-service names it.</param>
/// <param name="Blocking">True when the place is wrong; false when it is right but no longer in use.</param>
public sealed record PlacementIssue(string Field, string Code, string Message, bool Blocking);

public sealed record PlacementCheck(bool Valid, IReadOnlyList<PlacementIssue> Issues, IReadOnlyList<CurriculumNode> Nodes);

/// <summary>
/// The curriculum, asked from its only owner, curriculum-service (ADR-003 amendment, 07.12.2026): the content service
/// stores ids and asks for names, paths and whether a place fits the tree. Answers may be cached for a few minutes.
/// </summary>
public interface ICurriculumDirectory
{
    Task<IReadOnlyDictionary<Guid, CurriculumNode>> ResolveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken);

    Task<PlacementCheck> CheckAsync(ContentClassification classification, CancellationToken cancellationToken);

    /// <summary>ADR-002 F1 studio: the exams, the lessons of an exam or grade, and one lesson's tree for the place picker.</summary>
    Task<IReadOnlyList<CurriculumExamOption>> ExamsAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CurriculumLessonOption>> LessonsAsync(string? examCode, int? grade, CancellationToken cancellationToken);
    Task<CurriculumLessonTree?> LessonTreeAsync(Guid lessonId, CancellationToken cancellationToken);

    /// <summary>ADR-002 F1: a lesson's outcomes by code (Excel import names outcomes by their code); empty when the lesson is unknown.</summary>
    Task<IReadOnlyDictionary<string, Guid>> OutcomeCodesAsync(Guid lessonId, CancellationToken cancellationToken);
}

/// <summary>curriculum-service could not be reached; the request that needed it can be retried later.</summary>
public sealed class CurriculumUnavailableException(Exception? inner = null)
    : Exception("Müfredat servisine şu an ulaşılamıyor. Soru metni kaydedilebilir; müfredattaki yer ve incelemeye gönderme biraz sonra yeniden denenmeli.", inner);

/// <summary>A classification with the names and paths curriculum-service gives for its ids, for the editor.</summary>
public sealed record ClassificationView(
    ContentClassification Classification,
    CurriculumNode? Lesson,
    CurriculumNode? Unit,
    CurriculumNode? Topic,
    IReadOnlyList<OutcomeView> Outcomes,
    bool CurriculumUnavailable)
{
    public static ClassificationView From(ContentClassification classification, IReadOnlyDictionary<Guid, CurriculumNode>? nodes)
    {
        CurriculumNode? Node(Guid? id) => id is { } key && nodes is not null ? nodes.GetValueOrDefault(key) : null;
        return new ClassificationView(classification, Node(classification.LessonId), Node(classification.UnitId), Node(classification.TopicId),
            classification.Outcomes.Select(outcome => new OutcomeView(outcome.NodeId, outcome.Role, Node(outcome.NodeId))).ToArray(),
            nodes is null);
    }
}

public sealed record OutcomeView(Guid Id, OutcomeRole Role, CurriculumNode? Node);

public sealed record CurriculumExamOption(string Code, string Name);

public sealed record CurriculumLessonOption(Guid Id, string Name, int? Grade, string? ExamCode);

/// <param name="Topics">Topics and sub-topics (ParentId), active ones only, in curriculum order.</param>
/// <param name="Outcomes">The lesson's outcomes with the topics they are linked to.</param>
public sealed record CurriculumLessonTree(CurriculumLessonOption Lesson, IReadOnlyList<CurriculumTreeUnit> Units, IReadOnlyList<CurriculumTreeTopic> Topics,
    IReadOnlyList<CurriculumTreeOutcome> Outcomes);

public sealed record CurriculumTreeUnit(Guid Id, string Name, int? Order);

public sealed record CurriculumTreeTopic(Guid Id, Guid UnitId, Guid? ParentId, string Name, int? Order);

public sealed record CurriculumTreeOutcome(Guid Id, string Code, string Name, Guid? ParentOutcomeId, IReadOnlyList<Guid> TopicIds);
