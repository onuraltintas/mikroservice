using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Curriculum.Domain;
using Curriculum.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;

namespace Curriculum.IntegrationTests;

/// <summary>
/// "Müfredat Yönetimi" in the curriculum service (ADR-003, step 4b): Koçluk's rules for the curriculum fields, every edit one
/// change set; nodes are deactivated, never deleted; a unit or topic moves in place or as a copy, as the admin chooses.
/// </summary>
public sealed class CurriculumManagementTests : IAsyncLifetime
{
    private const string Secret = "curriculum-tests-secret-0123456789-abcdefghijklmnopqrstuvwxyz";
    private const string Issuer = "eduplatform.identity";
    private const string Audience = "eduplatform.api";
    private const string ServiceKey = "curriculum-tests-internal-service-key-0123456789";
    private const string Root = "/api/curriculum/v1/management";
    private static readonly Guid Tyt = Guid.Parse("f0ca1000-0000-4000-8000-000000000002");
    private static readonly Guid Version = Guid.Parse("20000000-0000-4000-8000-000000000001");
    private static readonly Guid Lesson = Guid.Parse("20000000-0000-4000-8000-000000000002");
    private static readonly Guid Twin = Guid.Parse("20000000-0000-4000-8000-000000000003");
    private static readonly Guid Unit = Guid.Parse("20000000-0000-4000-8000-000000000004");
    private static readonly Guid Upper = Guid.Parse("20000000-0000-4000-8000-000000000005");
    private static readonly Guid Study = Guid.Parse("20000000-0000-4000-8000-000000000006");
    private static readonly Guid Other = Guid.Parse("20000000-0000-4000-8000-000000000007");
    private static readonly Guid Edition = Guid.Parse("20000000-0000-4000-8000-000000000008");
    private static readonly Guid OfficialTopicId = Guid.Parse("20000000-0000-4000-8000-000000000009");
    private static readonly Guid Outcome = Guid.Parse("20000000-0000-4000-8000-00000000000a");
    private static readonly Guid Admin = Guid.NewGuid();
    private readonly PostgresFixture _postgres = new();
    private WebApplicationFactory<Program> _factory = null!;

