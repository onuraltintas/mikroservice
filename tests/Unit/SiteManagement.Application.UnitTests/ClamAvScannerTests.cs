using System.Net;
using System.Net.Sockets;
using System.Text;
using SiteManagement.Infrastructure;
using Xunit;

namespace SiteManagement.Application.UnitTests;

/// <summary>15.12.2026: uploads are scanned by the shared clamd; a scanner that cannot answer refuses the file.</summary>
public sealed class ClamAvScannerTests
{
    private static async Task<(bool Clean, string? Reason, byte[] Received)> ScanWithAsync(string reply, byte[] file)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new MemoryStream();
        var server = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var command = new byte[10];
            await stream.ReadExactlyAsync(command);
            Assert.Equal("zINSTREAM\0", Encoding.ASCII.GetString(command));
            var length = new byte[4];
            while (true)
            {
                await stream.ReadExactlyAsync(length);
                var size = (length[0] << 24) | (length[1] << 16) | (length[2] << 8) | length[3];
                if (size == 0) break;
                var chunk = new byte[size];
                await stream.ReadExactlyAsync(chunk);
                received.Write(chunk);
            }
            await stream.WriteAsync(Encoding.ASCII.GetBytes(reply + "\0"));
        });
        var (clean, reason) = await new ClamAvSiteAttachmentScanner("127.0.0.1", port, TimeSpan.FromSeconds(5)).ScanAsync(file, "dekont.jpg", default);
        await server;
        listener.Stop();
        return (clean, reason, received.ToArray());
    }

    [Fact]
    public async Task A_clean_file_is_streamed_in_chunks_and_passes()
    {
        var file = Enumerable.Range(0, 150_000).Select(i => (byte)i).ToArray();
        var (clean, reason, received) = await ScanWithAsync("stream: OK", file);
        Assert.True(clean);
        Assert.Null(reason);
        Assert.Equal(file, received);
    }

    [Fact]
    public async Task A_file_with_malware_is_refused()
    {
        var (clean, reason, _) = await ScanWithAsync("stream: Win.Test.EICAR_HDB-1 FOUND", [1, 2, 3]);
        Assert.False(clean);
        Assert.Contains("zararlı", reason);
    }

    [Fact]
    public async Task When_the_scanner_is_down_the_file_is_refused_not_stored()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var (clean, reason) = await new ClamAvSiteAttachmentScanner("127.0.0.1", port, TimeSpan.FromSeconds(2)).ScanAsync([1], "x.jpg", default);
        Assert.False(clean);
        Assert.Contains("taranamadı", reason);
    }
}
