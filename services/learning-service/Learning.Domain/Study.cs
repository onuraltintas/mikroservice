using EduPlatform.Shared.Kernel.Exceptions;

namespace Learning.Domain;

/// <summary>A student's time with one item of a topic package: opened, where the video stopped, finished.</summary>
public sealed class StudyRecord
{
    /// <summary>One progress report counts at most this long, so a tab left open does not pile up hours.</summary>
    public const int MaxSecondsPerReport = 300;

    private StudyRecord() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Guid PackageItemId { get; private set; }
    public Guid ContentId { get; private set; }
    public Guid TopicId { get; private set; }
    public DateTime FirstOpenedAt { get; private set; }
    public DateTime LastOpenedAt { get; private set; }
    /// <summary>Where a video or audio stopped, in seconds.</summary>
    public int? PositionSeconds { get; private set; }
    public int SecondsSpent { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public static StudyRecord Open(Guid studentId, Guid packageItemId, Guid contentId, Guid topicId, DateTime now) => new()
    {
        StudentId = studentId, PackageItemId = packageItemId, ContentId = contentId, TopicId = topicId, FirstOpenedAt = now, LastOpenedAt = now
    };

    public void Reopen(DateTime now) => LastOpenedAt = now;

    public void Report(int? positionSeconds, int secondsSpent, bool completed, DateTime now)
    {
        if (positionSeconds is < 0 or > 86_400 || secondsSpent < 0)
            throw new BusinessRuleException("Learning.StudyReport", "Çalışma bilgisi geçersiz.");
        if (positionSeconds is not null) PositionSeconds = positionSeconds;
        SecondsSpent += Math.Min(secondsSpent, MaxSecondsPerReport);
        LastOpenedAt = now;
        if (completed) CompletedAt ??= now;
    }
}

public enum TopicStatus
{
    NotStarted,
    InProgress,
    Completed
}

/// <summary>Where a student is with one topic (ADR-004 6).</summary>
public sealed class TopicProgress
{
    private TopicProgress() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Guid TopicId { get; private set; }
    public Guid LessonId { get; private set; }
    public TopicStatus Status { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime LastActivityAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    /// <summary>The best topic-test result, %0–100.</summary>
    public double? BestScorePercent { get; private set; }
    public double? LastScorePercent { get; private set; }

    public static TopicProgress Start(Guid studentId, Guid topicId, Guid lessonId, DateTime now) => new()
    {
        StudentId = studentId, TopicId = topicId, LessonId = lessonId, Status = TopicStatus.InProgress, StartedAt = now, LastActivityAt = now
    };

    public void Touch(DateTime now) => LastActivityAt = now;

    public void RecordTest(double percent, DateTime now)
    {
        LastScorePercent = percent;
        BestScorePercent = Math.Max(BestScorePercent ?? 0, percent);
        Complete(now);
    }

    public void Complete(DateTime now)
    {
        Status = TopicStatus.Completed;
        CompletedAt ??= now;
        LastActivityAt = now;
    }
}

public enum TestKind
{
    TopicTest,
    Practice,
    PastQuestions,
    /// <summary>ADR-004 L5.2: questions of the topic picked for the student's level (alt, orta, üst grup).</summary>
    Adaptive
}

public enum TestStatus
{
    InProgress,
    Submitted
}

/// <summary>A student solving the questions of one package item (a test form or a set of questions); scored on submit.</summary>
public sealed class TestSession
{
    public const int MaxQuestions = 150;
    private readonly List<TestAnswer> _answers = [];

