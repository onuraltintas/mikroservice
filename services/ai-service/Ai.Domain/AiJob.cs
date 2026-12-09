namespace Ai.Domain;

public enum JobPriority
{
    /// <summary>A person is waiting (ADR-005 decision 7): ahead of every batch job.</summary>
    Live,
    /// <summary>Bulk content work: runs while our own server is not busy with live requests.</summary>
    Batch
}

public enum JobStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled
}

/// <summary>
/// ADR-005 (A2): work a service hands over and collects later. The request is kept as it came (variables, route, data
/// class); the answer is kept until the caller has read it. D0 and pseudonymous D1 only until A4, like every request.
/// </summary>
public sealed class AiJob
{
    public const int MaxIdempotencyKeyLength = 100;
    public const int MaxRequestLength = 400_000;

    private AiJob() { }

    public Guid Id { get; private set; }
    public string CallerService { get; private set; } = "";
    public string UseKey { get; private set; } = "";
    public JobPriority Priority { get; private set; }
    public JobStatus Status { get; private set; }
    public string RequestJson { get; private set; } = "";
    public string? ResultJson { get; private set; }
    public string? ErrorCode { get; private set; }
    public string? ErrorMessage { get; private set; }
    /// <summary>The caller's key for this piece of work: sending it again returns the same job.</summary>
    public string IdempotencyKey { get; private set; } = "";
    /// <summary>The caller's own reference (for example a content item id); comes back in the event.</summary>
    public string? CorrelationId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public DateTimeOffset? EventPublishedAt { get; private set; }

    public bool IsFinished => Status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled;

    public static AiJob Queue(string callerService, string useKey, JobPriority priority, string requestJson, string idempotencyKey, string? correlationId, DateTimeOffset now)
    {
        idempotencyKey = (idempotencyKey ?? "").Trim();
        if (idempotencyKey.Length is 0 or > MaxIdempotencyKeyLength)
            throw AiProblem.Invalid("Ai.JobKey", $"Idempotency-Key başlığı gerekli (en çok {MaxIdempotencyKeyLength} karakter).");
        if (requestJson.Length > MaxRequestLength) throw AiProblem.Invalid("Ai.JobTooLarge", "İş isteği çok büyük.");
        correlationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId.Trim();
        if (correlationId is { Length: > 100 }) throw AiProblem.Invalid("Ai.JobCorrelation", "İlişki kimliği en çok 100 karakter olabilir.");
        return new AiJob
        {
            Id = Guid.NewGuid(), CallerService = callerService, UseKey = (useKey ?? "").Trim().ToLowerInvariant(), Priority = priority, Status = JobStatus.Queued,
            RequestJson = requestJson, IdempotencyKey = idempotencyKey, CorrelationId = correlationId, CreatedAt = now
        };
    }

    public void Start(DateTimeOffset now)
    {
        if (Status != JobStatus.Queued) throw AiProblem.Conflict("Ai.JobState", "İş sırada değil.");
        Status = JobStatus.Running;
        StartedAt = now;
    }

    /// <summary>A job found running after a restart goes back to the queue; the model call is made again.</summary>
    public void Requeue()
    {
        if (Status != JobStatus.Running) return;
        Status = JobStatus.Queued;
        StartedAt = null;
    }

    public void Complete(string resultJson, DateTimeOffset now)
    {
        if (Status != JobStatus.Running) throw AiProblem.Conflict("Ai.JobState", "İş çalışmıyor.");
        Status = JobStatus.Completed;
        ResultJson = resultJson;
        FinishedAt = now;
    }

    public void Fail(string code, string message, DateTimeOffset now)
    {
        if (Status != JobStatus.Running) throw AiProblem.Conflict("Ai.JobState", "İş çalışmıyor.");
        Status = JobStatus.Failed;
        ErrorCode = code.Length > 80 ? code[..80] : code;
        ErrorMessage = message.Length > 500 ? message[..500] : message;
        FinishedAt = now;
    }

    /// <summary>Only a queued job can be cancelled: a call that has started is paid for.</summary>
    public void Cancel(DateTimeOffset now)
    {
        if (Status != JobStatus.Queued) throw AiProblem.Conflict("Ai.JobState", "Yalnız sıradaki iş iptal edilebilir.");
        Status = JobStatus.Cancelled;
        ErrorCode = "Ai.JobCancelled";
        ErrorMessage = "İş başlamadan iptal edildi.";
        FinishedAt = now;
    }

    public void EventPublished(DateTimeOffset now) => EventPublishedAt = now;
}

/// <summary>
/// ADR-005 decisions 7 and 12 (A2): what the system admin tunes in the panel. One row; when it is missing the
/// deployment's defaults apply.
/// </summary>
public sealed class AiSettings
{
    public static readonly Guid SingleId = Guid.Parse("a1000000-0000-4000-8000-000000000001");

