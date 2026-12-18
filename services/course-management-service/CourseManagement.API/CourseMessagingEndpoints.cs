using System.Security.Claims;
using CourseManagement.Application.CourseAssignments;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using EduPlatform.Shared.Contracts.Events.CourseManagement;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

public sealed record StartConversationRequest(Guid Id, Guid MessageId, Guid StudentId, Guid GuardianId, CourseConversationKind Kind, string? Body);
public sealed record GuardianStartConversationRequest(Guid Id, Guid MessageId, Guid StudentId, CourseConversationKind Kind, Guid? TeacherUserId,
    string? Body);
public sealed record SendMessageRequest(Guid Id, string? Body);
public sealed record ReviewConversationRequest(string? Reason);

public sealed record ConversationView(Guid Id, string Kind, Guid WorkspaceId, string WorkspaceName, Guid StudentId, string StudentName,
    Guid GuardianId, string GuardianName, Guid? TeacherUserId, string? TeacherName, DateTimeOffset LastMessageAt, int MessageCount,
    bool Unread, bool ReviewOnly, DateTimeOffset? LastReviewedAt);
public sealed record MessageAttachmentView(Guid Id, string FileName, string ContentType, long SizeBytes);
public sealed record MessageView(Guid Id, string Side, string SenderName, bool Mine, string Body, DateTimeOffset SentAt,
    MessageAttachmentView? Attachment = null);
public sealed record ConversationReviewView(DateTimeOffset AccessedAt, string ViewerName, string? Reason);
public sealed record ConversationDetailView(ConversationView Conversation, IReadOnlyList<MessageView> Messages,
    IReadOnlyList<ConversationReviewView> Reviews, DateTimeOffset? OtherSideReadAt, bool CanWrite);
public sealed record MessageTargetView(string Kind, Guid? TeacherUserId, string Name);
public sealed record StaffMessageTargetView(Guid GuardianId, string Name, string Relationship, bool HasAccount, bool AsTeacher, bool AsInstitution);

/// <summary>
/// Conversations between a teacher or the institution and a guardian about one student (veli planı Aşama 5, 18.12.2026).
/// A teacher writes with the guardians of their own students (K6); the owner shares the institution's inbox and may read a
/// teacher's conversation with a written reason, which both sides then see. A guardian without an account cannot be written to.
/// </summary>
public static class CourseMessagingEndpoints
{
    public const int PageSize = 100;
    public const int MessagePageSize = 200;
    /// <summary>Messages one account may send in an hour, across all conversations.</summary>
    public const int MessagesPerHour = 60;