    private TestSession() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Guid TopicId { get; private set; }
    public Guid LessonId { get; private set; }
    public Guid PackageItemId { get; private set; }
    /// <summary>ADR-004 L2.1: the assignment the test is solved for; null for the student's own study.</summary>
    public Guid? AssignmentId { get; private set; }
    public TestKind Kind { get; private set; }
    public TestStatus Status { get; private set; }
    public int? TimeLimitMinutes { get; private set; }
    /// <summary>How much of a point a wrong answer takes away (0: none; LGS 1/3, YKS 1/4).</summary>
    public double WrongPenalty { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime? SubmittedAt { get; private set; }
    public double Score { get; private set; }
    public double Max { get; private set; }
    public int CorrectCount { get; private set; }
    public int WrongCount { get; private set; }
    public int EmptyCount { get; private set; }
    public bool NeedsManual { get; private set; }
    public IReadOnlyList<TestAnswer> Answers => _answers;

    public double Percent => Max > 0 ? Math.Round(100 * Score / Max, 1) : 0;

    public double Net => CorrectCount - WrongCount * WrongPenalty;

    public static TestSession Start(Guid studentId, Guid topicId, Guid lessonId, Guid packageItemId, TestKind kind,
        IReadOnlyList<(Guid ContentId, int VersionNo, double? Points)> questions, int? timeLimitMinutes, double wrongPenalty, DateTime now,
        Guid? assignmentId = null)
    {
        if (questions.Count == 0) throw new BusinessRuleException("Learning.TestEmpty", "Bu testte soru yok.");
        if (questions.Count > MaxQuestions) throw new BusinessRuleException("Learning.TestTooLarge", $"Bir testte en çok {MaxQuestions} soru olabilir.");
        var session = new TestSession
        {
            StudentId = studentId, TopicId = topicId, LessonId = lessonId, PackageItemId = packageItemId, Kind = kind,
            Status = TestStatus.InProgress, TimeLimitMinutes = timeLimitMinutes is > 0 ? timeLimitMinutes : null,
            WrongPenalty = Math.Clamp(wrongPenalty, 0, 1), StartedAt = now, AssignmentId = assignmentId
        };
        for (var i = 0; i < questions.Count; i++)
            session._answers.Add(TestAnswer.Create(session.Id, i + 1, questions[i].ContentId, questions[i].VersionNo, questions[i].Points));
        return session;
    }

    /// <summary>The time is up a minute after the limit (network grace).</summary>
    public bool IsOverdue(DateTime now) => TimeLimitMinutes is { } minutes && now > StartedAt.AddMinutes(minutes + 1);

    public TestAnswer Answer(int index, string? responseJson, long? durationMs, DateTime now)
    {
        if (Status != TestStatus.InProgress) throw new BusinessRuleException("Learning.TestSubmitted", "Test teslim edildi; cevaplar değiştirilemez.");
        if (IsOverdue(now)) throw new BusinessRuleException("Learning.TestTimeUp", "Testin süresi doldu. Testi teslim edin.");
        var answer = _answers.FirstOrDefault(item => item.Index == index)
            ?? throw new BusinessRuleException("Learning.TestQuestion", "Soru bulunamadı.");
        answer.SetResponse(responseJson, durationMs, now);
        return answer;
    }

    /// <summary>Recounts the totals after a teacher graded open-ended answers.</summary>
    public void Recount()
    {
        Score = _answers.Sum(answer => answer.Score ?? 0);
        CorrectCount = _answers.Count(answer => answer.Outcome == AnswerOutcome.Correct);
        WrongCount = _answers.Count(answer => answer.Outcome == AnswerOutcome.Wrong);
        NeedsManual = _answers.Any(answer => answer.Outcome == AnswerOutcome.Manual);
    }

    public void Submit(DateTime now)
    {
        if (Status != TestStatus.InProgress) throw new BusinessRuleException("Learning.TestSubmitted", "Test zaten teslim edildi.");
        Status = TestStatus.Submitted;
        SubmittedAt = now;
        Score = _answers.Sum(answer => answer.Score ?? 0);
        Max = _answers.Sum(answer => answer.Max ?? answer.Points ?? 1);
        CorrectCount = _answers.Count(answer => answer.Outcome == AnswerOutcome.Correct);
        WrongCount = _answers.Count(answer => answer.Outcome == AnswerOutcome.Wrong);
        EmptyCount = _answers.Count(answer => answer.Outcome == AnswerOutcome.Empty);
        NeedsManual = _answers.Any(answer => answer.Outcome == AnswerOutcome.Manual);
    }
}

public enum AnswerOutcome
{
    Empty,
    Correct,
    Wrong,
    /// <summary>Partly right (more than one part, some right).</summary>
    Partial,
    /// <summary>Open-ended: a teacher scores it.</summary>
    Manual
}

public sealed class TestAnswer
{
    public const int MaxResponseLength = 20_000;

