using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Notification.Application.Interfaces;
using Notification.Domain.Entities;
using Notification.Infrastructure.Persistence;

namespace Notification.Infrastructure.Services;

public sealed record InboxItemView(Guid Id, string? Scope, string Category, string Title, string Body, string? Link, DateTime CreatedAtUtc, bool IsRead);
public sealed record InboxView(int UnreadCount, IReadOnlyList<InboxItemView> Items);
public sealed record InboxGroupReads(Guid GroupId, int Recipients, int Read);

/// <summary>
/// 28.11.2026: in-app notifications for every product. Each product's items carry its key (<see cref="NotificationItem.App"/>);
/// the platform's own inbox (App null) is untouched. A user sees only their own items; read state lives here.
/// </summary>
public sealed class InboxOperations(NotificationDbContext db, TimeProvider clock) : IInboxWriter
{
    public const int MaxItems = 100;
    public const int MaxGroups = 200;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public static Guid ItemId(Guid batchId, Guid userId)
    {
        Span<byte> input = stackalloc byte[32];
        batchId.TryWriteBytes(input[..16]);
        userId.TryWriteBytes(input[16..]);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        var bytes = hash[..16].ToArray();
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x80); // version 8 (name-based, custom)
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    public async Task<int> AddAsync(Guid batchId, string app, IReadOnlyCollection<Guid> userIds, string category, string title, string body,
        string? link, string? scope, Guid? groupId, CancellationToken ct)
    {
        if (!PushApp.IsValidKey(app) || string.IsNullOrWhiteSpace(title)) return 0;
        var users = userIds.Where(u => u != Guid.Empty).Distinct().ToArray();
        if (users.Length == 0) return 0;
        var erased = await db.ErasedRecipients.Where(e => users.Contains(e.UserId)).Select(e => e.UserId).ToListAsync(ct);
        var ids = users.Except(erased).ToDictionary(u => ItemId(batchId, u));
        var existing = await db.Notifications.Where(n => ids.Keys.Contains(n.Id)).Select(n => n.Id).ToListAsync(ct);
        var count = 0;
        foreach (var (id, user) in ids.Where(pair => !existing.Contains(pair.Key)))
        {
            db.Notifications.Add(NotificationItem.ForApp(id, app, user, Cut(category, 40), Cut(title.Trim(), 160), Cut(body.Trim(), 1000),
                string.IsNullOrWhiteSpace(link) ? null : Cut(link.Trim(), 500), string.IsNullOrWhiteSpace(scope) ? null : Cut(scope, 80), groupId, Now));
            count++;
        }
        await db.SaveChangesAsync(ct);
        return count;
    }

    public async Task<InboxView> ListAsync(Guid userId, string app, string? scope, CancellationToken ct)
    {
        var query = db.Notifications.AsNoTracking().Where(n => n.UserId == userId && n.App == app);
        if (!string.IsNullOrWhiteSpace(scope)) query = query.Where(n => n.Scope == scope);
        var unread = await query.CountAsync(n => !n.IsRead, ct);
        var items = await query.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Take(MaxItems)
            .Select(n => new InboxItemView(n.Id, n.Scope, n.Category ?? n.Type, n.Title, n.Message, n.Link, n.CreatedAt, n.IsRead)).ToListAsync(ct);
        return new InboxView(unread, items);
    }

    /// <summary>Marks one item, or every unread item of the app (optionally inside one scope), as read.</summary>
    public async Task<int> MarkReadAsync(Guid userId, string app, Guid? id, string? scope, CancellationToken ct)
    {
        var query = db.Notifications.Where(n => n.UserId == userId && n.App == app && !n.IsRead);
        if (id is { } one) query = query.Where(n => n.Id == one);
        else if (!string.IsNullOrWhiteSpace(scope)) query = query.Where(n => n.Scope == scope);
        var items = await query.ToListAsync(ct);
        foreach (var item in items) item.MarkAsRead(Now);
        await db.SaveChangesAsync(ct);
        return items.Count;
    }

    /// <summary>For the sending service (internal key): how many got each broadcast and how many read it.</summary>
    public async Task<IReadOnlyList<InboxGroupReads>> GroupReadsAsync(string app, IReadOnlyCollection<Guid> groupIds, CancellationToken ct)
    {
        var groups = groupIds.Distinct().Take(MaxGroups).Select(g => (Guid?)g).ToArray();
        return await db.Notifications.AsNoTracking().Where(n => n.App == app && groups.Contains(n.GroupId))
            .GroupBy(n => n.GroupId!.Value)
            .Select(g => new InboxGroupReads(g.Key, g.Count(), g.Count(n => n.IsRead))).ToListAsync(ct);
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}
