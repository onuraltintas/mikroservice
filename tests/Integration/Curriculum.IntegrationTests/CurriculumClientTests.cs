using System.Net;
using System.Text;
using EduPlatform.Shared.Curriculum;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Curriculum.IntegrationTests;

/// <summary>
/// The shared client every service reads the curriculum with: memory only, fresh answers forgotten when the curriculum
/// changes, the last known answer while curriculum-service is away, placement checks always asked (ADR-003, 07.12.2026).
/// </summary>
[Collection("CurriculumClient")] // the client's failure counter is process-wide
public sealed class CurriculumClientTests
{
    private static readonly Guid Lesson = Guid.Parse("20000000-0000-4000-8000-000000000001");

    private sealed class Server : HttpMessageHandler
    {
        public bool Down;
        public int Calls;
        public List<string> Keys = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Keys.Add(request.Headers.TryGetValues(CurriculumClient.ServiceKeyHeader, out var keys) ? keys.Single() : "");
            if (Down) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var path = request.RequestUri!.AbsolutePath;
            var body = path switch
            {
                "/internal/curriculum/v1/exams" => """[{"id":"20000000-0000-4000-8000-000000000009","code":"TYT","name":"TYT","displayOrder":1,"isActive":true}]""",
                "/internal/curriculum/v1/sequence" => """{"sequence":7}""",
                "/internal/curriculum/v1/resolve" => $$"""[{"id":"{{Lesson}}","kind":"lesson","code":null,"name":"TYT Matematik","isActive":true,"path":"TYT Matematik","lessonId":"{{Lesson}}","gradeNumber":null,"examCode":"TYT","parentOutcomeId":null}]""",
                "/internal/curriculum/v1/placements/check" => """{"valid":true,"issues":[],"nodes":[]}""",
                _ when path.EndsWith("/bundle") => null,
                _ => null
            };
            return Task.FromResult(body is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static (CurriculumClient Client, Server Server) Create(Action<CurriculumClientOptions>? tune = null)
    {
        var server = new Server();
        var options = new CurriculumClientOptions { BaseAddress = "http://curriculum.test/", FailuresBeforePause = 1000 };
        tune?.Invoke(options);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["INTERNAL_SERVICE_API_KEY"] = "client-tests-internal-service-key-0123456789"
        }).Build();
        var client = new CurriculumClient(new HttpClient(server), new MemoryCache(new MemoryCacheOptions()), configuration,
            Options.Create(options), TimeProvider.System, NullLogger<CurriculumClient>.Instance);
        return (client, server);
    }

    [Fact]
    public async Task Answers_are_kept_in_memory_and_forgotten_when_the_curriculum_changes()
    {
        var (client, server) = Create();

        Assert.Equal("TYT", Assert.Single(await client.ListExamsAsync(default)).Code);
        await client.ListExamsAsync(default);
        Assert.Equal(1, server.Calls);
        Assert.All(server.Keys, key => Assert.Equal("client-tests-internal-service-key-0123456789", key));

        client.Invalidate();
        await client.ListExamsAsync(default);
        Assert.Equal(2, server.Calls);
    }

    [Fact]
    public async Task While_curriculum_service_is_away_the_last_known_answer_is_used_and_nothing_known_is_an_error()
    {
        var (client, server) = Create();
        Assert.Equal("TYT Matematik", (await client.ResolveAsync([Lesson], default))[Lesson].Name);
        client.Invalidate();
        server.Down = true;

        Assert.Equal("TYT Matematik", (await client.ResolveAsync([Lesson], default))[Lesson].Name);
        await Assert.ThrowsAsync<CurriculumUnavailableException>(() => client.ResolveAsync([Guid.NewGuid()], default));
        await Assert.ThrowsAsync<CurriculumUnavailableException>(() =>
            client.CheckPlacementAsync(new CurriculumPlacement(Lesson, null, null, []), default));
    }

    [Fact]
    public async Task An_unknown_lesson_is_null_and_placement_checks_are_never_cached()
    {
        var (client, server) = Create();
        Assert.Null(await client.GetLessonBundleAsync(Guid.NewGuid(), default));

        var placement = new CurriculumPlacement(Lesson, null, null, []);
        Assert.True((await client.CheckPlacementAsync(placement, default)).Valid);
        var before = server.Calls;
        await client.CheckPlacementAsync(placement, default);
        Assert.Equal(before + 1, server.Calls);
        Assert.Equal(7, await client.CurrentSequenceAsync(default));
    }
}