    private CurriculumDbContext Db() =>
        new(new DbContextOptionsBuilder<CurriculumDbContext>().UseCurriculumDatabase(_postgres.ConnectionString).Options);

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = Db())
        {
            await db.Database.MigrateAsync();
            db.Versions.Add(CurriculumVersion.Create(Version, "katalog-2026", "Onaylı katalog", "2026.1", 2026, 2027, "km", null, true));
            db.Lessons.Add(CurriculumLesson.Create(Lesson, "km", "tyt-mat", "Matematik", null, "TYT", Version, true));
            db.Lessons.Add(CurriculumLesson.Create(Twin, "km", "tyt-mat-2", "Matematik", null, "TYT", Version, true));
            db.Units.Add(CurriculumUnit.Create(Unit, "km", "u1", Lesson, "Sayılar", 1, true));
            db.Topics.Add(CurriculumTopic.Create(Upper, "km", "t1", Lesson, Unit, null, "Temel Kavramlar", 1, true));
            db.Topics.Add(CurriculumTopic.Create(Study, "km", "t1-1", Lesson, Unit, Upper, "Rakam ve Sayı", 1, true));
            db.Topics.Add(CurriculumTopic.Create(Other, "km", "t1-2", Lesson, Unit, Upper, "Basamak", 2, true));
            db.OfficialEditions.Add(OfficialEdition.Create(Edition, "YKS-2026-MAT", "TYT", null, "Matematik", 2026, 2027,
                "https://www.osym.gov.tr/yks", new string('a', 64), "https://www.osym.gov.tr/kapsam", null));
            db.OfficialTopics.Add(OfficialTopic.Create(OfficialTopicId, Edition, "MAT.1", "Sayılar", 3, null));
            db.Outcomes.Add(CurriculumOutcome.Create(Outcome, Edition, OfficialTopicId, null, "MAT.1.1", "Rakam ile sayıyı ayırt eder.", null, 3,
                OutcomeSourceKinds.Official, null, 1, false));
            await db.SaveChangesAsync();
            var link = TopicOutcome.Create(Study, Outcome, "KM eşleme");
            link.Approve(Guid.NewGuid(), DateTime.UtcNow);
            db.TopicOutcomes.Add(link);
            await db.SaveChangesAsync();
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("CURRICULUM_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", Secret);
            builder.UseSetting("JWT_ISSUER", Issuer);
            builder.UseSetting("JWT_AUDIENCE", Audience);
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", ServiceKey);
        });
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    private HttpClient Client(string role = "SystemAdmin")
    {
        var client = _factory.CreateClient();
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken(Issuer, Audience, [new Claim("sub", Admin.ToString()), new Claim(ClaimTypes.Role, role)],
            expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, Root + path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await Client().SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private async Task<JsonElement> Node(string kind, Guid id) => (await Send(HttpMethod.Get, $"/{kind}/{id}")).Body;

    private async Task<JsonElement> Payload(long sequence)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        using var feed = JsonDocument.Parse(await client.GetStringAsync($"/internal/curriculum/v1/change-sets?after={sequence - 1}&limit=1"));
        var set = Assert.Single(feed.RootElement.EnumerateArray());
        Assert.Equal(sequence, set.GetProperty("sequence").GetInt64());
        return JsonDocument.Parse(set.GetProperty("payload").GetString()!).RootElement.Clone();
    }

    private static IEnumerable<string> Ids(JsonElement payload, string section, string list) =>
        payload.GetProperty(section).TryGetProperty(list, out var rows) ? rows.EnumerateArray().Select(row => row.TryGetProperty("Id", out var id)
            ? id.GetString()! : $"{row.GetProperty("TopicId").GetString()}/{row.GetProperty("OutcomeId").GetString()}") : [];

    [Fact]
    public async Task Only_the_system_admin_manages_the_tree()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Client("Teacher").GetAsync($"{Root}/children?kind=exams")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().GetAsync($"{Root}/children?kind=exams")).StatusCode);
        var (status, page) = await Send(HttpMethod.Get, "/children?kind=exams&pageSize=10");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(5, page.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task An_edit_needs_the_fingerprint_it_was_shown_and_a_reason_and_records_one_change_set()
    {
        var topic = await Node("topics", Study);
        Assert.Equal("Matematik, TYT / Sayılar / Temel Kavramlar / Rakam ve Sayı", topic.GetProperty("path").GetString());
        var fingerprint = topic.GetProperty("fingerprint").GetString();

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/topics/{Study}", new { name = "Rakamlar", reason = "kısa", fingerprint })).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Put, $"/topics/{Study}", new { name = "Rakamlar", reason = "Ad sadeleştirildi", fingerprint = "eski" })).Status);

        var (status, saved) = await Send(HttpMethod.Put, $"/topics/{Study}", new { name = "Rakamlar", displayOrder = 3, reason = "Ad sadeleştirildi", fingerprint });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Rakamlar", saved.GetProperty("name").GetString());
        var sequence = saved.GetProperty("changeSet").GetInt64();
        Assert.NotEqual(fingerprint, saved.GetProperty("fingerprint").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Put, $"/topics/{Study}", new { name = "Rakam", reason = "Eski ekrandan", fingerprint })).Status);

        var payload = await Payload(sequence);
        Assert.Equal(new[] { Study.ToString() }, Ids(payload, "upserts", "topics"));
        await using var db = Db();
        var set = await db.ChangeSets.SingleAsync(x => x.Sequence == sequence);
        Assert.Equal((Admin, "Konu düzenleme: Ad sadeleştirildi"), (set.PublishedBy!.Value, set.Summary));
    }

    [Fact]
    public async Task New_nodes_start_inactive_and_follow_Kocluk_s_rules()
    {
        var (status, exam) = await Send(HttpMethod.Post, "/exams", new { name = "Akademi Giriş Sınavı", code = "ags", displayOrder = 6, reason = "Yeni sınav türü" });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("AGS", exam.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/exams", new { name = "Tekrar", code = "AGS", reason = "Aynı kod yeniden" })).Status);
        var edit = new { name = "AGS", code = "AGS2", reason = "Kod değişikliği", fingerprint = exam.GetProperty("fingerprint").GetString() };
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/exams/{exam.GetProperty("id").GetGuid()}", edit)).Status);

        var (_, unit) = await Send(HttpMethod.Post, "/units", new { name = "Problemler", parentId = Lesson, displayOrder = 2, reason = "Yeni ünite" });
        Assert.False(unit.GetProperty("isActive").GetBoolean());
        // An upper topic with outcomes takes a new sub topic only when its outcomes are moved to it.
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/topics", new { name = "Alt", parentId = Study, reason = "İkinci düzey yok" })).Status);
        var (created, sub) = await Send(HttpMethod.Post, "/topics", new { name = "Doğal Sayılar", parentId = Upper, reason = "Yeni alt konu" });
        Assert.Equal(HttpStatusCode.OK, created);
        Assert.Equal(Upper, sub.GetProperty("parentId").GetGuid());

        var (made, outcome) = await Send(HttpMethod.Post, "/outcomes", new
        {
            name = "Basamak değerini bulur.", code = "MAT.1.2", parentId = Other, officialTopicId = OfficialTopicId, sourcePage = 4, reason = "Yeni kazanım"
        });
        Assert.Equal(HttpStatusCode.OK, made);
        var payload = await Payload(outcome.GetProperty("changeSet").GetInt64());
        Assert.Equal(new[] { outcome.GetProperty("id").GetString()! }, Ids(payload, "upserts", "outcomes"));
        Assert.Equal(new[] { $"{Other}/{outcome.GetProperty("id").GetString()}" }, Ids(payload, "upserts", "topicOutcomes"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/outcomes", new
            { name = "Aynı kod", code = "MAT.1.2", parentId = Other, officialTopicId = OfficialTopicId, sourcePage = 4, reason = "Aynı kod yeniden" })).Status);
    }

    [Fact]
    public async Task Status_follows_the_parents_and_children_and_outcomes_are_archived()
    {
        var unit = await Node("units", Unit);
        var off = new { isActive = false, reason = "Ünite kaldırıldı", fingerprint = unit.GetProperty("fingerprint").GetString() };
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/units/{Unit}/status", off)).Status);

        var outcome = await Node("outcomes", Outcome);
        Assert.Equal("approved", Assert.Single(outcome.GetProperty("mappings").EnumerateArray()).GetProperty("status").GetString());
        var (status, archived) = await Send(HttpMethod.Put, $"/outcomes/{Outcome}/status",
            new { isActive = false, reason = "Program dışı kaldı", fingerprint = outcome.GetProperty("fingerprint").GetString() });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(archived.GetProperty("isActive").GetBoolean());
        await using var db = Db();
        Assert.True((await db.Outcomes.SingleAsync(x => x.Id == Outcome)).IsArchived);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Send(HttpMethod.Delete, $"/topics/{Study}")).Status);
    }

    [Fact]
    public async Task A_unit_moves_in_place_with_its_topics_or_as_a_copy_that_leaves_the_old_one_inactive()
    {
        var unit = await Node("units", Unit);
        var (moved, node) = await Send(HttpMethod.Post, $"/units/{Unit}/move",
            new { destinationId = Twin, reason = "Ders birleştirme", fingerprint = unit.GetProperty("fingerprint").GetString() });
        Assert.Equal(HttpStatusCode.OK, moved);
        Assert.Equal(Unit, node.GetProperty("id").GetGuid());
        var inPlace = await Payload(node.GetProperty("changeSet").GetInt64());
        Assert.Equal(new[] { Unit.ToString() }, Ids(inPlace, "upserts", "units"));
        Assert.Equal(new[] { Upper, Study, Other }.Select(x => x.ToString()).Order(), Ids(inPlace, "upserts", "topics").Order());
        Assert.All(inPlace.GetProperty("upserts").GetProperty("topics").EnumerateArray(), row => Assert.Equal(Twin, row.GetProperty("LessonId").GetGuid()));

        unit = await Node("units", Unit);
        var (copied, copy) = await Send(HttpMethod.Post, $"/units/{Unit}/move",
            new { destinationId = Lesson, copy = true, reason = "Geri, geçmişi koruyarak", fingerprint = unit.GetProperty("fingerprint").GetString() });
        Assert.Equal(HttpStatusCode.OK, copied);
        Assert.NotEqual(Unit, copy.GetProperty("id").GetGuid());
        await using var db = Db();
        Assert.False((await db.Units.SingleAsync(x => x.Id == Unit)).IsActive);
        Assert.All(await db.Topics.Where(x => x.UnitId == Unit).ToListAsync(), topic => Assert.False(topic.IsActive));
        var copies = await db.Topics.Where(x => x.UnitId == copy.GetProperty("id").GetGuid()).ToListAsync();
        Assert.Equal(3, copies.Count);
        var studyCopy = copies.Single(x => x.Name == "Rakam ve Sayı");
        var link = await db.TopicOutcomes.SingleAsync(x => x.TopicId == studyCopy.Id);
        Assert.True(link.IsApproved);
        Assert.True(await db.TopicOutcomes.AnyAsync(x => x.TopicId == Study && x.OutcomeId == Outcome), "The old topic keeps its link for history.");
    }

    [Fact]
    public async Task An_outcome_moves_as_a_new_link_waiting_for_review_and_the_old_link_is_rejected_not_deleted()
    {
        var outcome = await Node("outcomes", Outcome);
        var (status, moved) = await Send(HttpMethod.Post, $"/outcomes/{Outcome}/move", new
            { destinationId = Other, sourceTopicId = Study, reason = "Yanlış konuya bağlanmıştı", fingerprint = outcome.GetProperty("fingerprint").GetString() });
        Assert.Equal(HttpStatusCode.OK, status);
        var payload = await Payload(moved.GetProperty("changeSet").GetInt64());
        Assert.Equal(new[] { $"{Study}/{Outcome}", $"{Other}/{Outcome}" }.Order(), Ids(payload, "upserts", "topicOutcomes").Order());
        Assert.Empty(Ids(payload, "deletes", "topicOutcomes"));
        var mappings = moved.GetProperty("mappings").EnumerateArray().ToDictionary(x => x.GetProperty("topicId").GetGuid(), x => x.GetProperty("status").GetString());
        Assert.Equal(("pending", "rejected"), (mappings[Other], mappings[Study]));

        // Moving it back reopens the rejected link instead of making a second one.
        var (back, again) = await Send(HttpMethod.Post, $"/outcomes/{Outcome}/move", new
            { destinationId = Study, sourceTopicId = Other, reason = "Yine ilk konuya", fingerprint = moved.GetProperty("fingerprint").GetString() });
        Assert.Equal(HttpStatusCode.OK, back);
        mappings = again.GetProperty("mappings").EnumerateArray().ToDictionary(x => x.GetProperty("topicId").GetGuid(), x => x.GetProperty("status").GetString());
        Assert.Equal(("rejected", "pending"), (mappings[Other], mappings[Study]));
    }

    [Fact]
    public async Task Links_are_reviewed_in_bulk_with_skips_and_one_change_set()
    {
        var (status, queue) = await Send(HttpMethod.Get, "/links?status=approved");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Matematik, TYT / Sayılar / Temel Kavramlar / Rakam ve Sayı", Assert.Single(queue.GetProperty("items").EnumerateArray()).GetProperty("topicPath").GetString());
        var items = new[] { new { topicId = Study, outcomeId = Outcome }, new { topicId = Other, outcomeId = Outcome } };
        var (_, review) = await Send(HttpMethod.Post, "/links/review", new { items, decision = "reject", reason = "Kapsam dışı bulundu" });
        Assert.Equal(1, review.GetProperty("changed").GetInt32());
        Assert.Equal("Bağlantı bulunamadı.", Assert.Single(review.GetProperty("skipped").EnumerateArray()).GetProperty("reason").GetString());
        var payload = await Payload(review.GetProperty("changeSet").GetInt64());
        Assert.Equal(new[] { $"{Study}/{Outcome}" }, Ids(payload, "upserts", "topicOutcomes"));
        var (_, again) = await Send(HttpMethod.Post, "/links/review", new { items, decision = "reject", reason = "Kapsam dışı bulundu" });
        Assert.Equal((0, JsonValueKind.Null), (again.GetProperty("changed").GetInt32(), again.GetProperty("changeSet").ValueKind));
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/links/review", new { items, decision = "delete", reason = "Silinsin istendi" })).Status);
    }

    [Fact]
    public async Task Outcome_source_ids_and_YKS_scopes_are_replaced_and_their_removed_rows_are_deleted()
    {
        var (_, saved) = await Send(HttpMethod.Put, $"/outcomes/{Outcome}/source", new
            { sourceUrl = "https://meb.gov.tr/program", sourceIds = new[] { new { source = "meb", sourceId = "M.1.1" } }, reason = "MEB kimliği eklendi" });
        Assert.Equal("M.1.1", Assert.Single(saved.GetProperty("sourceIds").EnumerateArray()).GetProperty("sourceId").GetString());
        var (_, cleared) = await Send(HttpMethod.Put, $"/outcomes/{Outcome}/source", new { sourceUrl = (string?)null, sourceIds = Array.Empty<object>(), reason = "Kimlik yanlıştı" });
        var removed = await Payload(cleared.GetProperty("changeSet").GetInt64());
        Assert.Single(Ids(removed, "deletes", "outcomeSources"));
        Assert.Equal(new[] { Outcome.ToString() }, Ids(removed, "upserts", "outcomes"));

        var (status, scopes) = await Send(HttpMethod.Put, $"/topics/{Study}/yks-scopes", new
            { scopes = new[] { new { scoreType = "tyt", testCode = "TYT.MAT", examCode = "TYT", excludedOutcomeIds = new[] { Outcome } } }, reason = "ÖSYM kılavuzu" });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("TYT.MAT", Assert.Single(scopes.GetProperty("scopes").EnumerateArray()).GetProperty("testCode").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/topics/{Study}/yks-scopes", new
            { scopes = new[] { new { scoreType = "SAY", testCode = "TYT.MAT", examCode = "AYT", excludedOutcomeIds = Array.Empty<Guid>() } }, reason = "Yanlış oturum" })).Status);
        var (_, none) = await Send(HttpMethod.Put, $"/topics/{Study}/yks-scopes", new { scopes = Array.Empty<object>(), reason = "Kapsam kaldırıldı" });
        var gone = await Payload(none.GetProperty("changeSet").GetInt64());
        var key = Assert.Single(gone.GetProperty("deletes").GetProperty("yksScopes").EnumerateArray());
        Assert.Equal(("TYT", "TYT.MAT"), (key.GetProperty("ScoreType").GetString(), key.GetProperty("TestCode").GetString()));
    }

    [Fact]
    public async Task Study_data_belongs_to_the_curriculum_topic_minutes_exam_sessions_and_estimates_reach_services()
    {
        var fingerprint = (await Node("topics", Study)).GetProperty("fingerprint").GetString();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/topics/{Study}",
            new { name = "Rakam ve Sayı", reason = "Süre girildi", fingerprint, estimatedMinutes = 90, yieldWeight = 9 })).Status);
        var (status, topic) = await Send(HttpMethod.Put, $"/topics/{Study}",
            new { name = "Rakam ve Sayı", reason = "Süre girildi", fingerprint, estimatedMinutes = 90, yieldWeight = 5 });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal((90, 5), (topic.GetProperty("estimatedMinutes").GetInt32(), topic.GetProperty("yieldWeight").GetInt32()));
        Assert.Equal(new[] { Study.ToString() }, Ids(await Payload(topic.GetProperty("changeSet").GetInt64()), "upserts", "topics"));

        var (saved, sessions) = await Send(HttpMethod.Put, $"/exams/{Tyt}/sessions", new
        {
            sessions = new[]
            {
                new { id = (Guid?)null, date = "2027-06-19", label = "YKS 2027", applicationStart = (string?)"2027-02-01", applicationEnd = (string?)"2027-02-20" },
                new { id = (Guid?)null, date = "2028-06-17", label = "YKS 2028", applicationStart = (string?)null, applicationEnd = (string?)null }
            },
            reason = "ÖSYM takvimi"
        });
        Assert.Equal(HttpStatusCode.OK, saved);
        var first = sessions.GetProperty("sessions")[0];
        Assert.Equal("YKS 2027", first.GetProperty("label").GetString());
        var kept = first.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/exams/{Tyt}/sessions", new
            { sessions = new[] { new { id = (Guid?)null, date = "2027-06-19", label = "YKS", applicationStart = (string?)"2027-03-01", applicationEnd = (string?)"2027-02-01" } }, reason = "Ters tarih" })).Status);
        var (_, replaced) = await Send(HttpMethod.Put, $"/exams/{Tyt}/sessions", new
            { sessions = new[] { new { id = (Guid?)kept, date = "2027-06-20", label = "YKS 2027", applicationStart = (string?)null, applicationEnd = (string?)null } }, reason = "Tarih değişti" });
        Assert.Equal(kept, Assert.Single(replaced.GetProperty("sessions").EnumerateArray()).GetProperty("id").GetGuid());
        var payload = await Payload(replaced.GetProperty("changeSet").GetInt64());
        Assert.Equal(new[] { kept.ToString() }, Ids(payload, "upserts", "examSessions"));
        Assert.Single(Ids(payload, "deletes", "examSessions"));

        var estimate = Guid.NewGuid();
        await using (var db = Db())
        {
            db.DurationEstimates.Add(OutcomeDurationEstimate.Create(estimate, Outcome, 1, 40, 30, 10, OutcomeDurationEstimate.ReviewedStudy, "High",
                "Sınıf içi gözlem", Admin, DateTime.UtcNow, true));
            await db.SaveChangesAsync();
            db.TopicOutcomeShares.Add(TopicOutcomeShare.Create(Study, Outcome, estimate, 40, 30, 10, ""));
            await db.SaveChangesAsync();
        }

        var service = _factory.CreateClient();
        service.DefaultRequestHeaders.Add("X-Internal-Service-Key", ServiceKey);
        using var bundle = JsonDocument.Parse(await service.GetStringAsync($"/internal/curriculum/v1/lessons/{Lesson}/bundle"));
        var studyTopic = bundle.RootElement.GetProperty("topics").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == Study);
        Assert.Equal((90, 5), (studyTopic.GetProperty("estimatedMinutes").GetInt32(), studyTopic.GetProperty("yieldWeight").GetInt32()));
        Assert.Equal(3, bundle.RootElement.GetProperty("topics").EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == Other).GetProperty("yieldWeight").GetInt32());
        var read = Assert.Single(bundle.RootElement.GetProperty("estimates").EnumerateArray());
        Assert.Equal((estimate, 80), (read.GetProperty("id").GetGuid(), read.GetProperty("learningMinutes").GetInt32() + read.GetProperty("practiceMinutes").GetInt32() + read.GetProperty("checkMinutes").GetInt32()));
        Assert.Equal(estimate, Assert.Single(bundle.RootElement.GetProperty("shares").EnumerateArray()).GetProperty("estimateId").GetGuid());
        using var calendar = JsonDocument.Parse(await service.GetStringAsync("/internal/curriculum/v1/exam-sessions"));
        var sitting = Assert.Single(calendar.RootElement.EnumerateArray());
        Assert.Equal(("TYT", "2027-06-20"), (sitting.GetProperty("examCode").GetString(), sitting.GetProperty("date").GetString()));
    }

    [Fact]
    public async Task Bulk_deactivation_goes_children_first_and_archives_outcomes_no_active_topic_links_to()
    {
        var (status, result) = await Send(HttpMethod.Post, "/bulk/status", new
            { kind = "units", ids = new[] { Unit, Guid.NewGuid() }, active = false, includeDescendants = true, reason = "Ünite programdan çıktı" });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(5, result.GetProperty("changed").GetInt32()); // the unit, three topics, the outcome
        Assert.Equal("Kayıt bulunamadı.", Assert.Single(result.GetProperty("skipped").EnumerateArray()).GetProperty("reason").GetString());
        var payload = await Payload(result.GetProperty("changeSet").GetInt64());
        Assert.Equal(3, Ids(payload, "upserts", "topics").Count());
        Assert.Equal(new[] { Outcome.ToString() }, Ids(payload, "upserts", "outcomes"));
        await using var db = Db();
        Assert.True((await db.Outcomes.SingleAsync(x => x.Id == Outcome)).IsArchived);

        var (_, back) = await Send(HttpMethod.Post, "/bulk/status", new
            { kind = "units", ids = new[] { Unit }, active = true, includeDescendants = true, reason = "Ünite geri geldi" });
        Assert.Equal(5, back.GetProperty("changed").GetInt32());
    }

    [Fact]
    public async Task Curriculum_versions_move_too_new_ones_take_unversioned_lessons_and_publication_needs_the_fingerprint()
    {
        var (_, list) = await Send(HttpMethod.Get, "/versions");
        var current = Assert.Single(list.EnumerateArray());
        Assert.Equal(2, current.GetProperty("lessonCount").GetInt32());

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/versions", new
            { code = "katalog-2027", name = "Yeni", versionLabel = "2027.1", validFromYear = 2027, validToYear = 2028, source = "km", lessonIds = new[] { Lesson }, reason = "Yeni sürüm" })).Status);
        var (_, lesson) = await Send(HttpMethod.Post, "/lessons", new { name = "Fizik", examCode = "TYT", parentId = Tyt, reason = "Yeni ders" });
        var (created, version) = await Send(HttpMethod.Post, "/versions", new
        {
            code = "katalog-2027", name = "Yeni", versionLabel = "2027.1", validFromYear = 2027, validToYear = 2028, source = "km",
            lessonIds = new[] { lesson.GetProperty("id").GetGuid() }, reason = "Yeni sürüm"
        });
        Assert.Equal(HttpStatusCode.OK, created);
        var payload = await Payload(version.GetProperty("changeSet").GetInt64());
        Assert.Single(Ids(payload, "upserts", "versions"));
        Assert.Equal(new[] { lesson.GetProperty("id").GetString()! }, Ids(payload, "upserts", "lessons"));

        var publish = new { fingerprint = version.GetProperty("fingerprint").GetString(), isPublished = true, reason = "Yayına alındı" };
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Put, $"/versions/{version.GetProperty("id").GetGuid()}/publication", publish)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Put, $"/versions/{Version}/publication",
            new { fingerprint = "eski", isPublished = false, reason = "Yayından kaldırıldı" })).Status);
        var (ok, unpublished) = await Send(HttpMethod.Put, $"/versions/{Version}/publication",
            new { fingerprint = current.GetProperty("fingerprint").GetString(), isPublished = false, reason = "Yayından kaldırıldı" });
        Assert.Equal(HttpStatusCode.OK, ok);
        Assert.False(unpublished.GetProperty("isPublished").GetBoolean());
    }

    [Fact]
    public async Task A_content_pack_records_its_edit_with_the_database_function_the_migration_creates()
    {
        await using (var db = Db())
        {
            await db.Database.ExecuteSqlRawAsync($"UPDATE curriculum.topics SET \"Name\" = 'Rakamlar' WHERE \"Id\" = '{Study}'");
            var keys = $"{{\"topics\":[{{\"Id\":\"{Study}\"}}]}}";
            var sequence = await db.Database.SqlQueryRaw<long?>("SELECT curriculum.record_change_set('KM paketi: konu adı', NULL, {0}::jsonb) AS \"Value\"", keys).SingleAsync();
            Assert.NotNull(sequence);
            var payload = await Payload(sequence!.Value);
            var row = Assert.Single(payload.GetProperty("upserts").GetProperty("topics").EnumerateArray());
            Assert.Equal("Rakamlar", row.GetProperty("Name").GetString());
        }
    }

    [Fact]
    public async Task Estimates_topic_study_fields_and_the_quality_report_are_managed_here()
    {
        // ADR-003 A4a: a reviewed estimate is created unpublished, split over the approved topics, then published or withdrawn.
        var (created, estimates) = await Send(HttpMethod.Post, $"/outcomes/{Outcome}/estimates", new
        {
            learningMinutes = 40, practiceMinutes = 20, checkMinutes = 10, confidence = "High", evidence = "Sınıf içi gözlem",
            reason = "İlk süre tahmini", topicShares = new[] { new { topicId = Study, learningMinutes = 40, practiceMinutes = 20, checkMinutes = 10, scopeDescription = "Tümü" } }
        });
        Assert.Equal(HttpStatusCode.OK, created);
        var first = Assert.Single(estimates.GetProperty("estimates").EnumerateArray());
        Assert.Equal((1, false, 1), (first.GetProperty("number").GetInt32(), first.GetProperty("isPublished").GetBoolean(),
            first.GetProperty("shares").GetArrayLength()));
        var payload = await Payload(estimates.GetProperty("changeSet").GetInt64());
        Assert.Equal(new[] { first.GetProperty("id").GetString()! }, Ids(payload, "upserts", "durationEstimates"));
        // A split must cover the approved topics exactly and add up to each component.
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, $"/outcomes/{Outcome}/estimates", new
        {
            learningMinutes = 40, practiceMinutes = 20, checkMinutes = 10, confidence = "High", evidence = "Sınıf içi gözlem", reason = "Eksik pay",
            topicShares = new[] { new { topicId = Study, learningMinutes = 30, practiceMinutes = 20, checkMinutes = 10, scopeDescription = "" } }
        })).Status);
        var id = first.GetProperty("id").GetGuid();
        var (published, afterPublish) = await Send(HttpMethod.Put, $"/outcomes/{Outcome}/estimates/{id}/publication", new { isPublished = true, reason = "İnceleme bitti" });
        Assert.Equal(HttpStatusCode.OK, published);
        Assert.True(afterPublish.GetProperty("estimates")[0].GetProperty("isPublished").GetBoolean());
        // A new estimate without shares takes the published split, rescaled.
        var (_, second) = await Send(HttpMethod.Post, $"/outcomes/{Outcome}/estimates", new
            { learningMinutes = 80, practiceMinutes = 40, checkMinutes = 20, confidence = "Medium", evidence = "İkinci gözlem", reason = "Süre güncellendi" });
        var newest = second.GetProperty("estimates")[0];
        Assert.Equal((2, 80), (newest.GetProperty("number").GetInt32(), newest.GetProperty("shares")[0].GetProperty("learningMinutes").GetInt32()));
        var (withdrawn, afterWithdraw) = await Send(HttpMethod.Put, $"/outcomes/{Outcome}/estimates/{id}/publication", new { isPublished = false, reason = "Yayından kaldırıldı" });
        Assert.Equal(HttpStatusCode.OK, withdrawn);
        Assert.All(afterWithdraw.GetProperty("estimates").EnumerateArray(), x => Assert.False(x.GetProperty("isPublished").GetBoolean()));

        // Topic minutes and yield weight in bulk; a topic changed meanwhile is skipped.
        var (patched, batch) = await Send(HttpMethod.Post, "/topics/study", new
        {
            items = new object[]
            {
                new { id = Study, expectedMinutes = (int?)null, expectedYieldWeight = 3, estimatedMinutes = (int?)45, yieldWeight = (int?)4 },
                new { id = Other, expectedMinutes = (int?)99, expectedYieldWeight = 3, estimatedMinutes = (int?)30, yieldWeight = (int?)null }
            },
            reason = "Süreler girildi"
        });
        Assert.Equal(HttpStatusCode.OK, patched);
        Assert.Equal(1, batch.GetProperty("changed").GetInt32());
        Assert.Equal(Other, Assert.Single(batch.GetProperty("skipped").EnumerateArray()).GetProperty("id").GetGuid());
        var topic = await Node("topics", Study);
        Assert.Equal((45, 4), (topic.GetProperty("estimatedMinutes").GetInt32(), topic.GetProperty("yieldWeight").GetInt32()));

        // The quality report: Other has no minutes and no outcome; the CSV names the issue.
        var (reported, report) = await Send(HttpMethod.Get, $"/quality?lessonId={Lesson}");
        Assert.Equal(HttpStatusCode.OK, reported);
        Assert.Contains(report.GetProperty("items").EnumerateArray(), x => x.GetProperty("topicId").GetGuid() == Other
            && x.GetProperty("issue").GetString() == "noMinutes");
        Assert.True(report.GetProperty("counts").GetProperty("noOutcomes").GetInt32() >= 1);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "/quality?issue=unknown")).Status);
        using var csvRequest = new HttpRequestMessage(HttpMethod.Get, Root + $"/quality/export.csv?lessonId={Lesson}&issue=noMinutes");
        using var csv = await Client().SendAsync(csvRequest);
        Assert.Contains("Süresi yok;", await csv.Content.ReadAsStringAsync());
    }
}
