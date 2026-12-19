using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SiteManagement.Application.Charges;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Domain;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.Infrastructure.GeneralMeetings;

/// <summary>
/// 19.12.2026: the general assembly (genel kurul). Every step after creating the meeting is optional: the documents print
/// without a send, decisions save without attendance, the minutes print without votes.
/// </summary>
public sealed partial class GeneralMeetingOperations(SiteManagementDbContext db, NotificationOperations notifications, TimeProvider time, IConfiguration configuration)
{
    private static readonly TimeZoneInfo Turkey = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private DateTimeOffset Now => time.GetUtcNow();
    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Turkey).DateTime);

    public static DateTimeOffset Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Turkey);

    public async Task<IReadOnlyList<MeetingSummaryDto>> ListAsync(Guid propertyId, CancellationToken ct) =>
        await db.GeneralMeetings.AsNoTracking().Where(m => m.PropertyId == propertyId).OrderByDescending(m => m.FirstAt)
            .Select(m => new MeetingSummaryDto(m.Id, m.Kind, m.Title, m.FirstAt, m.FirstPlace, m.Status, m.CalledAtUtc)).ToListAsync(ct);

    public async Task<MeetingDto?> GetAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        return m is null ? null : await ToDtoAsync(m, ct);
    }

    public async Task<MeetingDto> CreateAsync(Guid propertyId, Guid userId, SaveMeetingRequest request, CancellationToken ct)
    {
        Validate(request);
        var m = new GeneralMeeting { Id = Guid.NewGuid(), PropertyId = propertyId, CreatedByUserId = userId, CreatedAtUtc = Now };
        Apply(m, request);
        db.GeneralMeetings.Add(m);
        var order = 1;
        foreach (var title in Clean(request.Agenda))
            db.MeetingAgendaItems.Add(new MeetingAgendaItem { Id = Guid.NewGuid(), MeetingId = m.Id, Order = order++, Title = title });
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(m, ct);
    }

    public async Task<MeetingDto?> UpdateAsync(Guid propertyId, Guid id, SaveMeetingRequest request, CancellationToken ct)
    {
        Validate(request);
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null) return null;
        Apply(m, request);
        var titles = Clean(request.Agenda);
        var items = await db.MeetingAgendaItems.Where(i => i.MeetingId == id).ToListAsync(ct);
        for (var n = 0; n < titles.Count; n++)
        {
            var existing = items.FirstOrDefault(i => i.Order == n + 1);
            if (existing is null)
                db.MeetingAgendaItems.Add(new MeetingAgendaItem { Id = Guid.NewGuid(), MeetingId = id, Order = n + 1, Title = titles[n] });
            else existing.Title = titles[n];
        }
        var removed = items.Where(i => i.Order > titles.Count).ToList();
        var removedIds = removed.Select(i => i.Id).ToList();
        db.MeetingVotes.RemoveRange(await db.MeetingVotes.Where(v => removedIds.Contains(v.AgendaItemId)).ToListAsync(ct));
        db.MeetingAgendaItems.RemoveRange(removed);
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(m, ct);
    }

    public async Task<bool> DeleteAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null) return false;
        if (m.Status != MeetingStatus.Draft)
            throw new FinanceRuleException("Meeting.NotDraft", "Çağrısı gönderilmiş toplantı silinemez.");
        db.GeneralMeetings.Remove(m);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<MeetingDto?> SetHeldAsync(Guid propertyId, Guid id, SetHeldRequest request, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null) return null;
        m.HeldSession = request.Session;
        m.ChairName = Trim(request.ChairName, 300);
        m.SecretaryNames = Trim(request.SecretaryNames, 300);
        if (m.Status < MeetingStatus.Held) m.Status = MeetingStatus.Held;
        m.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(m, ct);
    }

    private async Task<MeetingDto> ToDtoAsync(GeneralMeeting m, CancellationToken ct)
    {
        var agenda = await db.MeetingAgendaItems.AsNoTracking().Where(i => i.MeetingId == m.Id).OrderBy(i => i.Order)
            .Select(i => new AgendaItemDto(i.Id, i.Order, i.Title, i.DecisionText, i.VoteMode, i.YesCount, i.NoCount, i.AbstainCount)).ToListAsync(ct);
        var showShare = await db.Units.AsNoTracking()
            .AnyAsync(u => u.PropertyId == m.PropertyId && u.IsActive && u.UnitType != UnitType.CommonArea && u.LandShareRatio > 0, ct);
        var days = DateOnly.FromDateTime(Local(m.FirstAt).DateTime).DayNumber - Today.DayNumber;
        return new MeetingDto(m.Id, m.Kind, m.Title, m.FirstAt, m.FirstPlace, m.Status, m.CalledAtUtc, m.SecondAt, m.SecondPlace, m.CallText,
            m.HeldSession, m.ChairName, m.SecretaryNames, agenda, showShare, days);
    }

    private void Apply(GeneralMeeting m, SaveMeetingRequest r)
    {
        m.Kind = r.Kind == MeetingKind.Extraordinary ? MeetingKind.Extraordinary : MeetingKind.Ordinary;
        m.Title = r.Title.Trim();
        m.FirstAt = r.FirstAt.ToUniversalTime();
        m.FirstPlace = r.FirstPlace.Trim();
        m.SecondAt = r.SecondAt?.ToUniversalTime();
        m.SecondPlace = Trim(r.SecondPlace, 200);
        m.CallText = Trim(r.CallText, 4000);
        m.UpdatedAtUtc = Now;
    }

    private static void Validate(SaveMeetingRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Trim().Length > 200)
            throw new FinanceRuleException("Meeting.Title", "Toplantı başlığı boş olamaz ve 200 karakteri geçemez.");
        if (string.IsNullOrWhiteSpace(r.FirstPlace) || r.FirstPlace.Trim().Length > 200)
            throw new FinanceRuleException("Meeting.Place", "Toplantı yeri boş olamaz ve 200 karakteri geçemez.");
        if (r.SecondAt is { } second && second <= r.FirstAt)
            throw new FinanceRuleException("Meeting.SecondAt", "İkinci toplantı tarihi ilk toplantıdan sonra olmalı.");
        var agenda = Clean(r.Agenda);
        if (agenda.Count > 40 || agenda.Any(a => a.Length > 300))
            throw new FinanceRuleException("Meeting.Agenda", "Gündem en fazla 40 madde olabilir, her madde en fazla 300 karakter.");
    }

    private static List<string> Clean(IReadOnlyList<string>? agenda) =>
        (agenda ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()).ToList();

    private static string? Trim(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim() is var t && t.Length > max ? t[..max] : value.Trim();

    private static List<T> FromJson<T>(string json) => JsonSerializer.Deserialize<List<T>>(json) ?? [];
}
