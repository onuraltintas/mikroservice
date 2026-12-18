using System.Security.Claims;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using EduPlatform.Shared.Contracts.Events.CourseManagement;
using MassTransit;
using Microsoft.EntityFrameworkCore;

namespace CourseManagement.API;

public sealed record SendGuardianInvitationRequest(Guid Id);
public sealed record GuardianInvitationView(Guid Id, string Email, string Status, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? AcceptedAt);
/// <param name="IsPayer">The institution marked this account as the child's payer (veli planı Aşama 6): it sees the payments.</param>
public sealed record GuardianChildView(Guid StudentId, string StudentName, Guid WorkspaceId, string WorkspaceName, string Relationship,
    bool IsPayer = false);

/// <summary>
/// Guardian accounts (veli planı Aşama 3, 18.12.2026). The owner invites a guardian at the recorded address; the guardian
/// opens an account at maxkampus.com/veli-davet/{code} (or signs in with one at that address) and accepts. The owner
/// can remove the link, which ends the guardian's access at once. Behind the GuardianPortal switch.
/// </summary>
public static class GuardianAccountEndpoints
{
    public static void MapGuardianAccountEndpoints(this RouteGroupBuilder api, WebApplication app)
    {
        api.MapPost("/workspaces/{workspaceId:guid}/guardians/{guardianId:guid}/invitation", async (Guid workspaceId, Guid guardianId,
            SendGuardianInvitationRequest request, ClaimsPrincipal user, CourseManagementDbContext db, IPublishEndpoint publisher,
            CourseEmailOptions emailOptions, CancellationToken ct) =>
        {
            var userId = UserId(user);
            var workspace = await db.Workspaces.AsNoTracking().SingleOrDefaultAsync(item => item.Id == workspaceId && item.OwnerUserId == userId, ct);
            if (workspace is null) return Results.NotFound();
            if (request.Id == Guid.Empty) return Results.BadRequest(new { code = "GuardianInvitation.InvalidInput" });
            var guardian = await db.Guardians.SingleOrDefaultAsync(item => item.Id == guardianId && item.WorkspaceId == workspaceId, ct);
            if (guardian is null) return Results.NotFound();
            if (guardian.UserId is not null) return Results.Conflict(new { code = "Guardian.AlreadyLinked" });
            if (string.IsNullOrWhiteSpace(guardian.Email)) return Results.Conflict(new { code = "Guardian.NoEmail" });
            if (!await HasActiveChildAsync(db, workspaceId, guardianId, ct)) return Results.Conflict(new { code = "Guardian.NoStudent" });
            if (await db.EmailOptOuts.AnyAsync(item => item.WorkspaceId == workspaceId && item.Email == guardian.Email, ct))
                return Results.Conflict(new { code = "Guardian.EmailOptedOut" });

            var now = DateTimeOffset.UtcNow;
            var invitation = await db.GuardianInvitations.FindAsync([request.Id], ct);
            if (invitation is not null && (invitation.WorkspaceId != workspaceId || invitation.GuardianContactId != guardianId))
                return Results.Conflict(new { code = "Invitation.RequestConflict" });
            if (invitation is { Status: InvitationStatus.Accepted }) return Results.Conflict(new { code = "Invitation.AlreadyAccepted" });
            // A second invitation renews the open one: a new link to the address recorded now, a new expiry.
            invitation ??= await db.GuardianInvitations.SingleOrDefaultAsync(item => item.GuardianContactId == guardianId
                && item.Status == InvitationStatus.Pending, ct);
            string code;
            if (invitation is null)
            {
                (invitation, code) = GuardianInvitation.Create(request.Id, workspaceId, guardianId, guardian.Email, userId, now);
                db.GuardianInvitations.Add(invitation);
            }
            else code = invitation.Renew(guardian.Email, now);

            await publisher.Publish(InvitationEmail(emailOptions, workspace.Name, guardian.Email, code), ct);
            db.AuditEntries.Add(WorkspaceAuditEntry.Create(workspaceId, userId, guardianId, "GuardianInvitation.Sent"));
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return Results.Conflict(new { code = "Invitation.RequestConflict" });
            }
            return Results.Ok(View(invitation, now));
        });

