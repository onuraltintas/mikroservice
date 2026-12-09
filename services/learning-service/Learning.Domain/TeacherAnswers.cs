using EduPlatform.Shared.Kernel.Exceptions;

namespace Learning.Domain;

/// <summary>
/// ADR-004 L4.3: a student's answer to a question their teacher wrote. One row per student and question: the latest answer,
/// how many times they tried and whether the first try was right. The teacher sees it and scores an open-ended answer by
/// hand. It never feeds outcome mastery (a teacher's questions are not reviewed by editors).
/// </summary>
public sealed class TeacherItemAnswer
{
    public const int MaxResponseLength = 60_000;
    public const int MaxNoteLength = 1_000;

    private TeacherItemAnswer() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Guid TeacherId { get; private set; }
    public Guid TopicId { get; private set; }
    public Guid ContentId { get; private set; }
    public int VersionNo { get; private set; }
    /// <summary>The question's title when it was answered, so the teacher's list needs no call to the content service.</summary>
    public string Title { get; private set; } = string.Empty;
    /// <summary>The answer as sent (<c>{"parts": {…}}</c>).</summary>
    public string Response { get; private set; } = "{}";
    public double Score { get; private set; }
    public double Max { get; private set; }
    /// <summary>An open-ended answer: the teacher reads and scores it.</summary>
    public bool NeedsManual { get; private set; }
    public bool FirstCorrect { get; private set; }
    public int Attempts { get; private set; }
    public DateTime AnsweredAt { get; private set; }
    public int? GradePercent { get; private set; }
    public string? GradeNote { get; private set; }
    public DateTime? GradedAt { get; private set; }

    public bool Correct => !NeedsManual && Max > 0 && Score >= Max;

    public static TeacherItemAnswer Start(Guid studentId, Guid teacherId, Guid topicId, Guid contentId) =>
        new() { StudentId = studentId, TeacherId = teacherId, TopicId = topicId, ContentId = contentId };

    /// <summary>Keeps the latest answer. An open-ended answer the teacher has scored is not changed any more.</summary>
    public void Answer(int versionNo, string title, string response, double score, double max, bool needsManual, DateTime now)
    {
        if (GradedAt is not null)
            throw new BusinessRuleException("Learning.AnswerGraded", "Öğretmenin bu cevabı değerlendirdi; artık değiştirilemez.");
        if (response.Length > MaxResponseLength)
            throw new BusinessRuleException("Learning.AnswerTooLong", "Cevabın çok uzun; kısaltıp yeniden gönder.");
        VersionNo = versionNo; Title = title.Length > 200 ? title[..200] : title; Response = response;
        Score = score; Max = max; NeedsManual = needsManual; AnsweredAt = now;
        Attempts++;
        if (Attempts == 1) FirstCorrect = Correct;
    }

    public void Grade(int percent, string? note, DateTime now)
    {
        if (!NeedsManual)
            throw new BusinessRuleException("Learning.AnswerAutoScored", "Bu soru kendiliğinden puanlanır; elle değerlendirilmez.");
        if (percent is < 0 or > 100)
            throw new BusinessRuleException("Learning.GradePercent", "Puan 0 ile 100 arasında olmalı.");
        var text = (note ?? "").Trim();
        if (text.Length > MaxNoteLength)
            throw new BusinessRuleException("Learning.GradeNote", $"Not en çok {MaxNoteLength} karakter olabilir.");
        GradePercent = percent; GradeNote = text.Length == 0 ? null : text; GradedAt = now;
    }
}
