using System.Diagnostics;
using Content.API.Media;
using Microsoft.Extensions.Logging.Abstractions;

namespace Content.IntegrationTests;

/// <summary>
/// ADR-002 F3: the real ffmpeg and ffprobe run on generated files (09.12.2026). CI installs ffmpeg for this job; on a machine
/// without it the tests return early unless CI is set, so a missing tool in CI is a failure, not a silent pass.
/// </summary>
public sealed class FfmpegTranscoderTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("content-ffmpeg-").FullName;
    private readonly FfmpegTranscoder transcoder = new(NullLogger<FfmpegTranscoder>.Instance);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static bool Available()
    {
        try
        {
            using var probe = Process.Start(new ProcessStartInfo("ffmpeg", "-version") { RedirectStandardOutput = true, UseShellExecute = false });
            probe!.WaitForExit();
            return probe.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Null(Environment.GetEnvironmentVariable("CI"));
            return false;
        }
    }

    private string Make(string name, params string[] args)
    {
        var path = Path.Combine(folder, name);
        var start = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-y" }.Concat(args).Append(path)) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error);
        return path;
    }

    private static string Probe(string file, string entries)
    {
        var start = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var arg in new[] { "-v", "error", "-show_entries", entries, "-of", "default=noprint_wrappers=1", file }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private string Output(string name) => Directory.CreateDirectory(Path.Combine(folder, name)).FullName;

    [Fact]
    public async Task A_720p_video_with_4_4_4_colour_and_sound_gives_360p_and_720p_hls()
    {
        if (!Available()) return;
        // libx264 keeps testsrc's 4:4:4 colour: the main profile refuses it unless the output is converted to 4:2:0.
        var input = Make("in.mp4", "-f", "lavfi", "-i", "testsrc=size=1280x720:rate=24:duration=8", "-f", "lavfi", "-i", "sine=frequency=440:duration=8",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv444p", "-c:a", "aac", "-shortest");
        var output = Output("hls");

        var result = await transcoder.TranscodeAsync(input, output, CancellationToken.None);

        Assert.Equal(new[] { "360p", "720p" }, result.Renditions);
        Assert.InRange(result.DurationSeconds!.Value, 7.5, 8.5);
        var master = await File.ReadAllTextAsync(Path.Combine(output, "master.m3u8"));
        Assert.StartsWith("#EXTM3U", master);
        Assert.Contains("RESOLUTION=640x360\n360p/index.m3u8", master);
        Assert.Contains("RESOLUTION=1280x720\n720p/index.m3u8", master);
        Assert.Contains("BANDWIDTH=928000", master);
        Assert.DoesNotContain("1080p", master);
        foreach (var (name, height) in new[] { ("360p", 360), ("720p", 720) })
        {
            var playlist = await File.ReadAllTextAsync(Path.Combine(output, name, "index.m3u8"));
            Assert.Contains("#EXT-X-PLAYLIST-TYPE:VOD", playlist);
            Assert.EndsWith("#EXT-X-ENDLIST\n", playlist);
            var segments = playlist.Split('\n').Where(line => line.StartsWith("seg_", StringComparison.Ordinal)).ToArray();
            Assert.Equal(2, segments.Length);
            Assert.All(segments, segment => Assert.True(File.Exists(Path.Combine(output, name, segment)), segment));
            var stream = Probe(Path.Combine(output, name, segments[0]), "stream=codec_name,height,pix_fmt");
            Assert.Contains($"height={height}", stream);
            Assert.Contains("codec_name=h264", stream);
            Assert.Contains("pix_fmt=yuv420p", stream);
            Assert.Contains("codec_name=aac", stream);
        }
    }

    [Fact]
    public async Task A_small_silent_video_keeps_its_own_height_and_is_never_upscaled()
    {
        if (!Available()) return;
        var input = Make("small.mp4", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=24:duration=3", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p");
        var output = Output("small");

        var result = await transcoder.TranscodeAsync(input, output, CancellationToken.None);

        Assert.Equal(new[] { "240p" }, result.Renditions);
        var master = await File.ReadAllTextAsync(Path.Combine(output, "master.m3u8"));
        Assert.Contains("BANDWIDTH=800000,RESOLUTION=426x240\n240p/index.m3u8", master);
        var segment = Path.Combine(output, "240p", "seg_0000.ts");
        Assert.Contains("height=240", Probe(segment, "stream=height"));
        Assert.DoesNotContain("codec_type=audio", Probe(segment, "stream=codec_type"));
    }

    [Fact]
    public async Task A_file_without_video_is_refused_with_a_message()
    {
        if (!Available()) return;
        var input = Make("sound.m4a", "-f", "lavfi", "-i", "sine=frequency=440:duration=2", "-c:a", "aac");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => transcoder.TranscodeAsync(input, Output("sound"), CancellationToken.None));

        Assert.Equal("Dosyada video akışı bulunamadı.", error.Message);
    }

    [Fact]
    public async Task A_broken_file_fails_with_the_tool_error()
    {
        if (!Available()) return;
        var input = Path.Combine(folder, "broken.mp4");
        await File.WriteAllBytesAsync(input, new byte[] { 0, 0, 0, 24, 102, 116, 121, 112, 1, 2, 3 });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => transcoder.TranscodeAsync(input, Output("broken"), CancellationToken.None));

        Assert.StartsWith("ffprobe hata verdi", error.Message);
    }
}
