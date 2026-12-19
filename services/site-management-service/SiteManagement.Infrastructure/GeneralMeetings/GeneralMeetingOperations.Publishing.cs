using System.Text;
using Microsoft.EntityFrameworkCore;
using SiteManagement.Application.GeneralMeetings;
using SiteManagement.Domain;

namespace SiteManagement.Infrastructure.GeneralMeetings;

public sealed partial class GeneralMeetingOperations
{
    /// <summary>
    /// Publishes the decisions as one announcement (updated, never duplicated, on a second publish) and closes the meeting.
    /// The text carries results and decision texts only: no names, phones or e-mails.
    /// </summary>
    public async Task<MeetingDto?> PublishAsync(Guid propertyId, Guid id, Guid userId, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null) return null;
        var decisions = await DecisionsAsync(m, ct);
        var title = $"{m.Title} kararları";
        var content = DecisionsText(m, decisions);
        var a = m.PublishedAnnouncementId is { } aid ? await db.Announcements.FirstOrDefaultAsync(x => x.Id == aid, ct) : null;
        a ??= await db.Announcements.FirstOrDefaultAsync(x => x.GeneralMeetingId == id, ct);
        if (a is null)
            db.Announcements.Add(a = new Announcement
            {
                Id = Guid.NewGuid(), PropertyId = propertyId, GeneralMeetingId = id, CreatedByUserId = userId, CreatedAtUtc = Now
            });
        a.Title = title.Length > 200 ? title[..200] : title;
        a.Content = content;
        m.PublishedAnnouncementId = a.Id;
        m.Status = MeetingStatus.Closed;
        m.UpdatedAtUtc = Now;
        await db.SaveChangesAsync(ct);
        return await ToDtoAsync(m, ct);
    }

    public static string DecisionsText(GeneralMeeting m, IReadOnlyList<DecisionDto> decisions)
    {
        var at = m.HeldSession == MeetingSession.Second && m.SecondAt is { } second ? second : m.FirstAt;
        var place = m.HeldSession == MeetingSession.Second ? m.SecondPlace ?? m.FirstPlace : m.FirstPlace;
        var sb = new StringBuilder($"{MeetingTexts.KindText(m.Kind)} genel kurul {Local(at):dd.MM.yyyy HH:mm}, {place} toplantısında alınan kararlar:\n");
        foreach (var d in decisions)
        {
            sb.Append('\n').Append($"{d.Item.Order}. {d.Item.Title}");
            if (d.Item.VoteMode != VoteMode.None)
                sb.Append($": {(d.Result.Accepted ? "Kabul edildi" : "Kabul edilmedi")} ({d.Result.Yes} kabul, {d.Result.No} ret, {d.Result.Abstain} çekimser)");
            if (!string.IsNullOrWhiteSpace(d.Item.DecisionText)) sb.Append('\n').Append(d.Item.DecisionText.Trim());
            sb.Append('\n');
        }
        sb.Append("\nToplantı tutanağı genel kurul sayfasından indirilebilir.");
        return sb.ToString();
    }

    /// <summary>What a member sees: hidden while the meeting is a draft.</summary>
    public async Task<ResidentMeetingDto?> ResidentAsync(Guid propertyId, Guid id, CancellationToken ct)
    {
        var m = await db.GeneralMeetings.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId, ct);
        if (m is null || m.Status == MeetingStatus.Draft) return null;
        var agenda = await db.MeetingAgendaItems.AsNoTracking().Where(i => i.MeetingId == id).OrderBy(i => i.Order).Select(i => i.Title).ToListAsync(ct);
        return new ResidentMeetingDto(m.Id, m.Kind, m.Title, m.FirstAt, m.FirstPlace, m.SecondAt, m.SecondPlace, agenda, m.PublishedAnnouncementId is not null);
    }

    public async Task<(byte[] Bytes, string FileName)?> ResidentPdfAsync(Guid propertyId, Guid id, string kind, CancellationToken ct)
    {
        if (await ResidentAsync(propertyId, id, ct) is not { } view) return null;
        return kind switch
        {
            "call" => await PdfAsync(propertyId, id, "call", null, ct),
            "minutes" when view.DecisionsPublished => await PdfAsync(propertyId, id, "minutes", null, ct),
            _ => null
        };
    }
}
