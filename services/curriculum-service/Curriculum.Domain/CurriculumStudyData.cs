using EduPlatform.Shared.Kernel.Exceptions;

namespace Curriculum.Domain;

// Study data that describes the curriculum and not a student (decision 07.12.2026): exam dates, how long outcomes take
// and how a topic shares an outcome's time. They came from Koçluk with the same ids; consumers read them, only this
// service edits them.

/// <summary>One sitting of an exam (e.g. LGS 2027) with its application window.</summary>
public sealed class CurriculumExamSession
{
    private CurriculumExamSession() { }
    public Guid Id { get; private set; }
    public Guid ExamId { get; private set; }
    public DateOnly Date { get; private set; }
    public string Label { get; private set; } = string.Empty;
    public DateOnly? ApplicationStart { get; private set; }
    public DateOnly? ApplicationEnd { get; private set; }

    public static CurriculumExamSession Create(Guid id, Guid examId, DateOnly date, string label, DateOnly? applicationStart, DateOnly? applicationEnd)
    {
        if (id == Guid.Empty || examId == Guid.Empty)
            throw Invalid("Sınav oturumunun kimliği ve sınavı olmalıdır.");
        if ((applicationStart is null) != (applicationEnd is null)
            || (applicationStart is { } start && applicationEnd is { } end && (start > end || end >= date)))
            throw Invalid("Başvuru başlangıcı ve bitişi birlikte girilmeli; bitiş sınav gününden önce olmalıdır.");
        var text = (label ?? string.Empty).Trim();
        if (text.Length is 0 or > 100) throw Invalid("Oturum adı 1–100 karakter olmalıdır.");
        return new CurriculumExamSession
        {
            Id = id, ExamId = examId, Date = date, Label = text, ApplicationStart = applicationStart, ApplicationEnd = applicationEnd
        };
    }

    /// <summary>Changes the sitting in place: students who chose it keep pointing at the same id.</summary>
    public void Update(DateOnly date, string label, DateOnly? applicationStart, DateOnly? applicationEnd)
    {
        var valid = Create(Id, ExamId, date, label, applicationStart, applicationEnd);
        Date = valid.Date; Label = valid.Label; ApplicationStart = valid.ApplicationStart; ApplicationEnd = valid.ApplicationEnd;
    }

    private static BusinessRuleException Invalid(string message) => new("Curriculum.ExamSessionInvalid", message);
}

/// <summary>A numbered estimate of the minutes an outcome takes: a draft from the official budget, or a reviewed study.</summary>
public sealed class OutcomeDurationEstimate
{
    public const string OfficialBudgetDraft = "OfficialBudgetDraft";
    public const string ReviewedStudy = "ReviewedStudy";

    private OutcomeDurationEstimate() { }
    public Guid Id { get; private set; }
    public Guid OutcomeId { get; private set; }
    public int Number { get; private set; }
    public int LearningMinutes { get; private set; }
    public int PracticeMinutes { get; private set; }
    public int CheckMinutes { get; private set; }
    public string Method { get; private set; } = OfficialBudgetDraft;
    public string Confidence { get; private set; } = "Low";
    public string Evidence { get; private set; } = string.Empty;
    public Guid? ReviewedBy { get; private set; }
    public DateTime? ReviewedAt { get; private set; }
    public bool IsPublished { get; private set; }

    public int TotalMinutes => LearningMinutes + PracticeMinutes + CheckMinutes;

    public static OutcomeDurationEstimate Create(Guid id, Guid outcomeId, int number, int learning, int practice, int check, string method,
        string confidence, string evidence, Guid? reviewedBy, DateTime? reviewedAt, bool isPublished)
    {
        if (id == Guid.Empty || outcomeId == Guid.Empty || number < 1)
            throw Invalid("Süre tahmininin kimliği, kazanımı ve numarası olmalıdır.");
        if (learning < 0 || practice < 0 || check < 0 || (long)learning + practice + check is < 1 or > CurriculumTopic.MaxTopicMinutes)
            throw Invalid($"Öğrenme, alıştırma ve kontrol dakikalarının toplamı 1–{CurriculumTopic.MaxTopicMinutes} olmalıdır.");
        if (method is not (OfficialBudgetDraft or ReviewedStudy) || confidence is not ("Low" or "Medium" or "High"))
            throw Invalid("Yöntem ya da güven düzeyi geçerli değil.");
        if (method == ReviewedStudy && (reviewedBy is null || reviewedAt is null))
            throw Invalid("İncelenmiş tahminde inceleyen ve tarih olmalıdır.");
        if (isPublished && method != ReviewedStudy)
            throw Invalid("Yalnız incelenmiş tahmin yayımlanabilir.");
        var text = (evidence ?? string.Empty).Trim();
        if (text.Length > 2000) throw Invalid("Kanıt en çok 2000 karakter olabilir.");
        return new OutcomeDurationEstimate
        {
            Id = id, OutcomeId = outcomeId, Number = number, LearningMinutes = learning, PracticeMinutes = practice, CheckMinutes = check,
            Method = method, Confidence = confidence, Evidence = text, ReviewedBy = reviewedBy, ReviewedAt = reviewedAt, IsPublished = isPublished
        };
    }

    /// <summary>ADR-003 A4a: publishes a reviewed estimate (the latest published one is what plans use).</summary>
    public void Publish()
    {
        if (Method != ReviewedStudy) throw Invalid("Yalnız incelenmiş tahmin yayımlanabilir.");
        IsPublished = true;
    }

