using System.Net;
using System.Net.Http.Json;
using EduPlatform.Shared.Ai;
using EduPlatform.Shared.Contracts.Billing;
using EduPlatform.Shared.Security.Services;
using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-005 A4 / ADR-004: "Çalışma yardımcısı". A conversation on a topic the student may study (the same package and seat rule
/// as every study screen), started only after the student's consent. ai-service keeps, masks, moderates and erases the words;
/// this service keeps only who owns which conversation. The use is learning.tutor (D2: our own server only).
/// </summary>
public sealed class TutorService(LearningDbContext db, IAiChat chat, IAiClient ai, PackageItemAccess access, ICurriculumTree curriculum,
    IHttpClientFactory httpFactory, IConfiguration configuration, TimeProvider clock) : ITutor
{
    public const string UseKey = "learning.tutor";
    /// <summary>The consent text the app shows (docs/legal/YAPAY_ZEKA_YASAL_TASLAKLAR_2026-12-09.md, a draft until the lawyer approves).</summary>
    public const string ConsentVersion = "2026-12-09-taslak";
    public const int MaxText = 2_000;
    private static readonly HashSet<string> Unavailable = new(StringComparer.Ordinal) { "Ai.NotConfigured", "Ai.NoLocalModel", "Ai.AllModelsFailed" };

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<TutorStatus> StatusAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var consent = await db.TutorConsents.AsNoTracking().FirstOrDefaultAsync(row => row.StudentId == studentId, cancellationToken);
        return new TutorStatus(ai.Enabled, consent?.Version == ConsentVersion, ConsentVersion);
    }

    public async Task<TutorStatus> ConsentAsync(Guid studentId, string version, CancellationToken cancellationToken)
    {
        if (version != ConsentVersion) throw new TutorException("Learning.TutorConsent", "Onay metni değişti; sayfayı yenileyip yeni metni oku.", 400);
        await db.TutorConsents.Where(row => row.StudentId == studentId).ExecuteDeleteAsync(cancellationToken);
        db.TutorConsents.Add(TutorConsent.Accept(studentId, version, Now));
        await db.SaveChangesAsync(cancellationToken);
        return await StatusAsync(studentId, cancellationToken);
    }

    public async Task<TutorStatus> WithdrawAsync(Guid studentId, CancellationToken cancellationToken)
    {
        await db.TutorConsents.Where(row => row.StudentId == studentId).ExecuteDeleteAsync(cancellationToken);
        return await StatusAsync(studentId, cancellationToken);
    }

    public async Task<TutorStarted?> StartAsync(Guid studentId, TutorStartRequest request, CancellationToken cancellationToken)
    {
        await EnsureReadyAsync(studentId, cancellationToken);
        if (await TopicAsync(studentId, request.TopicId, cancellationToken) is not { } topic) return null;
        var institution = (await StudentInstitutionsAsync(studentId, cancellationToken)).FirstOrDefault();
        var id = await CallAsync(() => chat.StartAsync(UseKey, studentId, institution?.Id, cancellationToken));
        db.TutorConversations.Add(TutorConversation.Start(id, studentId, request.TopicId, Now));
        await db.SaveChangesAsync(cancellationToken);
        return new TutorStarted(id, request.TopicId, topic.Name);
    }

    public async Task<TutorReply?> SayAsync(Guid studentId, Guid conversationId, string? text, IReadOnlyList<string> names, Func<string, ValueTask> onText,
        CancellationToken cancellationToken)
    {
        var message = (text ?? "").Trim();
        if (message.Length is 0 or > MaxText) throw new TutorException("Learning.TutorText", $"İletin 1–{MaxText} karakter olmalı.", 400);
        await EnsureReadyAsync(studentId, cancellationToken);
        var conversation = await db.TutorConversations.AsNoTracking().FirstOrDefaultAsync(row => row.Id == conversationId && row.StudentId == studentId, cancellationToken);
        if (conversation is null) return null;
        // The topic is checked again on every message: a package or a seat that ended closes the helper too.
        if (await TopicAsync(studentId, conversation.TopicId, cancellationToken) is not { } topic) return null;
        var institution = (await StudentInstitutionsAsync(studentId, cancellationToken)).FirstOrDefault();
        var mask = names.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()).ToList();
        if (institution is not null) mask.Add(institution.Name);
        var variables = new Dictionary<string, string> { ["topic"] = topic.Describe };
        var reply = await CallAsync(() => chat.SayStreamingAsync(conversationId, message, variables, mask.Distinct().ToArray(), onText, cancellationToken));
        return new TutorReply(reply.Reply, reply.Blocked);
    }

    private sealed record TopicInfo(string Name, string Describe);

    /// <summary>The topic when it has a published package and the student may study its lesson (entitlement or seat).</summary>
    private async Task<TopicInfo?> TopicAsync(Guid studentId, Guid topicId, CancellationToken cancellationToken)
    {
        var package = await db.Packages.AsNoTracking().FirstOrDefaultAsync(row => row.TopicId == topicId && row.Status == PackageStatus.Published, cancellationToken);
        if (package is null || !await access.AllowsLessonAsync(studentId, package.LessonId, cancellationToken)) return null;
        var tree = await curriculum.GetLessonAsync(package.LessonId, cancellationToken);
        var topic = tree?.Topics.FirstOrDefault(row => row.Id == topicId);
        if (tree is null || topic is null) return null;
        var unit = tree.Units.FirstOrDefault(row => row.Id == topic.UnitId)?.Name;
        var lesson = string.Join(" ", new[] { tree.Lesson.ExamCode, tree.Lesson.Grade is { } grade ? $"{grade}. sınıf" : null, tree.Lesson.Name }.Where(part => !string.IsNullOrEmpty(part)));
        return new TopicInfo(topic.Name, $"{lesson} > {unit} > {topic.Name}");
    }

    private async Task EnsureReadyAsync(Guid studentId, CancellationToken cancellationToken)
    {
        if (!ai.Enabled) throw Unavailability();
        if (!(await StatusAsync(studentId, cancellationToken)).Consented)
            throw new TutorException("Learning.TutorConsent", "Çalışma yardımcısını kullanmadan önce bilgilendirme metnini okuyup onaylaman gerekiyor.", 403);
    }

    private static async Task<T> CallAsync<T>(Func<Task<T>> call)
    {
        try { return await call(); }
        catch (AiClientException exception) when (Unavailable.Contains(exception.Code)) { throw Unavailability(); }
        catch (AiClientException exception) when (exception.Code == "Ai.StreamBroken")
        {
            throw new TutorException("Learning.TutorBroken", "Yanıt yarıda kesildi. Yeniden dene.", 502);
        }
        catch (AiClientException) { throw new TutorException("Learning.TutorFailed", "Çalışma yardımcısı bu iletiye yanıt veremedi. Biraz sonra yeniden dene.", 502); }
        catch (HttpRequestException) { throw Unavailability(); }
    }

    private static TutorException Unavailability() =>
        new("Learning.TutorUnavailable", "Çalışma yardımcısı şu an kullanılamıyor. Biraz sonra yeniden dene.", 503);

    /// <summary>The student's school from Identity: the AI setting is the school's, and its name is masked.</summary>
    private async Task<IReadOnlyList<BillingInstitution>> StudentInstitutionsAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var key = configuration["INTERNAL_SERVICE_API_KEY"] ?? configuration["Internal:ServiceApiKey"];
        if (string.IsNullOrWhiteSpace(key)) return [];
        var identity = (configuration["Services:IdentityService"] ?? "http://localhost:5001").TrimEnd('/');
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{identity}/api/internal/billing/student-institutions?userId={studentId:D}");
        request.Headers.Add(InternalServiceAuthentication.HeaderName, key);
        try
        {
            using var response = await httpFactory.CreateClient("identity").SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return [];
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<BillingInstitutionsResponse>(cancellationToken))?.Institutions ?? [];
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // Without the school the platform setting applies (our own server); the conversation goes on.
            return [];
        }
    }
}
