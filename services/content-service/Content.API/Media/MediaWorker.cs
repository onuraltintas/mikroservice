using Content.Application;

namespace Content.API.Media;

/// <summary>
/// ADR-002 F3: the content worker. Runs in the "content-worker" container (the content image started with --worker, with
/// ffmpeg): takes a queued video, reads it from object storage, makes HLS and writes it back under hls/{asset}/.
/// </summary>
public sealed class MediaWorker(IServiceScopeFactory scopes, IAssetStorage storage, IMediaTranscoder transcoder, ILogger<MediaWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Lease = TimeSpan.FromHours(3);
    public static readonly TimeSpan Idle = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            bool worked;
            try { worked = await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Media worker loop failed");
                worked = false;
            }
            if (!worked) await Task.Delay(Idle, stoppingToken);
        }
    }

    /// <summary>Does one job if there is one; true when it did.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetRequiredService<IMediaJobs>();
        if (await jobs.ClaimAsync(Lease, cancellationToken) is not { } job) return false;

        var work = Path.Combine(Path.GetTempPath(), "content-media-" + job.JobId.ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var input = Path.Combine(work, "source.mp4");
            await using (var source = await storage.OpenAsync(job.SourceKey, cancellationToken) ?? throw new InvalidOperationException("Kaynak video depoda yok."))
            await using (var file = File.Create(input))
                await source.CopyToAsync(file, cancellationToken);

            var output = Path.Combine(work, "hls");
            Directory.CreateDirectory(output);
            var result = await transcoder.TranscodeAsync(input, output, cancellationToken);
            foreach (var path in Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(output, path).Replace('\\', '/');
                await using var stream = File.OpenRead(path);
                await storage.PutAsync(job.OutputFolder + relative, stream, stream.Length, HlsMediaType(relative), cancellationToken);
            }
            await jobs.FinishAsync(job.JobId, result.DurationSeconds, result.Renditions, cancellationToken);
            logger.LogInformation("Video {Asset} ready: {Renditions}", job.AssetId, string.Join(',', result.Renditions));
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Video {Asset} failed", job.AssetId);
            await jobs.FailAsync(job.JobId, exception.Message, CancellationToken.None);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* temp */ }
        }
        return true;
    }

    public static string HlsMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".m3u8" => "application/vnd.apple.mpegurl",
        ".ts" => "video/mp2t",
        ".m4s" => "video/iso.segment",
        ".mp4" => "video/mp4",
        ".vtt" => "text/vtt",
        _ => "application/octet-stream"
    };
}
