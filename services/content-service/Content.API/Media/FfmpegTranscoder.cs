using System.Diagnostics;
using System.Globalization;
using System.Text;
using Content.Application;

namespace Content.API.Media;

/// <summary>
/// ADR-002 F3: HLS with ffmpeg. Renditions 360p, 720p and 1080p as far as the source's height goes (never upscaled; a source
/// under 360p keeps its own height), H.264 + AAC, 6-second segments, one master playlist. The content worker image carries
/// ffmpeg and ffprobe. Output is always 4:2:0: the main profile refuses 4:4:4 and 4:2:2 sources (screen recordings, some
/// cameras), and browsers play only 4:2:0 (found by the real ffmpeg test, 09.12.2026).
/// </summary>
public sealed class FfmpegTranscoder(ILogger<FfmpegTranscoder> logger) : IMediaTranscoder
{
    public static readonly (int Height, int VideoKbps)[] Ladder = [(360, 800), (720, 2800), (1080, 5000)];

    public async Task<TranscodeResult> TranscodeAsync(string inputPath, string outputFolder, CancellationToken cancellationToken)
    {
        var (height, duration, hasAudio) = await ProbeAsync(inputPath, cancellationToken);
        var renditions = Plan(height);
        var master = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:3\n");
        foreach (var (h, kbps) in renditions)
        {
            var name = $"{h}p";
            Directory.CreateDirectory(Path.Combine(outputFolder, name));
            var args = new List<string> { "-hide_banner", "-y", "-i", inputPath, "-map", "0:v:0" };
            if (hasAudio) args.AddRange(["-map", "0:a:0", "-c:a", "aac", "-b:a", "128k", "-ac", "2"]);
            args.AddRange([
                "-c:v", "libx264", "-preset", "veryfast", "-profile:v", "main", "-pix_fmt", "yuv420p", "-vf", $"scale=-2:{h}",
                "-b:v", $"{kbps}k", "-maxrate", $"{kbps * 107 / 100}k", "-bufsize", $"{kbps * 3 / 2}k",
                "-g", "48", "-keyint_min", "48", "-sc_threshold", "0",
                "-hls_time", "6", "-hls_playlist_type", "vod", "-hls_segment_filename", Path.Combine(outputFolder, name, "seg_%04d.ts"),
                Path.Combine(outputFolder, name, "index.m3u8")]);
            await RunAsync("ffmpeg", args, cancellationToken);
            var width = (int)Math.Round(h * 16 / 9.0 / 2) * 2;
            master.Append(CultureInfo.InvariantCulture, $"#EXT-X-STREAM-INF:BANDWIDTH={(kbps + (hasAudio ? 128 : 0)) * 1000},RESOLUTION={width}x{h}\n{name}/index.m3u8\n");
        }
        await File.WriteAllTextAsync(Path.Combine(outputFolder, "master.m3u8"), master.ToString(), cancellationToken);
        return new TranscodeResult(duration, renditions.Select(r => $"{r.Height}p").ToArray());
    }

    /// <summary>The renditions for a source of the given height.</summary>
    public static IReadOnlyList<(int Height, int VideoKbps)> Plan(int sourceHeight)
    {
        var fitting = Ladder.Where(r => r.Height <= sourceHeight).ToList();
        return fitting.Count > 0 ? fitting : [(Math.Max(144, sourceHeight / 2 * 2), Ladder[0].VideoKbps)];
    }

    private async Task<(int Height, double? Duration, bool HasAudio)> ProbeAsync(string input, CancellationToken ct)
    {
        var output = await RunAsync("ffprobe", ["-v", "error", "-show_entries", "stream=codec_type,height:format=duration", "-of", "default=noprint_wrappers=1", input], ct);
        int height = 0; double? duration = null; var audio = false;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("height=") && int.TryParse(line[7..], out var h) && h > height) height = h;
            else if (line.StartsWith("duration=") && double.TryParse(line[9..], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) duration = d;
            else if (line == "codec_type=audio") audio = true;
        }
        if (height == 0) throw new InvalidOperationException("Dosyada video akışı bulunamadı.");
        return (height, duration, audio);
    }

    private async Task<string> RunAsync(string tool, IEnumerable<string> args, CancellationToken ct)
    {
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{tool} başlatılamadı.");
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { process.Kill(entireProcessTree: true); } catch { /* already gone */ } throw; }
        if (process.ExitCode != 0)
        {
            var error = await stderr;
            logger.LogWarning("{Tool} failed with {Code}: {Error}", tool, process.ExitCode, error.Length > 2000 ? error[^2000..] : error);
            throw new InvalidOperationException($"{tool} hata verdi ({process.ExitCode}): {(error.Length > 500 ? error[^500..] : error)}");
        }
        return await stdout;
    }
}
