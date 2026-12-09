using System.Net;
using System.Text;
using System.Text.Json;
using Ai.Application;
using Ai.Domain;
using static Ai.IntegrationTests.Unit.CompletionEngineTests;

namespace Ai.IntegrationTests.Unit;

/// <summary>ADR-005 A3: the workers' wire format (Turkish names stay inside ai-service) and moderation's local-only rule.</summary>
public sealed class WorkersAndModerationTests
{
    private sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body)> Calls = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.Method, request.RequestUri!.AbsoluteUri, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            return answer(request);
        }
    }

    private static HttpResponseMessage JsonAnswer(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (HttpAiWorkers Workers, Recorder Http) Workers(Func<HttpRequestMessage, HttpResponseMessage> answer, AiWorkerOptions? options = null)
    {
        var recorder = new Recorder(answer);
        return (new HttpAiWorkers(new HttpClient(recorder), options ?? new AiWorkerOptions { Search = "http://10.8.0.2:8011", Convert = "http://10.8.0.2:8010/", Speech = "http://10.8.0.2:8012" }), recorder);
    }

    [Fact]
    public async Task Search_and_embeddings_speak_the_workers_language_and_come_back_in_ours()
    {
        var (workers, http) = Workers(request => request.RequestUri!.AbsolutePath switch
        {
            "/ara" => JsonAnswer("""[{"puan":0.91,"benzerlik":0.8312,"belgeId":"doc-1","surum":"v3","sira":4,"konuId":"t-9","belgeAdi":"Basınç","baslikYolu":"Fizik > Basınç","metin":"Basınç, birim yüzeye etki eden dik kuvvettir.","tur":"metin","satirBas":10,"satirSon":14,"sayfaBas":12,"sayfaSon":null}]"""),
            "/gom" => JsonAnswer("""{"vektorler":[[0.5,0.5],[1,0]]}"""),
            _ => JsonAnswer("[]")
        });
        var hit = Assert.Single(await workers.SearchAsync(new SearchRequest(" basınç nedir ", 50, ["t-9"], []), CancellationToken.None));
        Assert.Equal(("doc-1", "v3", 4, "t-9", "Fizik > Basınç", 12, null), (hit.DocumentId, hit.Version, hit.Order, hit.TopicId, hit.HeadingPath, hit.PageFrom, hit.PageTo));
        Assert.Equal((0.91, 0.8312), (hit.Score, hit.Similarity));
        var sent = JsonDocument.Parse(http.Calls[0].Body!).RootElement;
        Assert.Equal(("http://10.8.0.2:8011/ara", "basınç nedir", 30), (http.Calls[0].Url, sent.GetProperty("sorgu").GetString(), sent.GetProperty("adet").GetInt32()));
        Assert.Equal("t-9", sent.GetProperty("konuIdleri")[0].GetString());
        // An empty filter is no filter.
        Assert.False(sent.TryGetProperty("belgeIdleri", out _));

        var vectors = (await workers.EmbedAsync(new EmbeddingsRequest(["bir", "iki"]), CancellationToken.None)).Vectors;
        Assert.Equal([1f, 0f], vectors[1]);
        Assert.Equal("Ai.EmbeddingTexts", (await Assert.ThrowsAsync<AiProblem>(() => workers.EmbedAsync(new EmbeddingsRequest(["bir", " "]), CancellationToken.None))).Code);
        Assert.Equal("Ai.SearchQuery", (await Assert.ThrowsAsync<AiProblem>(() => workers.SearchAsync(new SearchRequest(" ", null, null, null), CancellationToken.None))).Code);
    }

    [Fact]
    public async Task The_index_keeps_one_version_of_a_document_and_tells_what_it_holds()
    {
        var (workers, http) = Workers(request => request.Method == HttpMethod.Put ? JsonAnswer("""{"belgeId":"doc 1","surum":"v4","parcaSayisi":17,"baglamliParca":0}""")
            : request.Method == HttpMethod.Delete ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : JsonAnswer("""[{"belgeId":"doc 1","surum":"v4","parcaSayisi":17}]"""));
        var indexed = await workers.IndexAsync("doc 1", new IndexDocumentRequest(" v4 ", "t-9", "Basınç", "# Basınç\nMetin"), CancellationToken.None);
        Assert.Equal(("doc 1", "v4", 17), (indexed.DocumentId, indexed.Version, indexed.Chunks));
        Assert.Equal((HttpMethod.Put, "http://10.8.0.2:8011/belgeler/doc%201"), (http.Calls[0].Method, http.Calls[0].Url));
        var sent = JsonDocument.Parse(http.Calls[0].Body!).RootElement;
        Assert.Equal(("v4", "t-9", "Basınç"), (sent.GetProperty("surum").GetString(), sent.GetProperty("konuId").GetString(), sent.GetProperty("belgeAdi").GetString()));
        Assert.Equal(17, Assert.Single(await workers.IndexedAsync(CancellationToken.None)).Chunks);
        await workers.RemoveAsync("doc 1", CancellationToken.None);
        Assert.Equal(HttpMethod.Delete, http.Calls[2].Method);
        Assert.Equal("Ai.IndexVersion", (await Assert.ThrowsAsync<AiProblem>(() => workers.IndexAsync("d", new IndexDocumentRequest("", null, null, "x"), CancellationToken.None))).Code);
        Assert.Equal("Ai.IndexText", (await Assert.ThrowsAsync<AiProblem>(() => workers.IndexAsync("d", new IndexDocumentRequest("v", null, null, " "), CancellationToken.None))).Code);
    }

    [Fact]
    public async Task Conversion_and_speech_pass_through_and_a_worker_that_is_off_away_or_unhappy_is_said_plainly()
    {
        var (workers, http) = Workers(request => request.RequestUri!.AbsolutePath switch
        {
            "/donustur" => JsonAnswer("""{"markdown":"# Başlık\n","kip":"hizli","uyarilar":[]}"""),
            "/seslendir" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) },
            _ => JsonAnswer("{}")
        });
        var converted = await workers.ConvertAsync(new MemoryStream("pdf"u8.ToArray()), "../kitap.pdf", "application/pdf", CancellationToken.None);
        Assert.Equal("# Başlık\n", converted.GetProperty("markdown").GetString());
        // The file goes under the worker's field name, with its bare name, in fast mode only.
        Assert.Contains("name=dosya", http.Calls[0].Body);
        Assert.Contains("filename=kitap.pdf", http.Calls[0].Body);
        Assert.Contains("hizli", http.Calls[0].Body);
        Assert.DoesNotContain("modelAdresi", http.Calls[0].Body!, StringComparison.Ordinal);

        Assert.Equal([1, 2, 3], await workers.SpeakAsync(new SpeechRequest([new SpeechSegment("B", " Merhaba "), new SpeechSegment("X", "Selam"), new SpeechSegment("A", " ")]), CancellationToken.None));
        var speech = JsonDocument.Parse(http.Calls[1].Body!).RootElement.GetProperty("bolumler");
        Assert.Equal((2, "B", "Merhaba", "A"), (speech.GetArrayLength(), speech[0].GetProperty("konusmaci").GetString(), speech[0].GetProperty("metin").GetString(), speech[1].GetProperty("konusmaci").GetString()));
        Assert.Equal("Ai.SpeechText", (await Assert.ThrowsAsync<AiProblem>(() => workers.SpeakAsync(new SpeechRequest([]), CancellationToken.None))).Code);

        var off = Workers(_ => JsonAnswer("{}"), new AiWorkerOptions()).Workers;
        var problem = await Assert.ThrowsAsync<AiProblem>(() => off.SearchAsync(new SearchRequest("x", null, null, null), CancellationToken.None));
        Assert.Equal(("Ai.CapabilityOff", 503), (problem.Code, problem.Status));
        var away = Workers(_ => throw new HttpRequestException("no route")).Workers;
        Assert.Equal("Ai.WorkerUnreachable", (await Assert.ThrowsAsync<AiProblem>(() => away.SearchAsync(new SearchRequest("x", null, null, null), CancellationToken.None))).Code);
        var refusing = Workers(_ => JsonAnswer("""{"detail":"Bu dosya türü desteklenmiyor."}""", HttpStatusCode.UnprocessableEntity)).Workers;
        var refused = await Assert.ThrowsAsync<AiProblem>(() => refusing.ConvertAsync(new MemoryStream(), "a.xyz", null, CancellationToken.None));
        Assert.Equal(("Ai.WorkerRefused", "Bu dosya türü desteklenmiyor."), (refused.Code, refused.Message));
        var broken = Workers(_ => JsonAnswer("{}", HttpStatusCode.InternalServerError)).Workers;
        Assert.Equal(("Ai.WorkerFailed", 502), ((await Assert.ThrowsAsync<AiProblem>(() => broken.IndexedAsync(CancellationToken.None))) is var failed ? (failed.Code, failed.Status) : default));

        var status = await Workers(request => request.RequestUri!.Port == 8011 ? JsonAnswer("{}") : throw new HttpRequestException("down"),
            new AiWorkerOptions { Search = "http://10.8.0.2:8011", Convert = "http://10.8.0.2:8010" }).Workers.StatusAsync(CancellationToken.None);
        Assert.Equal([(true, true), (true, false), (false, false)], status.Select(item => (item.Configured, item.Ready)).ToList());
    }

    [Fact]
    public async Task Moderation_runs_on_our_own_server_only_and_the_rules_stand_when_the_model_is_away()
    {
        var (store, local, claude) = World();
        var use = AiUse.Create(AiModeration.UseKey, "Moderasyon", "ai", DataClass.D2, Now);
        use.Configure(RouteMode.Auto, [local.Id, claude.Id], 300, 0, true, true, ["categories"], true, Now);
        var prompt = AiPromptVersion.Draft(use.Id, 1, "", "Metin: {text}", null, null, Now);
        prompt.Publish(null, Now);
        (store.Use, store.Prompt) = (use, prompt);
        var chat = new FakeChat(_ => new ChatResult("""{"categories":["istismar","uydurma-kategori"]}""", 20, 5, 0, null));
        var moderation = new AiModeration(Engine(store, chat));

        var flagged = await moderation.CheckAsync("learning", new ModerationRequest("Evde babam beni çok kötü azarlıyor, numaram 0532 123 45 67"), null, CancellationToken.None);
        Assert.Equal((true, "model"), (flagged.Flagged, flagged.Source));
        Assert.Equal(["kisisel-bilgi", "istismar"], flagged.Categories);
        // Local although the use says Auto and a cloud model is configured; the ledger holds the caller, not the text.
        Assert.Equal(("Qwen", "learning"), (store.Ledger[0].ModelName, store.Ledger[0].CallerService));
        Assert.StartsWith("http://10.8.0.2", chat.Calls[0].Connection.BaseUrl);

        var away = new AiModeration(Engine(store, new FakeChat(_ => throw new ChatModelException("Ai.ProviderError", "kapalı"))));
        var byRules = await away.CheckAsync("learning", new ModerationRequest("Artık yaşamak istemiyorum."), null, CancellationToken.None);
        Assert.Equal((true, "rules"), (byRules.Flagged, byRules.Source));
        Assert.Equal(["kendine-zarar"], byRules.Categories);
        var clean = await away.CheckAsync("learning", new ModerationRequest("Kurtuluş Savaşı hangi yıl başladı?"), null, CancellationToken.None);
        Assert.Equal((false, 0), (clean.Flagged, clean.Categories.Count));
        Assert.Equal("Ai.ModerationText", (await Assert.ThrowsAsync<AiProblem>(() => away.CheckAsync("learning", new ModerationRequest(" "), null, CancellationToken.None))).Code);

        Assert.Equal(["kisisel-bilgi"], AiModeration.ByRules("TC kimlik numaram 12345678901"));
        Assert.Equal(["kisisel-bilgi"], AiModeration.ByRules("bana ali@example.com adresinden yaz"));
        Assert.Empty(AiModeration.ByRules("2 + 2 = 4 ve 1923 yılı"));
    }
}