        api.MapPost("/workspaces/{workspaceId:guid}/guardians/{guardianId:guid}/invitation/cancel", async (Guid workspaceId, Guid guardianId,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            if (!await IsOwnerAsync(db, workspaceId, userId, ct)) return Results.NotFound();
            var invitation = await db.GuardianInvitations.SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId
                && item.GuardianContactId == guardianId && item.Status == InvitationStatus.Pending, ct);
            if (invitation is null) return Results.NoContent();
            invitation.Cancel();
            db.AuditEntries.Add(WorkspaceAuditEntry.Create(workspaceId, userId, guardianId, "GuardianInvitation.Cancelled"));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // The owner removes the guardian's account from the contact: the guardian loses access at once.
        api.MapDelete("/workspaces/{workspaceId:guid}/guardians/{guardianId:guid}/account", async (Guid workspaceId, Guid guardianId,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            if (!await IsOwnerAsync(db, workspaceId, userId, ct)) return Results.NotFound();
            var guardian = await db.Guardians.SingleOrDefaultAsync(item => item.Id == guardianId && item.WorkspaceId == workspaceId, ct);
            if (guardian is null) return Results.NotFound();
            if (guardian.UnlinkAccount())
            {
                db.AuditEntries.Add(WorkspaceAuditEntry.Create(workspaceId, userId, guardianId, "GuardianAccount.Unlinked"));
                await db.SaveChangesAsync(ct);
            }
            return Results.NoContent();
        });

        // The guardian, signed in with the invited address, links their account.
        api.MapPost("/me/guardian-invitations/{code}/accept", async (string code, ClaimsPrincipal user, CourseManagementDbContext db,
            CancellationToken ct) =>
        {
            if (!GuardianInvitation.IsWellFormedCode(code)) return Results.NotFound();
            var hash = GuardianInvitation.HashCode(code);
            var invitation = await db.GuardianInvitations.SingleOrDefaultAsync(item => item.CodeHash == hash, ct);
            if (invitation is null) return Results.NotFound();
            var userId = UserId(user);
            var now = DateTimeOffset.UtcNow;
            if (invitation.Status == InvitationStatus.Accepted)
                return invitation.AcceptedUserId == userId ? Results.Ok(new { invitation.WorkspaceId }) : Results.Conflict(new { code = "Invitation.NotAvailable" });
            if (!invitation.IsOpen(now)) return Results.Conflict(new { code = "Invitation.NotAvailable" });
            var email = (user.FindFirstValue("email") ?? user.FindFirstValue(ClaimTypes.Email))?.Trim().ToLowerInvariant();
            if (email != invitation.Email) return Results.Conflict(new { code = "Invitation.OtherEmail" });
            var guardian = await db.Guardians.SingleOrDefaultAsync(item => item.Id == invitation.GuardianContactId
                && item.WorkspaceId == invitation.WorkspaceId, ct);
            // The address was changed after the invitation went out: the old link no longer opens the contact.
            if (guardian is null || guardian.Email != invitation.Email) return Results.Conflict(new { code = "Invitation.NotAvailable" });
            if (guardian.UserId is { } linked && linked != userId) return Results.Conflict(new { code = "Guardian.AlreadyLinked" });

            guardian.LinkAccount(userId, now);
            invitation.Accept(userId, now);
            db.AuditEntries.Add(WorkspaceAuditEntry.Create(invitation.WorkspaceId, userId, guardian.Id, "GuardianInvitation.Accepted"));
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Results.Conflict(new { code = "Invitation.NotAvailable" });
            }
            return Results.Ok(new { invitation.WorkspaceId });
        });

        // The guardian's children: active students linked to a contact that carries this account.
        api.MapGet("/me/guardian/children", async (ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
            Results.Ok(await ChildrenAsync(db, UserId(user), ct)));

        // What the invitation page shows before sign-in: which institution, to which address, until when.
        app.MapGet("/api/course-management/public/guardian-invitations/{code}", async (string code, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (!GuardianInvitation.IsWellFormedCode(code)) return Results.NotFound();
            var hash = GuardianInvitation.HashCode(code);
            var row = await (from invitation in db.GuardianInvitations.AsNoTracking()
                join workspace in db.Workspaces.AsNoTracking() on invitation.WorkspaceId equals workspace.Id
                join guardian in db.Guardians.AsNoTracking() on invitation.GuardianContactId equals guardian.Id
                where invitation.CodeHash == hash
                select new { invitation.Email, invitation.Status, invitation.ExpiresAt, workspace.Name, GuardianEmail = guardian.Email })
                .SingleOrDefaultAsync(ct);
            if (row is null) return Results.NotFound();
            var status = row.Status == InvitationStatus.Pending && row.GuardianEmail != row.Email ? "Cancelled"
                : row.Status == InvitationStatus.Pending && row.ExpiresAt <= DateTimeOffset.UtcNow ? "Expired" : row.Status.ToString();
            return Results.Ok(new { workspaceName = row.Name, email = row.Email, status, expiresAt = row.ExpiresAt });
        }).AllowAnonymous();
    }