    private TestAnswer() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid SessionId { get; private set; }
    public int Index { get; private set; }
    public Guid ContentId { get; private set; }
    public int VersionNo { get; private set; }
    public double? Points { get; private set; }
    /// <summary>The student's answer as the content service scores it: {"parts": {…}}.</summary>
    public string? ResponseJson { get; private set; }
    public long? DurationMs { get; private set; }
    public DateTime? AnsweredAt { get; private set; }
    public double? Score { get; private set; }
    public double? Max { get; private set; }
    public AnswerOutcome Outcome { get; private set; }
    /// <summary>The student marked it to look at again ("gözden geçirilecek").</summary>
    public bool Flagged { get; private set; }

    internal static TestAnswer Create(Guid sessionId, int index, Guid contentId, int versionNo, double? points) => new()
    {
        SessionId = sessionId, Index = index, ContentId = contentId, VersionNo = versionNo, Points = points, Outcome = AnswerOutcome.Empty
    };

    internal void SetResponse(string? responseJson, long? durationMs, DateTime now)
    {
        if (responseJson is { Length: > MaxResponseLength })
            throw new BusinessRuleException("Learning.AnswerTooLong", "Cevap çok uzun.");
        ResponseJson = string.IsNullOrWhiteSpace(responseJson) ? null : responseJson;
        if (durationMs is >= 0) DurationMs = Math.Min(durationMs.Value, 3_600_000);
        AnsweredAt = ResponseJson is null ? null : now;
    }

    public void SetFlag(bool flagged) => Flagged = flagged;

    /// <summary>The content service's score, scaled to the form's points when the form gives them.</summary>
    public void Scored(double score, double max, bool needsManual, bool? allCorrect)
    {
        var scale = Points is { } points && max > 0 ? points / max : 1;
        Score = Math.Round(score * scale, 4);
        Max = Math.Round(max * scale, 4);
        Outcome = needsManual ? AnswerOutcome.Manual
            : allCorrect == true || score >= max && max > 0 ? AnswerOutcome.Correct
            : score > 0 ? AnswerOutcome.Partial
            : AnswerOutcome.Wrong;
    }

    /// <summary>A teacher's score for an open-ended answer (ADR-004 L2.1).</summary>
    public void GradeManually(double score)
    {
        if (Outcome != AnswerOutcome.Manual) throw new BusinessRuleException("Learning.AnswerNotManual", "Bu cevap otomatik puanlandı.");
        var max = Max ?? Points ?? 1;
        if (score < 0 || score > max) throw new BusinessRuleException("Learning.AnswerScore", $"Puan 0 ile {max} arasında olmalıdır.");
        Score = score;
        Outcome = score >= max ? AnswerOutcome.Correct : score > 0 ? AnswerOutcome.Partial : AnswerOutcome.Wrong;
    }

    public void LeftEmpty(double max)
    {
        Score = 0;
        Max = Points ?? max;
        Outcome = AnswerOutcome.Empty;
    }
}

public enum FavoriteKind
{
    Topic,
    Item
}

/// <summary>"Takibimdekiler": a topic or an item the student keeps at hand.</summary>
public sealed class Favorite
{
    private Favorite() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public FavoriteKind Kind { get; private set; }
    public Guid TargetId { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static Favorite Create(Guid studentId, FavoriteKind kind, Guid targetId, DateTime now) =>
        new() { StudentId = studentId, Kind = kind, TargetId = targetId, CreatedAt = now };
}

/// <summary>A student's note on an item; on a video or audio it may carry the second it is about.</summary>
public sealed class StudyNote
{
    public const int MaxLength = 2_000;

