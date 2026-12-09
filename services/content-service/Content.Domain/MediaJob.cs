namespace Content.Domain;

public enum MediaJobStatus
{
    Queued,
    Running,
    Done,
    Failed
}

/// <summary>
/// ADR-002 F3 (09.12.2026): the content worker's work on an uploaded video: HLS renditions (360p, 720p, 1080p as the source
/// allows) and a master playlist under <c>hls/{assetId}/</c> in object storage. A job is claimed with a lease; a worker that
/// dies leaves the lease to run out and another takes the job again. Three failed attempts stop it.
/// </summary>
public sealed class MediaJob
{
    public const int MaxAttempts = 3;
    public const int MaxErrorLength = 2000;

    private MediaJob() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid AssetId { get; private set; }
    public MediaJobStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public string? Error { get; private set; }
    public double? DurationSeconds { get; private set; }
    /// <summary>The renditions made, e.g. "360p,720p".</summary>
    public string? Renditions { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public DateTime? FinishedAt { get; private set; }
    public DateTime? LeaseUntil { get; private set; }

    /// <summary>Where the master playlist of an asset lives.</summary>
    public static string MasterKey(Guid assetId) => $"hls/{assetId:N}/master.m3u8";
    public static string Folder(Guid assetId) => $"hls/{assetId:N}/";

    public static MediaJob ForVideo(Guid assetId, DateTime now) => new() { AssetId = assetId, Status = MediaJobStatus.Queued, CreatedAt = now };

    public void Start(DateTime now, TimeSpan lease)
    {
        Status = MediaJobStatus.Running;
        Attempts++;
        StartedAt = now;
        LeaseUntil = now + lease;
        Error = null;
    }

    public void Finish(double? durationSeconds, IEnumerable<string> renditions, DateTime now)
    {
        Status = MediaJobStatus.Done;
        DurationSeconds = durationSeconds;
        Renditions = string.Join(',', renditions);
        FinishedAt = now;
        LeaseUntil = null;
    }

    public void Fail(string error, DateTime now)
    {
        Error = error.Length > MaxErrorLength ? error[..MaxErrorLength] : error;
        Status = Attempts >= MaxAttempts ? MediaJobStatus.Failed : MediaJobStatus.Queued;
        FinishedAt = Status == MediaJobStatus.Failed ? now : null;
        LeaseUntil = null;
    }

    /// <summary>An author asks again after a failure: three new attempts.</summary>
    public void Retry()
    {
        if (Status != MediaJobStatus.Failed) return;
        Status = MediaJobStatus.Queued;
        Attempts = 0;
        Error = null;
        FinishedAt = null;
    }
}