    private AiSettings() { }

    public Guid Id { get; private set; }
    /// <summary>Turkish lira a month for cloud APIs; 0 switches the cloud off.</summary>
    public decimal MonthlyApiBudget { get; private set; }
    /// <summary>Calls our own server may have in flight before "Auto" requests turn to the cloud and batch jobs wait.</summary>
    public int LocalQueueLimit { get; private set; }
    /// <summary>Jobs the worker runs at the same time.</summary>
    public int JobConcurrency { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    // ----- A4: conversations -----

    /// <summary>Decision 6: the admin can switch the deletion of conversations off (with a reason). Account erasure ignores this.</summary>
    public bool RetentionEnabled { get; private set; } = true;
    /// <summary>
    /// Decision 3: students who are not in an institution. False keeps their own words on our own server. The
    /// deployment's switch (the legal package) must be on as well before anything goes to a cloud.
    /// </summary>
    public bool StudentTextToCloud { get; private set; }
    /// <summary>Who is e-mailed about moderation alerts and the weekly deletion summary: one address a line.</summary>
    public string AlertEmails { get; private set; } = "";
    /// <summary>What a student is told when moderation stops a message (self-harm, violence, abuse) instead of a model's answer.</summary>
    public string SafeReply { get; private set; } = DefaultSafeReply;
    public DateTimeOffset? LastDigestAt { get; private set; }

    /// <summary>A row saved before this setting existed has an empty text: the default applies.</summary>
    public string SafeReplyText => string.IsNullOrWhiteSpace(SafeReply) ? DefaultSafeReply : SafeReply;

    public const string DefaultSafeReply = "Yazdıkların beni düşündürdü ve senin için önemli olduğunu görüyorum. Bu konuda sana en iyi yardımı güvendiğin bir yetişkin verebilir: " +
        "ailenden biri, öğretmenin ya da okulundaki rehber öğretmen. Hemen biriyle konuşmak istersen ALO 183'ü (ücretsiz, günün her saati), acil bir durumda 112'yi arayabilirsin. " +
        "Ders çalışmaya döndüğünde buradayım.";

    public IReadOnlyList<string> AlertEmailList => AlertEmails.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public void ChangeConversations(bool studentTextToCloud, string? alertEmails, string? safeReply, Guid? by, DateTimeOffset now)
    {
        var emails = (alertEmails ?? "").Replace("\r", "").Replace(',', '\n').Replace(';', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
        if (emails.Count > 20 || emails.Any(email => email.Length > 160 || !email.Contains('@') || email.Contains(' ')))
            throw AiProblem.Invalid("Ai.SettingsEmails", "Uyarı alıcıları geçerli e-posta adresleri olmalı (en çok 20).");
        safeReply = (safeReply ?? "").Trim();
        if (safeReply.Length is 0 or > 1500) throw AiProblem.Invalid("Ai.SettingsSafeReply", "Güvenli yanıt metni 1–1500 karakter olmalı.");
        (StudentTextToCloud, AlertEmails, SafeReply, UpdatedBy, UpdatedAt) = (studentTextToCloud, string.Join("\n", emails), safeReply, by, now);
    }

    public void SwitchRetention(bool enabled, Guid? by, DateTimeOffset now) => (RetentionEnabled, UpdatedBy, UpdatedAt) = (enabled, by, now);

    public void DigestSent(DateTimeOffset now) => LastDigestAt = now;

    public static AiSettings Default(decimal monthlyApiBudget) =>
        new() { Id = SingleId, MonthlyApiBudget = monthlyApiBudget, LocalQueueLimit = 4, JobConcurrency = 2 };

    public void Change(decimal monthlyApiBudget, int localQueueLimit, int jobConcurrency, Guid? by, DateTimeOffset now)
    {
        if (monthlyApiBudget is < 0 or > 10_000_000m) throw AiProblem.Invalid("Ai.SettingsBudget", "Aylık API bütçesi 0 ile 10.000.000 TL arasında olmalı.");
        if (localQueueLimit is < 1 or > 200) throw AiProblem.Invalid("Ai.SettingsQueue", "Yerel sunucu sınırı 1 ile 200 arasında olmalı.");
        if (jobConcurrency is < 1 or > 32) throw AiProblem.Invalid("Ai.SettingsJobs", "Aynı anda çalışan iş sayısı 1 ile 32 arasında olmalı.");
        (MonthlyApiBudget, LocalQueueLimit, JobConcurrency, UpdatedBy, UpdatedAt) = (monthlyApiBudget, localQueueLimit, jobConcurrency, by, now);
    }
}