    public static void MapCourseMessagingEndpoints(this RouteGroupBuilder api)
    {
        // ---- Staff (teacher or owner) ----
        api.MapGet("/workspaces/{workspaceId:guid}/conversations", async (Guid workspaceId, ClaimsPrincipal user, CourseManagementDbContext db,
            CancellationToken ct) =>
        {
            var actor = await CourseAnnouncementEndpoints.ActorAsync(db, workspaceId, user, ct);
            if (actor is null) return Results.NotFound();
            var query = db.Conversations.AsNoTracking().Where(item => item.WorkspaceId == workspaceId);
            // The owner sees the institution's inbox and which teacher conversations exist (not their text); a teacher their own.
            query = actor.Value.IsOwner ? query : query.Where(item => item.TeacherUserId == actor.Value.UserId);
            var page = await query.OrderByDescending(item => item.LastMessageAt).ThenBy(item => item.Id).Take(PageSize).ToListAsync(ct);
            return Results.Ok(await ViewsAsync(db, page, CourseMessageSide.Staff, actor.Value.UserId, ct));
        });

        api.MapPost("/workspaces/{workspaceId:guid}/conversations", async (Guid workspaceId, StartConversationRequest request, ClaimsPrincipal user,
            CourseManagementDbContext db, IPublishEndpoint publisher, CourseEmailOptions emailOptions, CancellationToken ct) =>
        {
            var actor = await CourseAnnouncementEndpoints.ActorAsync(db, workspaceId, user, ct);
            if (actor is null) return Results.NotFound();
            if (request.Id == Guid.Empty || request.MessageId == Guid.Empty || !Enum.IsDefined(request.Kind))
                return Results.BadRequest(new { code = "Message.InvalidInput" });
            if (CourseMessage.CleanBody(request.Body) is null) return Results.BadRequest(new { code = "Message.InvalidBody" });
            var link = await db.StudentGuardianLinks.AsNoTracking().AnyAsync(item => item.WorkspaceId == workspaceId && item.StudentId == request.StudentId
                && item.GuardianContactId == request.GuardianId && item.IsActive, ct);
            var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(item => item.Id == request.StudentId && item.WorkspaceId == workspaceId
                && item.IsActive, ct);
            if (!link || student is null) return Results.NotFound();
            Guid? teacher = null;
            if (request.Kind == CourseConversationKind.InstitutionGuardian)
            {
                if (!actor.Value.IsOwner) return Results.NotFound();
            }
            else
            {
                if (!await TeachesAsync(db, workspaceId, actor.Value.UserId, student, ct)) return Results.NotFound();
                teacher = actor.Value.UserId;
            }
            var guardian = await db.Guardians.AsNoTracking().SingleAsync(item => item.Id == request.GuardianId, ct);
            if (guardian.UserId is null) return Results.Conflict(new { code = "Message.GuardianNoAccount" });

            var conversation = await db.Conversations.SingleOrDefaultAsync(item => item.Kind == request.Kind && item.StudentId == student.Id
                && item.GuardianContactId == guardian.Id && item.TeacherUserId == teacher, ct);
            var now = DateTimeOffset.UtcNow;
            if (conversation is null)
            {
                conversation = CourseConversation.Create(request.Id, workspaceId, request.Kind, student.Id, guardian.Id, teacher, now);
                db.Conversations.Add(conversation);
            }
            var problem = await SendAsync(db, publisher, emailOptions, conversation, CourseMessageSide.Staff, actor.Value.UserId,
                request.MessageId, request.Body, now, ct);
            return problem ?? Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Staff, actor.Value.UserId, true, ct));
        });

        // The guardians of a student the actor may write to: as their teacher, and (the owner) as the institution.
        api.MapGet("/workspaces/{workspaceId:guid}/students/{studentId:guid}/message-targets", async (Guid workspaceId, Guid studentId,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var actor = await CourseAnnouncementEndpoints.ActorAsync(db, workspaceId, user, ct);
            if (actor is null) return Results.NotFound();
            var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(item => item.Id == studentId && item.WorkspaceId == workspaceId
                && item.IsActive, ct);
            if (student is null) return Results.NotFound();
            var asTeacher = await TeachesAsync(db, workspaceId, actor.Value.UserId, student, ct);
            if (!asTeacher && !actor.Value.IsOwner) return Results.NotFound();
            var guardians = await (from link in db.StudentGuardianLinks.AsNoTracking()
                join guardian in db.Guardians.AsNoTracking() on link.GuardianContactId equals guardian.Id
                where link.WorkspaceId == workspaceId && link.StudentId == studentId && link.IsActive
                orderby guardian.DisplayName
                select new { guardian.Id, guardian.DisplayName, link.Relationship, guardian.UserId }).ToListAsync(ct);
            return Results.Ok(guardians.Select(item => new StaffMessageTargetView(item.Id, item.DisplayName, item.Relationship.ToString(),
                item.UserId is not null, asTeacher, actor.Value.IsOwner)));
        });

        api.MapGet("/workspaces/{workspaceId:guid}/conversations/{conversationId:guid}", async (Guid workspaceId, Guid conversationId,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var access = await StaffAccessAsync(db, workspaceId, conversationId, user, ct);
            if (access is null) return Results.NotFound();
            var (conversation, actor, canWrite) = access.Value;
            conversation.MarkRead(CourseMessageSide.Staff, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Staff, actor, canWrite, ct));
        });

        api.MapPost("/workspaces/{workspaceId:guid}/conversations/{conversationId:guid}/messages", async (Guid workspaceId, Guid conversationId,
            SendMessageRequest request, ClaimsPrincipal user, CourseManagementDbContext db, IPublishEndpoint publisher,
            CourseEmailOptions emailOptions, CancellationToken ct) =>
        {
            var access = await StaffAccessAsync(db, workspaceId, conversationId, user, ct);
            if (access is null) return Results.NotFound();
            var (conversation, actor, canWrite) = access.Value;
            if (!canWrite) return Results.Conflict(new { code = "Message.CannotWrite" });
            var guardian = await db.Guardians.AsNoTracking().SingleAsync(item => item.Id == conversation.GuardianContactId, ct);
            if (guardian.UserId is null) return Results.Conflict(new { code = "Message.GuardianNoAccount" });
            var problem = await SendAsync(db, publisher, emailOptions, conversation, CourseMessageSide.Staff, actor, request.Id, request.Body,
                DateTimeOffset.UtcNow, ct);
            return problem ?? Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Staff, actor, true, ct));
        });

        // Veli planı Aşama 6: one PDF or picture per message, scanned like homework files; only with the scanner switched on.
        api.MapPost("/workspaces/{workspaceId:guid}/conversations/{conversationId:guid}/files", async (Guid workspaceId, Guid conversationId,
            Guid id, string fileName, HttpRequest request, ClaimsPrincipal user, CourseManagementDbContext db, IPublishEndpoint publisher,
            CourseEmailOptions emailOptions, ICourseAssignmentAttachmentStorage storage, ICourseAssignmentAttachmentScanner scanner,
            CourseAssignmentAttachmentCleanupQueue cleanupQueue, CancellationToken ct) =>
        {
            var access = await StaffAccessAsync(db, workspaceId, conversationId, user, ct);
            if (access is null) return Results.NotFound();
            var (conversation, actor, canWrite) = access.Value;
            if (!canWrite) return Results.Conflict(new { code = "Message.CannotWrite" });
            var guardian = await db.Guardians.AsNoTracking().SingleAsync(item => item.Id == conversation.GuardianContactId, ct);
            if (guardian.UserId is null) return Results.Conflict(new { code = "Message.GuardianNoAccount" });
            var upload = FileUpload.From(request, fileName, storage, scanner, cleanupQueue, out var invalid);
            if (upload is null) return invalid!;
            var problem = await SendAsync(db, publisher, emailOptions, conversation, CourseMessageSide.Staff, actor, id, null,
                DateTimeOffset.UtcNow, ct, upload);
            return problem ?? Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Staff, actor, true, ct));
        });

        api.MapGet("/workspaces/{workspaceId:guid}/conversations/{conversationId:guid}/files/{attachmentId:guid}", async (Guid workspaceId,
            Guid conversationId, Guid attachmentId, ClaimsPrincipal user, CourseManagementDbContext db, ICourseAssignmentAttachmentStorage storage,
            CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            var access = await StaffAccessAsync(db, workspaceId, conversationId, user, ct);
            // The owner opens a teacher's file only if it was there when they last reviewed the conversation (with a reason).
            if (access is null)
            {
                var sentAt = await db.MessageAttachments.AsNoTracking().Where(item => item.Id == attachmentId && item.ConversationId == conversationId
                    && item.WorkspaceId == workspaceId).Select(item => (DateTimeOffset?)item.CreatedAt).SingleOrDefaultAsync(ct);
                if (sentAt is null || !await db.Workspaces.AnyAsync(item => item.Id == workspaceId && item.OwnerUserId == userId, ct)
                    || !await db.ConversationAccesses.AnyAsync(item => item.ConversationId == conversationId && item.ViewerUserId == userId
                        && item.WorkspaceId == workspaceId && item.AccessedAt >= sentAt, ct))
                    return Results.NotFound();
            }
            return await FileAsync(db, storage, workspaceId, conversationId, attachmentId, ct);
        });

        // The owner reads a teacher's conversation with a reason; every reading is recorded and shown to both sides.
        api.MapPost("/workspaces/{workspaceId:guid}/conversations/{conversationId:guid}/review", async (Guid workspaceId, Guid conversationId,
            ReviewConversationRequest request, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            if (!await db.Workspaces.AnyAsync(item => item.Id == workspaceId && item.OwnerUserId == userId, ct)) return Results.NotFound();
            var conversation = await db.Conversations.AsNoTracking().SingleOrDefaultAsync(item => item.Id == conversationId
                && item.WorkspaceId == workspaceId && item.Kind == CourseConversationKind.TeacherGuardian, ct);
            if (conversation is null) return Results.NotFound();
            if (CourseConversationAccess.CleanReason(request.Reason) is null) return Results.BadRequest(new { code = "Message.InvalidReason" });
            db.ConversationAccesses.Add(CourseConversationAccess.Create(Guid.NewGuid(), conversation, userId, request.Reason, DateTimeOffset.UtcNow));
            AssignmentEndpoints.AddAudit(db, workspaceId, userId, conversation.Id, "Conversation.Reviewed");
            await db.SaveChangesAsync(ct);
            return Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Staff, userId, conversation.TeacherUserId == userId, ct));
        });

        // ---- Guardian ----
        api.MapGet("/me/guardian/conversations", async (ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            var mine = await GuardianConversationsQuery(db, userId).OrderByDescending(item => item.LastMessageAt).ThenBy(item => item.Id)
                .Take(PageSize).ToListAsync(ct);
            return Results.Ok(await ViewsAsync(db, mine, CourseMessageSide.Guardian, userId, ct));
        });

        api.MapGet("/me/guardian/children/{studentId:guid}/message-targets", async (Guid studentId, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var child = await GuardianPanelEndpoints.ChildAsync(db, AssignmentEndpoints.UserId(user), studentId, ct);
            if (child is null) return Results.NotFound();
            return Results.Ok(await TargetsAsync(db, child, ct));
        });

        api.MapPost("/me/guardian/conversations", async (GuardianStartConversationRequest request, ClaimsPrincipal user,
            CourseManagementDbContext db, IPublishEndpoint publisher, CourseEmailOptions emailOptions, CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            if (request.Id == Guid.Empty || request.MessageId == Guid.Empty || !Enum.IsDefined(request.Kind)
                || request.Kind == CourseConversationKind.TeacherGuardian && request.TeacherUserId is null
                || request.Kind == CourseConversationKind.InstitutionGuardian && request.TeacherUserId is not null)
                return Results.BadRequest(new { code = "Message.InvalidInput" });
            if (CourseMessage.CleanBody(request.Body) is null) return Results.BadRequest(new { code = "Message.InvalidBody" });
            var child = await GuardianPanelEndpoints.ChildAsync(db, userId, request.StudentId, ct);
            if (child is null) return Results.NotFound();
            if (request.Kind == CourseConversationKind.TeacherGuardian
                && !(await TargetsAsync(db, child, ct)).Any(target => target.TeacherUserId == request.TeacherUserId))
                return Results.NotFound();
            // Siblings recorded twice: the oldest record linked to this account and child carries the conversation.
            var guardianId = await (from guardian in db.Guardians.AsNoTracking()
                join link in db.StudentGuardianLinks.AsNoTracking() on guardian.Id equals link.GuardianContactId
                where guardian.UserId == userId && link.StudentId == child.StudentId && link.IsActive && guardian.WorkspaceId == child.WorkspaceId
                orderby guardian.CreatedAt, guardian.Id
                select guardian.Id).FirstAsync(ct);
            var conversation = await db.Conversations.SingleOrDefaultAsync(item => item.Kind == request.Kind && item.StudentId == child.StudentId
                && item.GuardianContactId == guardianId && item.TeacherUserId == request.TeacherUserId, ct);
            var now = DateTimeOffset.UtcNow;
            if (conversation is null)
            {
                conversation = CourseConversation.Create(request.Id, child.WorkspaceId, request.Kind, child.StudentId, guardianId,
                    request.TeacherUserId, now);
                db.Conversations.Add(conversation);
            }
            var problem = await SendAsync(db, publisher, emailOptions, conversation, CourseMessageSide.Guardian, userId, request.MessageId,
                request.Body, now, ct);
            return problem ?? Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Guardian, userId, true, ct));
        });

        api.MapGet("/me/guardian/conversations/{conversationId:guid}", async (Guid conversationId, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            var conversation = await GuardianConversationsQuery(db, userId, tracking: true).SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null) return Results.NotFound();
            conversation.MarkRead(CourseMessageSide.Guardian, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Guardian, userId, true, ct));
        });

        api.MapPost("/me/guardian/conversations/{conversationId:guid}/messages", async (Guid conversationId, SendMessageRequest request,
            ClaimsPrincipal user, CourseManagementDbContext db, IPublishEndpoint publisher, CourseEmailOptions emailOptions, CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            var conversation = await GuardianConversationsQuery(db, userId, tracking: true).SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null) return Results.NotFound();
            var problem = await SendAsync(db, publisher, emailOptions, conversation, CourseMessageSide.Guardian, userId, request.Id, request.Body,
                DateTimeOffset.UtcNow, ct);
            return problem ?? Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Guardian, userId, true, ct));
        });

        api.MapPost("/me/guardian/conversations/{conversationId:guid}/files", async (Guid conversationId, Guid id, string fileName,
            HttpRequest request, ClaimsPrincipal user, CourseManagementDbContext db, IPublishEndpoint publisher, CourseEmailOptions emailOptions,
            ICourseAssignmentAttachmentStorage storage, ICourseAssignmentAttachmentScanner scanner, CourseAssignmentAttachmentCleanupQueue cleanupQueue,
            CancellationToken ct) =>
        {
            var userId = AssignmentEndpoints.UserId(user);
            var conversation = await GuardianConversationsQuery(db, userId, tracking: true).SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null) return Results.NotFound();
            var upload = FileUpload.From(request, fileName, storage, scanner, cleanupQueue, out var invalid);
            if (upload is null) return invalid!;
            var problem = await SendAsync(db, publisher, emailOptions, conversation, CourseMessageSide.Guardian, userId, id, null,
                DateTimeOffset.UtcNow, ct, upload);
            return problem ?? Results.Ok(await DetailAsync(db, conversation, CourseMessageSide.Guardian, userId, true, ct));
        });

        api.MapGet("/me/guardian/conversations/{conversationId:guid}/files/{attachmentId:guid}", async (Guid conversationId, Guid attachmentId,
            ClaimsPrincipal user, CourseManagementDbContext db, ICourseAssignmentAttachmentStorage storage, CancellationToken ct) =>
        {
            var conversation = await GuardianConversationsQuery(db, AssignmentEndpoints.UserId(user)).SingleOrDefaultAsync(item => item.Id == conversationId, ct);
            if (conversation is null) return Results.NotFound();
            return await FileAsync(db, storage, conversation.WorkspaceId, conversation.Id, attachmentId, ct);
        });
    }

    /// <summary>A file a message carries: the request body, checked for kind and size before it is stored.</summary>
    internal sealed record FileUpload(HttpRequest Request, string FileName, string ContentType, ICourseAssignmentAttachmentStorage Storage,
        ICourseAssignmentAttachmentScanner Scanner, CourseAssignmentAttachmentCleanupQueue CleanupQueue)
    {
        public static FileUpload? From(HttpRequest request, string? fileName, ICourseAssignmentAttachmentStorage storage,
            ICourseAssignmentAttachmentScanner scanner, CourseAssignmentAttachmentCleanupQueue cleanupQueue, out IResult? problem)
        {
            problem = null;
            var name = Path.GetFileName((fileName ?? string.Empty).Replace('\\', '/').Trim());
            var contentType = name.Length is 0 or > CourseMessageAttachment.MaxFileNameLength ? null : CourseAssignmentAttachmentPolicy.ContentTypeForFileName(name);
            var requestContentType = request.ContentType?.Split(';', 2)[0].Trim().ToLowerInvariant();
            if (contentType is null || !string.Equals(contentType, requestContentType, StringComparison.Ordinal))
                problem = Results.BadRequest(new { code = "Message.UnsupportedFile" });
            else if (request.ContentLength > CourseAssignmentAttachmentPolicy.MaxFileSizeBytes)
                problem = Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            return problem is null ? new FileUpload(request, name, contentType!, storage, scanner, cleanupQueue) : null;
        }
    }

    private static async Task<IResult> FileAsync(CourseManagementDbContext db, ICourseAssignmentAttachmentStorage storage, Guid workspaceId,
        Guid conversationId, Guid attachmentId, CancellationToken ct)
    {
        var attachment = await db.MessageAttachments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == attachmentId
            && item.ConversationId == conversationId && item.WorkspaceId == workspaceId, ct);
        if (attachment is null) return Results.NotFound();
        try { return Results.File(await storage.OpenReadAsync(attachment.StorageKey, ct), attachment.ContentType, attachment.FileName); }
        catch (FileNotFoundException) { return Results.NotFound(); }
    }

    /// <summary>Whether the user teaches the student: their one-to-one teacher or the teacher of a group the student is active in.</summary>
    public static async Task<bool> TeachesAsync(CourseManagementDbContext db, Guid workspaceId, Guid userId, StudentRecord student, CancellationToken ct) =>
        student.OneToOneTeacherUserId == userId
        || await db.Enrollments.AsNoTracking().AnyAsync(item => item.WorkspaceId == workspaceId && item.StudentId == student.Id
            && item.Status == EnrollmentStatus.Active && db.Groups.Any(group => group.Id == item.GroupId && group.TeacherUserId == userId), ct);

    /// <summary>
    /// The guardian's conversations: their account stands behind the guardian record now, the record is still linked to the
    /// student and the student is active. Removing any of these ends the access.
    /// </summary>
    public static IQueryable<CourseConversation> GuardianConversationsQuery(CourseManagementDbContext db, Guid userId, bool tracking = false)
    {
        var conversations = tracking ? db.Conversations : db.Conversations.AsNoTracking();
        return conversations.Where(conversation =>
            db.Guardians.Any(guardian => guardian.Id == conversation.GuardianContactId && guardian.UserId == userId)
            && db.StudentGuardianLinks.Any(link => link.GuardianContactId == conversation.GuardianContactId
                && link.StudentId == conversation.StudentId && link.IsActive)
            && db.Students.Any(student => student.Id == conversation.StudentId && student.IsActive));
    }

    /// <summary>Who a guardian may write to about a child: the institution, and the child's teachers (groups and one-to-one).</summary>
    public static async Task<IReadOnlyList<MessageTargetView>> TargetsAsync(CourseManagementDbContext db, GuardianChildView child, CancellationToken ct)
    {
        var student = await db.Students.AsNoTracking().SingleAsync(item => item.Id == child.StudentId, ct);
        var groupTeachers = await (from enrollment in db.Enrollments.AsNoTracking()
            join courseGroup in db.Groups.AsNoTracking() on enrollment.GroupId equals courseGroup.Id
            where enrollment.StudentId == child.StudentId && enrollment.WorkspaceId == child.WorkspaceId
                && enrollment.Status == EnrollmentStatus.Active && courseGroup.ArchivedAt == null
            select courseGroup.TeacherUserId).Distinct().ToListAsync(ct);
        var teacherIds = groupTeachers.Concat(student.OneToOneTeacherUserId is { } solo ? [solo] : []).Distinct().ToArray();
        // Only people still working in the institution: an active teacher, or the owner who teaches.
        var ownerId = await db.Workspaces.AsNoTracking().Where(item => item.Id == child.WorkspaceId).Select(item => item.OwnerUserId).SingleAsync(ct);
        var active = await db.Memberships.AsNoTracking().Where(member => member.WorkspaceId == child.WorkspaceId && member.IsActive
            && teacherIds.Contains(member.UserId)).Select(member => member.UserId).ToListAsync(ct);
        var names = await NamesAsync(db, teacherIds, ct);
        var teachers = teacherIds.Where(id => id == ownerId || active.Contains(id))
            .Select(id => new MessageTargetView("TeacherGuardian", id, names.GetValueOrDefault(id) ?? "Öğretmen"))
            .OrderBy(target => target.Name, StringComparer.Create(new System.Globalization.CultureInfo("tr-TR"), false));
        return [new MessageTargetView("InstitutionGuardian", null, child.WorkspaceName), .. teachers];
    }

    private static async Task<(CourseConversation Conversation, Guid Actor, bool CanWrite)?> StaffAccessAsync(CourseManagementDbContext db,
        Guid workspaceId, Guid conversationId, ClaimsPrincipal user, CancellationToken ct)
    {
        var actor = await CourseAnnouncementEndpoints.ActorAsync(db, workspaceId, user, ct);
        if (actor is null) return null;
        var conversation = await db.Conversations.SingleOrDefaultAsync(item => item.Id == conversationId && item.WorkspaceId == workspaceId, ct);
        if (conversation is null) return null;
        if (conversation.Kind == CourseConversationKind.InstitutionGuardian)
            return actor.Value.IsOwner ? (conversation, actor.Value.UserId, true) : null;
        // A teacher conversation is the teacher's; the owner reads it only through a review.
        if (conversation.TeacherUserId != actor.Value.UserId) return null;
        var student = await db.Students.AsNoTracking().SingleAsync(item => item.Id == conversation.StudentId, ct);
        var canWrite = student.IsActive && await TeachesAsync(db, workspaceId, actor.Value.UserId, student, ct);
        return (conversation, actor.Value.UserId, canWrite);
    }

    /// <summary>Adds one message and notifies the other side; null on success, otherwise the answer to return.</summary>
    private static async Task<IResult?> SendAsync(CourseManagementDbContext db, IPublishEndpoint publisher, CourseEmailOptions emailOptions,
        CourseConversation conversation, CourseMessageSide side, Guid senderUserId, Guid messageId, string? body, DateTimeOffset now,
        CancellationToken ct, FileUpload? upload = null)
    {
        if (messageId == Guid.Empty) return Results.BadRequest(new { code = "Message.InvalidInput" });
        if (upload is null && CourseMessage.CleanBody(body) is null) return Results.BadRequest(new { code = "Message.InvalidBody" });
        if (await db.Messages.AnyAsync(item => item.Id == messageId, ct)) return Results.Conflict(new { code = "Message.RequestConflict" });
        var hourAgo = now.AddHours(-1);
        if (await db.Messages.CountAsync(item => item.SenderUserId == senderUserId && item.SentAt >= hourAgo, ct) >= MessagesPerHour)
            return Results.Json(new { code = "Message.RateLimited" }, statusCode: StatusCodes.Status429TooManyRequests);

        var otherSide = side == CourseMessageSide.Staff ? CourseMessageSide.Guardian : CourseMessageSide.Staff;
        // Only the first unread message sends an e-mail; the rest wait until the other side opens the conversation.
        var otherSideWasUpToDate = conversation.IsReadBy(otherSide);
        var message = CourseMessage.Create(messageId, conversation, side, senderUserId, body, now, withAttachment: upload is not null);
        string? storageKey = null;
        try
        {
        if (upload is not null)
        {
            var attachmentId = Guid.NewGuid();
            storageKey = CourseMessageAttachment.KeyFor(conversation.WorkspaceId, conversation.Id, attachmentId);
            var (stored, error) = await AssignmentAttachmentEndpoints.StoreAndScanAsync(upload.Storage, upload.Scanner, upload.CleanupQueue,
                storageKey, upload.Request.Body, upload.ContentType, ct);
            if (error is not null) return error;
            db.MessageAttachments.Add(CourseMessageAttachment.Create(attachmentId, message, upload.FileName, upload.ContentType, stored!.SizeBytes,
                stored.Sha256, storageKey, now));
        }
        db.Messages.Add(message);
        conversation.Record(message);

        var recipients = await RecipientsAsync(db, conversation, otherSide, ct);
        if (recipients.Count > 0)
        {
            await publisher.Publish(new CourseManagementMessageReceivedV1(message.Id, conversation.WorkspaceId, conversation.Id, recipients), ct);
            if (otherSideWasUpToDate)
            {
                var workspaceName = await db.Workspaces.AsNoTracking().Where(item => item.Id == conversation.WorkspaceId)
                    .Select(item => item.Name).SingleAsync(ct);
                foreach (var recipient in recipients)
                    await publisher.Publish(NewMessageEmail(emailOptions, workspaceName, otherSide, recipient), ct);
            }
        }
        await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            if (storageKey is not null) await upload!.CleanupQueue.DeleteOrQueueAsync(upload.Storage, storageKey);
            return Results.Conflict(new { code = "Message.RequestConflict" });
        }
        catch when (storageKey is not null)
        {
            await upload!.CleanupQueue.DeleteOrQueueAsync(upload.Storage, storageKey);
            throw;
        }
        return null;
    }

    /// <summary>The accounts on the given side: the guardian linked now, the teacher, or every owner of the institution.</summary>
    private static async Task<IReadOnlyList<Guid>> RecipientsAsync(CourseManagementDbContext db, CourseConversation conversation,
        CourseMessageSide side, CancellationToken ct)
    {
        if (side == CourseMessageSide.Guardian)
        {
            var guardianUser = await db.Guardians.AsNoTracking().Where(item => item.Id == conversation.GuardianContactId)
                .Select(item => item.UserId).SingleAsync(ct);
            return guardianUser is { } id ? [id] : [];
        }
        if (conversation.TeacherUserId is { } teacher) return [teacher];
        var owner = await db.Workspaces.AsNoTracking().Where(item => item.Id == conversation.WorkspaceId).Select(item => item.OwnerUserId).SingleAsync(ct);
        var owners = await db.Memberships.AsNoTracking().Where(member => member.WorkspaceId == conversation.WorkspaceId && member.IsActive
            && member.Role == WorkspaceRole.Owner).Select(member => member.UserId).ToListAsync(ct);
        return owners.Append(owner).Distinct().ToArray();
    }

    /// <summary>"Yeni mesajınız var": no text of the message, only where to read it.</summary>
    public static CourseManagementOwnerEmailRequestedV1 NewMessageEmail(CourseEmailOptions options, string workspaceName, CourseMessageSide recipientSide,
        Guid recipientUserId)
    {
        var baseUrl = options.PublicBaseUrl.TrimEnd('/');
        var (url, place) = recipientSide == CourseMessageSide.Guardian
            ? ($"{baseUrl}/veli?sekme=mesajlar", "veli panelinizde")
            : ($"{baseUrl}/panel", "maxkampüs panelinde Mesajlar bölümünde");
        return new CourseManagementOwnerEmailRequestedV1(Guid.NewGuid(), string.Empty, $"{workspaceName}: yeni mesajınız var", "Yeni mesajınız var",
            [
                $"{workspaceName} üzerinden size yeni bir mesaj gönderildi.",
                $"Mesajı {place} okuyabilir ve yanıtlayabilirsiniz. Güvenliğiniz için mesajın kendisi e-postada yer almaz."
            ],
            url, "Mesajı oku", recipientUserId, PreferenceCategory: "CourseMessages");
    }

    private static async Task<IReadOnlyList<ConversationView>> ViewsAsync(CourseManagementDbContext db, IReadOnlyList<CourseConversation> conversations,
        CourseMessageSide side, Guid userId, CancellationToken ct)
    {
        if (conversations.Count == 0) return [];
        var studentIds = conversations.Select(item => item.StudentId).Distinct().ToArray();
        var guardianIds = conversations.Select(item => item.GuardianContactId).Distinct().ToArray();
        var workspaceIds = conversations.Select(item => item.WorkspaceId).Distinct().ToArray();
        var conversationIds = conversations.Select(item => item.Id).ToArray();
        var students = await db.Students.AsNoTracking().Where(item => studentIds.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.DisplayName, ct);
        var guardians = await db.Guardians.AsNoTracking().Where(item => guardianIds.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.DisplayName, ct);
        var workspaces = await db.Workspaces.AsNoTracking().Where(item => workspaceIds.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.Name, ct);
        var teachers = await NamesAsync(db, conversations.Where(item => item.TeacherUserId is not null).Select(item => item.TeacherUserId!.Value), ct);
        var reviews = await db.ConversationAccesses.AsNoTracking().Where(item => conversationIds.Contains(item.ConversationId))
            .GroupBy(item => item.ConversationId).Select(group => new { group.Key, Last = group.Max(item => item.AccessedAt) })
            .ToDictionaryAsync(item => item.Key, item => item.Last, ct);
        return conversations.Select(item => new ConversationView(item.Id, item.Kind.ToString(), item.WorkspaceId, workspaces.GetValueOrDefault(item.WorkspaceId) ?? "",
                item.StudentId, students.GetValueOrDefault(item.StudentId) ?? "", item.GuardianContactId, guardians.GetValueOrDefault(item.GuardianContactId) ?? "",
                item.TeacherUserId, item.TeacherUserId is { } teacher ? teachers.GetValueOrDefault(teacher) ?? "Öğretmen" : null,
                item.LastMessageAt, item.MessageCount,
                !IsReviewOnly(item, side, userId) && !item.IsReadBy(side),
                IsReviewOnly(item, side, userId), reviews.TryGetValue(item.Id, out var last) ? last : null))
            .ToArray();
    }

    private static bool IsReviewOnly(CourseConversation conversation, CourseMessageSide side, Guid userId) =>
        side == CourseMessageSide.Staff && conversation.Kind == CourseConversationKind.TeacherGuardian && conversation.TeacherUserId != userId;

    private static async Task<ConversationDetailView> DetailAsync(CourseManagementDbContext db, CourseConversation conversation, CourseMessageSide side,
        Guid userId, bool canWrite, CancellationToken ct)
    {
        var view = (await ViewsAsync(db, [conversation], side, userId, ct)).Single();
        var messages = await db.Messages.AsNoTracking().Where(item => item.ConversationId == conversation.Id)
            .OrderByDescending(item => item.SentAt).ThenByDescending(item => item.Id).Take(MessagePageSize).ToListAsync(ct);
        messages.Reverse();
        var messageIds = messages.Select(item => item.Id).ToArray();
        var files = await db.MessageAttachments.AsNoTracking().Where(item => messageIds.Contains(item.MessageId))
            .ToDictionaryAsync(item => item.MessageId, item => new MessageAttachmentView(item.Id, item.FileName, item.ContentType, item.SizeBytes), ct);
        var accesses = await db.ConversationAccesses.AsNoTracking().Where(item => item.ConversationId == conversation.Id)
            .OrderBy(item => item.AccessedAt).ToListAsync(ct);
        var names = await NamesAsync(db, messages.Select(item => item.SenderUserId).Concat(accesses.Select(item => item.ViewerUserId)), ct);
        var guardianName = view.GuardianName;
        var staffName = conversation.Kind == CourseConversationKind.InstitutionGuardian ? view.WorkspaceName : view.TeacherName ?? "Öğretmen";
        return new ConversationDetailView(view,
            messages.Select(item => new MessageView(item.Id, item.Side.ToString(),
                item.Side == CourseMessageSide.Guardian ? guardianName
                    // In the institution's inbox the guardian sees the institution; staff see who of them wrote.
                    : side == CourseMessageSide.Guardian ? staffName : names.GetValueOrDefault(item.SenderUserId) ?? staffName,
                item.SenderUserId == userId, item.Body, item.SentAt, files.GetValueOrDefault(item.Id))).ToArray(),
            // The guardian sees that and when the institution read the conversation; staff also see who and why.
            accesses.Select(item => new ConversationReviewView(item.AccessedAt,
                side == CourseMessageSide.Guardian ? view.WorkspaceName : names.GetValueOrDefault(item.ViewerUserId) ?? "Kurum sahibi",
                side == CourseMessageSide.Guardian ? null : item.Reason)).ToArray(),
            conversation.ReadAtOf(side == CourseMessageSide.Staff ? CourseMessageSide.Guardian : CourseMessageSide.Staff),
            canWrite && !IsReviewOnly(conversation, side, userId));
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(CourseManagementDbContext db, IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToArray();
        return ids.Length == 0 ? [] : await db.UserProfiles.AsNoTracking().Where(item => ids.Contains(item.UserId))
            .ToDictionaryAsync(item => item.UserId, item => item.DisplayName, ct);
    }
}
