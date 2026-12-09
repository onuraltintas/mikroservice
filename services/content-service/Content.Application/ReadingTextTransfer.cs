namespace Content.Application;

/// <summary>A Hızlı Okuma text as speed-reading exports it (content-packs pool-texts, or the service's own export).</summary>
public sealed record ReadingTextIn(Guid Id, string Title, string Content, string? Category, int? DifficultyLevel, string? Language, string? Tags,
    int? WordCount, int? RecommendedMinLevel, int? RecommendedMaxLevel, Guid? TargetAgeGroupId);

public sealed record ReadingQuestionIn(Guid Id, Guid ReadingTextId, string QuestionText, string OptionA, string OptionB, string OptionC, string OptionD,
    string CorrectAnswer, string? Explanation, int? DifficultyLevel, int? BloomLevel, int? OrderIndex, int? Paragraph);

public sealed record ReadingTransferRequest(IReadOnlyList<ReadingTextIn> Texts, IReadOnlyList<ReadingQuestionIn>? Questions);

public sealed record ReadingTransferResult(Guid LibraryId, int TextsCreated, int QuestionsCreated, int AlreadyThere, IReadOnlyList<string> Problems);

/// <summary>
/// ADR-002 F5: Hızlı Okuma's reading texts and their comprehension questions move to the content service. Texts become
/// published shared texts (Stimulus) in the "hizli-okuma" library, questions published single-choice questions linked to
/// them. The speed-reading ids are kept as origin ids, so a second run adds only what is new. Product rules (age group,
/// level, word range, speed) stay in speed-reading; they are copied onto the text as data for its later reads.
/// </summary>
public interface IReadingTextTransfer
{
    Task<ReadingTransferResult> TransferAsync(ReadingTransferRequest request, Guid by, CancellationToken cancellationToken);
}