    /// <summary>Takes the estimate out of use; plans that used it keep their minutes (estimates are never deleted).</summary>
    public void Withdraw() => IsPublished = false;

    private static BusinessRuleException Invalid(string message) => new("Curriculum.EstimateInvalid", message);
}

/// <summary>
/// ADR-003 A4a (from Koçluk's OutcomeScopeBudget): an estimate split over topics. The shares cover the approved topics of the
/// outcome exactly once and add up to each of the estimate's minutes; a new estimate without shares of its own takes the latest
/// published estimate's split, rescaled (<see cref="Rebase"/>).
/// </summary>
public static class OutcomeScopeBudget
{
    public static IReadOnlyList<TopicOutcomeShare> Rebase(OutcomeDurationEstimate estimate, IReadOnlyList<TopicOutcomeShare> previous)
    {
        if (previous.Count == 0 || estimate.TotalMinutes < previous.Count)
            throw new BusinessRuleException("Curriculum.ShareInvalid", "Her konu kapsamına en az bir dakika ayırın.");
        var ordered = previous.OrderBy(x => x.TopicId).ToArray();
        var learning = Split(estimate.LearningMinutes, ordered.Select(x => x.LearningMinutes).ToArray());
        var practice = Split(estimate.PracticeMinutes, ordered.Select(x => x.PracticeMinutes).ToArray());
        var check = Split(estimate.CheckMinutes, ordered.Select(x => x.CheckMinutes).ToArray());
        var components = new[] { learning, practice, check };
        for (var i = 0; i < ordered.Length; i++)
        {
            if (components.Sum(x => x[i]) != 0) continue;
            var donor = Enumerable.Range(0, ordered.Length).Where(j => components.Sum(x => x[j]) > 1)
                .OrderByDescending(j => components.Sum(x => x[j])).First();
            var component = components.OrderByDescending(x => x[donor]).First();
            component[donor]--; component[i]++;
        }
        return ordered.Select((x, i) => TopicOutcomeShare.Create(x.TopicId, estimate.OutcomeId, estimate.Id,
            learning[i], practice[i], check[i], x.ScopeDescription)).ToArray();
    }

    private static int[] Split(int total, int[] weights)
    {
        var sum = weights.Sum();
        if (sum == 0) { weights = weights.Select(_ => 1).ToArray(); sum = weights.Length; }
        var result = weights.Select(x => (int)((long)total * x / sum)).ToArray();
        var order = Enumerable.Range(0, weights.Length).OrderByDescending(i => (long)total * weights[i] % sum).ThenBy(i => i).ToArray();
        var remaining = total - result.Sum();
        for (var i = 0; i < remaining; i++) result[order[i]]++;
        return result;
    }

    public static void Validate(OutcomeDurationEstimate estimate, IReadOnlyList<TopicOutcomeShare> shares, IReadOnlyCollection<Guid> approvedTopics)
    {
        if (shares.Count == 0 || shares.Select(x => x.TopicId).Distinct().Count() != shares.Count
            || !shares.Select(x => x.TopicId).ToHashSet().SetEquals(approvedTopics)
            || shares.Any(x => x.EstimateId != estimate.Id || x.OutcomeId != estimate.OutcomeId)
            || shares.Sum(x => (long)x.LearningMinutes) != estimate.LearningMinutes
            || shares.Sum(x => (long)x.PracticeMinutes) != estimate.PracticeMinutes
            || shares.Sum(x => (long)x.CheckMinutes) != estimate.CheckMinutes)
            throw new BusinessRuleException("Curriculum.ShareInvalid",
                "Konu payları onaylı kapsamın tamamını ve kazanımın her süre bileşenini tam karşılamalıdır.");
    }
}

/// <summary>The part of an outcome's estimated minutes that falls on one linked topic.</summary>
public sealed class TopicOutcomeShare
{
    private TopicOutcomeShare() { }
    public Guid TopicId { get; private set; }
    public Guid OutcomeId { get; private set; }
    public Guid EstimateId { get; private set; }
    public int LearningMinutes { get; private set; }
    public int PracticeMinutes { get; private set; }
    public int CheckMinutes { get; private set; }
    public string ScopeDescription { get; private set; } = string.Empty;

    public int TotalMinutes => LearningMinutes + PracticeMinutes + CheckMinutes;

    public static TopicOutcomeShare Create(Guid topicId, Guid outcomeId, Guid estimateId, int learning, int practice, int check, string scopeDescription)
    {
        if (topicId == Guid.Empty || outcomeId == Guid.Empty || estimateId == Guid.Empty)
            throw Invalid("Pay bir konuya, kazanıma ve tahmine bağlı olmalıdır.");
        if (learning < 0 || practice < 0 || check < 0 || (long)learning + practice + check is < 1 or > CurriculumTopic.MaxTopicMinutes)
            throw Invalid($"Payın dakikalarının toplamı 1–{CurriculumTopic.MaxTopicMinutes} olmalıdır.");
        var text = (scopeDescription ?? string.Empty).Trim();
        if (text.Length > 2000) throw Invalid("Payın kapsam açıklaması en çok 2000 karakter olabilir.");
        return new TopicOutcomeShare
        {
            TopicId = topicId, OutcomeId = outcomeId, EstimateId = estimateId, LearningMinutes = learning, PracticeMinutes = practice,
            CheckMinutes = check, ScopeDescription = text
        };
    }

    private static BusinessRuleException Invalid(string message) => new("Curriculum.ShareInvalid", message);
}
