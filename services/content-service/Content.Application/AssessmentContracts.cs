using System.Text.Json;
using Content.Domain;

namespace Content.Application;

public sealed record TemplateRequest(string Code, string Name, string? ExamCode, int? TimeLimitMinutes, double WrongPenalty,
    IReadOnlyList<TemplateSection> Sections, bool IsActive = true);

public sealed record TemplateResponse(Guid Id, string Code, string Name, string? ExamCode, int? TimeLimitMinutes, double WrongPenalty,
    IReadOnlyList<TemplateSection> Sections, int QuestionCount, bool IsActive, DateTime CreatedAt, DateTime? UpdatedAt)
{
    public static TemplateResponse From(AssessmentTemplate t) =>
        new(t.Id, t.Code, t.Name, t.ExamCode, t.TimeLimitMinutes, t.WrongPenalty, t.Sections, t.QuestionCount, t.IsActive, t.CreatedAt, t.UpdatedAt);
}

/// <summary>ADR-002 F2: test and mock-exam templates (deneme şablonları), kept by the content admin.</summary>
public interface IAssessmentTemplates
{
    Task<IReadOnlyList<TemplateResponse>> ListAsync(bool includeInactive, CancellationToken cancellationToken);
    Task<TemplateResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<TemplateResponse> CreateAsync(TemplateRequest request, CancellationToken cancellationToken);
    Task<TemplateResponse> UpdateAsync(Guid id, TemplateRequest request, CancellationToken cancellationToken);
}

/// <param name="Key">The caller's name for the section (its id in the form), echoed back.</param>
/// <param name="Difficulties">How many questions of each difficulty (index 0 = difficulty 1 … 4 = 5); the rest of the count is
/// filled with any difficulty. Null: any difficulty.</param>
public sealed record PickSection(string Key, Guid LessonId, int Count, IReadOnlyList<Guid>? TopicIds = null, IReadOnlyList<Guid>? OutcomeIds = null,
    IReadOnlyList<int>? Difficulties = null, int? Grade = null);

/// <param name="ExcludeIds">Questions not to pick again (already in the form, or used in an earlier test).</param>
/// <param name="Seed">The same seed with the same pool gives the same pick; null picks anew.</param>
public sealed record PickRequest(IReadOnlyList<PickSection> Sections, IReadOnlyList<Guid>? ExcludeIds = null, Guid? LibraryId = null, int? Seed = null);

public sealed record PickedItem(Guid ContentId, int VersionNo, string Title, int? Difficulty, Guid? TopicId, Guid? PrimaryOutcomeId, Guid? StimulusId);

/// <param name="Shortage">How many questions the pool could not give.</param>
public sealed record PickedSection(string Key, int Requested, IReadOnlyList<PickedItem> Items, int Shortage, IReadOnlyList<string> Notes);

public sealed record PickResult(int Seed, IReadOnlyList<PickedSection> Sections);

/// <summary>One question of a booklet: its published body (without answers unless the key was asked for).</summary>
public sealed record BookletItem(Guid ContentId, int VersionNo, string Title, JsonElement Body, Guid? StimulusId);

/// <param name="Stimuli">The shared texts the questions point at, by id, read once.</param>
/// <param name="Missing">Items the form points at that are not published question versions (the booklet leaves them out).</param>
public sealed record BookletResponse(Guid FormId, int FormVersionNo, string Title, JsonElement Form, bool WithAnswers,
    IReadOnlyList<BookletItem> Items, IReadOnlyDictionary<Guid, JsonElement> Stimuli, IReadOnlyList<string> Missing);

/// <summary>ADR-002 F2: building a test from the published pool, and a form with all its questions for printing.</summary>
public interface IAssessmentAssembly
{
    Task<PickResult> PickAsync(PickRequest request, CancellationToken cancellationToken);
    Task<BookletResponse?> BookletAsync(Guid formId, int? versionNo, bool withAnswers, CancellationToken cancellationToken);
}