    private StudyNote() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Guid PackageItemId { get; private set; }
    public Guid TopicId { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public int? AtSeconds { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public static StudyNote Create(Guid studentId, Guid packageItemId, Guid topicId, string text, int? atSeconds, DateTime now)
    {
        var note = new StudyNote { StudentId = studentId, PackageItemId = packageItemId, TopicId = topicId, CreatedAt = now };
        note.Set(text, atSeconds);
        return note;
    }

    public void Edit(string text, int? atSeconds, DateTime now)
    {
        Set(text, atSeconds);
        UpdatedAt = now;
    }

    private void Set(string text, int? atSeconds)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length is 0 or > MaxLength)
            throw new BusinessRuleException("Learning.NoteText", $"Not 1 ile {MaxLength} karakter arasında olmalıdır.");
        if (atSeconds is < 0 or > 86_400) throw new BusinessRuleException("Learning.NoteTime", "Not zamanı geçersiz.");
        Text = value;
        AtSeconds = atSeconds;
    }
}

/// <summary>How a student liked an item, 1–5; one per student and content.</summary>
public sealed class ContentRating
{
    private ContentRating() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Guid ContentId { get; private set; }
    public int Stars { get; private set; }
    public DateTime RatedAt { get; private set; }

    public static ContentRating Create(Guid studentId, Guid contentId, int stars, DateTime now)
    {
        var rating = new ContentRating { StudentId = studentId, ContentId = contentId };
        rating.Set(stars, now);
        return rating;
    }

    public void Set(int stars, DateTime now)
    {
        if (stars is < 1 or > 5) throw new BusinessRuleException("Learning.Rating", "Puan 1 ile 5 arasında olmalıdır.");
        Stars = stars;
        RatedAt = now;
    }
}

public enum ContentReportStatus { Open, Closed }

/// <summary>
/// ADR-004 L4.3: "Bildir": a student points out a mistake or something unsuitable in an item. The editors' queue lists the
/// open reports; one open report per student and item.
/// </summary>
public sealed class ContentReport
{
    public const int MaxNoteLength = 1_000;
    public static readonly string[] Reasons = ["Hatalı bilgi", "Yanlış cevap anahtarı", "Uygunsuz içerik", "Açılmıyor", "Diğer"];

    private ContentReport() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid StudentId { get; private set; }
    public Guid ContentId { get; private set; }
    public int VersionNo { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string? Note { get; private set; }
    public ContentReportStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid? ClosedBy { get; private set; }
    public DateTime? ClosedAt { get; private set; }
    public string? Resolution { get; private set; }

    public static ContentReport Create(Guid studentId, Guid contentId, int versionNo, string? reason, string? note, DateTime now)
    {
        var why = (reason ?? "").Trim();
        if (!Reasons.Contains(why))
            throw new EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException("Learning.ReportReason", "Bildirmenin nedenini listeden seç.");
        var text = (note ?? "").Trim();
        if (text.Length > MaxNoteLength)
            throw new EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException("Learning.ReportNote", $"Açıklama en çok {MaxNoteLength} karakter olabilir.");
        return new ContentReport { StudentId = studentId, ContentId = contentId, VersionNo = versionNo, Reason = why,
            Note = text.Length == 0 ? null : text, Status = ContentReportStatus.Open, CreatedAt = now };
    }

    public void Close(Guid by, string? resolution, DateTime now)
    {
        Status = ContentReportStatus.Closed;
        ClosedBy = by;
        ClosedAt = now;
        var text = (resolution ?? "").Trim();
        Resolution = text.Length == 0 ? null : text.Length <= MaxNoteLength ? text : text[..MaxNoteLength];
    }
}