    /// <summary>Active students linked to an active guardian contact of this account, in every workspace.</summary>
    public static async Task<GuardianChildView[]> ChildrenAsync(CourseManagementDbContext db, Guid userId, CancellationToken ct) =>
        (await (from guardian in db.Guardians.AsNoTracking()
            join link in db.StudentGuardianLinks.AsNoTracking() on guardian.Id equals link.GuardianContactId
            join student in db.Students.AsNoTracking() on link.StudentId equals student.Id
            join workspace in db.Workspaces.AsNoTracking() on student.WorkspaceId equals workspace.Id
            where guardian.UserId == userId && link.IsActive && student.IsActive
                && link.WorkspaceId == guardian.WorkspaceId && student.WorkspaceId == guardian.WorkspaceId
            orderby workspace.Name, student.DisplayName
            select new { student.Id, student.DisplayName, workspace.Name, WorkspaceId = workspace.Id, link.Relationship, link.IsPayer })
            .Take(100).ToListAsync(ct))
        .GroupBy(row => row.Id)
        .Select(group => new { Row = group.First(), IsPayer = group.Any(row => row.IsPayer) })
        .Select(item => new GuardianChildView(item.Row.Id, item.Row.DisplayName, item.Row.WorkspaceId, item.Row.Name, item.Row.Relationship.ToString(),
            item.IsPayer))
        .ToArray();

    /// <summary>The account state the panel shows beside a guardian: linked, invited (until when) or nothing yet.</summary>
    public static string AccountState(GuardianContact guardian, GuardianInvitation? pending, DateTimeOffset now) =>
        guardian.UserId is not null ? "Linked"
        : pending is null ? "None"
        : pending.Email != guardian.Email || pending.ExpiresAt <= now ? "Expired" : "Invited";

    public static CourseManagementOwnerEmailRequestedV1 InvitationEmail(CourseEmailOptions options, string workspaceName, string email, string code) => new(
        Guid.NewGuid(), email, $"{workspaceName} sizi veli olarak maxkampüs'e davet etti", "Veli davetiniz var",
        [
            $"{workspaceName}, çocuğunuzla ilgili bilgileri maxkampüs üzerinden sizinle paylaşmak için sizi veli olarak davet etti.",
            "Daveti açın; hesabınız yoksa bu e-posta adresiyle birkaç adımda açabilirsiniz. Davet 7 gün geçerlidir.",
            "Bu daveti beklemiyorsanız e-postayı yok sayabilirsiniz; hesabınız açılmaz."
        ],
        $"{options.PublicBaseUrl.TrimEnd('/')}/veli-davet/{code}", "Daveti aç");

    private static GuardianInvitationView View(GuardianInvitation invitation, DateTimeOffset now) => new(invitation.Id, invitation.Email,
        invitation.Status == InvitationStatus.Pending && invitation.ExpiresAt <= now ? "Expired" : invitation.Status.ToString(),
        invitation.CreatedAt, invitation.ExpiresAt, invitation.AcceptedAt);

    private static Task<bool> HasActiveChildAsync(CourseManagementDbContext db, Guid workspaceId, Guid guardianId, CancellationToken ct) =>
        db.StudentGuardianLinks.AnyAsync(link => link.WorkspaceId == workspaceId && link.GuardianContactId == guardianId && link.IsActive
            && db.Students.Any(student => student.Id == link.StudentId && student.WorkspaceId == workspaceId && student.IsActive), ct);

    private static Task<bool> IsOwnerAsync(CourseManagementDbContext db, Guid workspaceId, Guid userId, CancellationToken ct) =>
        db.Workspaces.AnyAsync(workspace => workspace.Id == workspaceId && workspace.OwnerUserId == userId, ct);

    private static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);
}
