using System.Data;
using System.Security.Claims;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using EduPlatform.Shared.Contracts.Events.CourseManagement;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseManagement.API;

public static class AssignmentEndpoints
{
    public static void MapAssignmentEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/workspaces/{workspaceId:guid}/assignments", async (Guid workspaceId,
            CreateCourseAssignmentRequest request, ClaimsPrincipal user, CourseManagementDbContext db,
            IPublishEndpoint publishEndpoint, CancellationToken ct) =>
        {
            if (request.Id == Guid.Empty || request.CourseId == Guid.Empty || request.DueAt is null
                || string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 160
                || request.Instructions?.Length > 4000 || request.GroupId == Guid.Empty || request.StudentId == Guid.Empty
                || (request.GroupId is null) == (request.StudentId is null))
                return Results.BadRequest(new { code = "Assignment.InvalidInput" });

            var userId = UserId(user);
            var owner = await IsOwner(db, workspaceId, userId, ct);
            if (!owner && !await IsActiveTeacher(db, workspaceId, userId, ct)) return Results.NotFound();

            var courseExists = await db.Courses.AnyAsync(course => course.Id == request.CourseId
                && course.WorkspaceId == workspaceId, ct);
            if (!courseExists) return Results.NotFound();

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            Guid[] recipientIds;
            if (request.GroupId is Guid groupId)
            {
                var group = await db.Groups.SingleOrDefaultAsync(item => item.Id == groupId
                    && item.WorkspaceId == workspaceId && item.CourseId == request.CourseId, ct);
                if (group is null || (!owner && group.TeacherUserId != userId)) return Results.NotFound();
                if (group.ArchivedAt is not null) return Results.Conflict(new { code = "Group.Archived" });
                recipientIds = await (from enrollment in db.Enrollments.AsNoTracking()
                    join student in db.Students.AsNoTracking() on enrollment.StudentId equals student.Id
                    where enrollment.WorkspaceId == workspaceId && enrollment.GroupId == groupId
                        && enrollment.Status == EnrollmentStatus.Active && student.IsActive
                    select student.Id).Distinct().ToArrayAsync(ct);
            }
            else
            {
                var studentId = request.StudentId!.Value;
                var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(item => item.Id == studentId
                    && item.WorkspaceId == workspaceId && item.IsActive, ct);
                if (student is null) return Results.NotFound();
                // A one-to-one student has no group: the owner and the student's one-to-one teacher give the homework
                // (21.11.2026 live test: homework in a one-to-one lesson answered 404).
                var oneToOne = owner || student.OneToOneTeacherUserId == userId;
                var enrollment = oneToOne || await (from item in db.Enrollments.AsNoTracking()
                    join courseGroup in db.Groups.AsNoTracking() on item.GroupId equals courseGroup.Id
                    where item.WorkspaceId == workspaceId && item.StudentId == studentId
                        && item.Status == EnrollmentStatus.Active && courseGroup.CourseId == request.CourseId
                        && courseGroup.WorkspaceId == workspaceId && courseGroup.TeacherUserId == userId
                    select item.Id).AnyAsync(ct);
                if (!enrollment) return Results.NotFound();
                recipientIds = [studentId];
            }

            if (recipientIds.Length == 0) return Results.Conflict(new { code = "Assignment.NoActiveRecipients" });
            var existing = await db.Assignments.SingleOrDefaultAsync(item => item.Id == request.Id, ct);
            if (existing is not null)
            {
                if (!Matches(existing, workspaceId, request)) return Results.Conflict(new { code = "Assignment.IdempotencyConflict" });
                var existingRecipientCount = await db.AssignmentRecipients.CountAsync(item => item.AssignmentId == existing.Id, ct);
                var existingSubmissionCount = await db.AssignmentSubmissions.CountAsync(item => item.AssignmentId == existing.Id, ct);
                return Results.Ok(ToView(existing, existingRecipientCount, existingSubmissionCount));
            }

            CourseAssignment assignment;
            var now = DateTimeOffset.UtcNow;
            try
            {
                assignment = CourseAssignment.Create(request.Id, workspaceId, request.CourseId, request.GroupId,
                    request.StudentId, userId, request.Title, request.Instructions, request.DueAt.Value, now);
            }
            catch (ArgumentException)
            {
                return Results.BadRequest(new { code = "Assignment.InvalidInput" });
            }
            db.Assignments.Add(assignment);
            foreach (var studentId in recipientIds)
                db.AssignmentRecipients.Add(CourseAssignmentRecipient.Create(Guid.NewGuid(), workspaceId, assignment.Id, studentId));
            var recipientUserIds = await db.Students.AsNoTracking().Where(student => Enumerable.Contains(recipientIds, student.Id)
                    && student.UserId != null).Select(student => student.UserId!.Value).Distinct().ToArrayAsync(ct);
            await CourseManagementReminderScheduling.ScheduleAssignmentAsync(db, workspaceId, assignment.Id,
                assignment.DueAt, recipientUserIds, now, ct);
            if (recipientUserIds.Length > 0)
                await publishEndpoint.Publish(new CourseManagementAssignmentPublishedV1(assignment.Id, workspaceId,
                    assignment.Title, assignment.DueAt, recipientUserIds), ct);
            AddAudit(db, workspaceId, userId, assignment.Id, "Assignment.Created");
            try
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception))
            {
                return Results.Conflict(new { code = "Assignment.ConcurrentCreation" });
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.SerializationFailure)
            {
                return Results.Conflict(new { code = "Assignment.ConcurrentCreation" });
            }
            return Results.Created($"/api/course-management/v1/workspaces/{workspaceId}/assignments/{assignment.Id}",
                ToView(assignment, recipientIds.Length, 0));
        });

        api.MapGet("/workspaces/{workspaceId:guid}/assignments", async (Guid workspaceId, int? skip, int? take, ClaimsPrincipal user,
            CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            var owner = await IsOwner(db, workspaceId, userId, ct);
            var teacher = await IsActiveTeacher(db, workspaceId, userId, ct);
            if (!owner && !teacher) return Results.NotFound();
            if (skip is < 0 || take is < 1 or > 200) return Results.BadRequest(new { code = "Assignment.InvalidPage" });
            var pageSkip = skip ?? 0;
            var pageSize = take ?? 200;
            var assignments = db.Assignments.AsNoTracking().Where(item => item.WorkspaceId == workspaceId);
            if (!owner)
                assignments = assignments.Where(item => item.TeacherUserId == userId
                    || item.GroupId != null && db.Groups.Any(group => group.Id == item.GroupId
                        && group.WorkspaceId == workspaceId && group.TeacherUserId == userId)
                    || item.StudentId != null && db.Students.Any(student => student.Id == item.StudentId
                        && student.WorkspaceId == workspaceId && student.OneToOneTeacherUserId == userId)
                    || item.StudentId != null && db.Enrollments.Any(enrollment => enrollment.WorkspaceId == workspaceId
                        && enrollment.StudentId == item.StudentId && enrollment.Status == EnrollmentStatus.Active
                        && db.Groups.Any(group => group.Id == enrollment.GroupId && group.CourseId == item.CourseId
                            && group.TeacherUserId == userId)));
            var rows = await (from assignment in assignments
                join course in db.Courses.AsNoTracking() on assignment.CourseId equals course.Id
                orderby assignment.DueAt, assignment.Id
                select new
                {
                    assignment,
                    courseName = course.Name,
                    recipientCount = db.AssignmentRecipients.Count(item => item.AssignmentId == assignment.Id),
                    submissionCount = db.AssignmentSubmissions.Count(item => item.AssignmentId == assignment.Id)
                }).Skip(pageSkip).Take(pageSize).ToListAsync(ct);
            return Results.Ok(rows.Select(row => ToView(row.assignment, row.recipientCount, row.submissionCount, row.courseName)));
        });

        api.MapGet("/workspaces/{workspaceId:guid}/assignments/{assignmentId:guid}/submissions", async (Guid workspaceId,
            Guid assignmentId, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var assignment = await db.Assignments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == assignmentId
                && item.WorkspaceId == workspaceId, ct);
            if (assignment is null || !await CanManageAssignment(db, assignment, UserId(user), ct)) return Results.NotFound();
            var recipients = await (from recipient in db.AssignmentRecipients.AsNoTracking()
                join student in db.Students.AsNoTracking() on recipient.StudentId equals student.Id
                where recipient.WorkspaceId == workspaceId && recipient.AssignmentId == assignmentId
                orderby student.DisplayName
                select new { student.Id, student.DisplayName, recipient }).ToListAsync(ct);
            var submissions = await db.AssignmentSubmissions.AsNoTracking().Where(item => item.WorkspaceId == workspaceId
                && item.AssignmentId == assignmentId).ToDictionaryAsync(item => item.StudentId, ct);
            var now = DateTimeOffset.UtcNow;
            var submissionIds = submissions.Values.Select(item => item.Id).ToArray();
            var attachments = submissionIds.Length == 0 ? [] : await db.AssignmentAttachments.AsNoTracking()
                .Where(item => item.ExpiresAt > now && item.SubmissionId != null
                    && Enumerable.Contains(submissionIds, item.SubmissionId.Value)).ToListAsync(ct);
            return Results.Ok(recipients.Select(row =>
            {
                submissions.TryGetValue(row.Id, out var submission);
                return ToView(row.recipient, submission, assignment.DueAt, row.DisplayName, submission is null ? []
                    : attachments.Where(item => item.SubmissionId == submission.Id).Select(AssignmentAttachmentEndpoints.ToView).ToArray());
            }));
        });

        api.MapPut("/workspaces/{workspaceId:guid}/assignments/{assignmentId:guid}/submissions/{studentId:guid}/grade",
            async (Guid workspaceId, Guid assignmentId, Guid studentId, ReviewCourseAssignmentRequest request,
                ClaimsPrincipal user, CourseManagementDbContext db, IPublishEndpoint publishEndpoint, CancellationToken ct) =>
        {
            if (!CourseAssignmentRecipient.IsValidReview(request.Score, request.Feedback))
                return Results.BadRequest(new { code = "AssignmentReview.InvalidInput" });
            var assignment = await db.Assignments.SingleOrDefaultAsync(item => item.Id == assignmentId
                && item.WorkspaceId == workspaceId, ct);
            if (assignment is null || !await CanManageAssignment(db, assignment, UserId(user), ct)) return Results.NotFound();
            var recipient = await db.AssignmentRecipients.SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId
                && item.AssignmentId == assignmentId && item.StudentId == studentId, ct);
            if (recipient is null) return Results.NotFound();
            // No submission is needed: the teacher grades homework seen in class (18.12.2026).
            var submission = await db.AssignmentSubmissions.AsNoTracking().SingleOrDefaultAsync(item => item.WorkspaceId == workspaceId
                && item.AssignmentId == assignmentId && item.StudentId == studentId, ct);
            var userId = UserId(user);
            if (!recipient.Review(request.Score, request.Feedback, userId, DateTimeOffset.UtcNow))
                return Results.Ok(ToView(recipient, submission, assignment.DueAt, string.Empty, []));
            var studentUserId = await db.Students.AsNoTracking().Where(item => item.WorkspaceId == workspaceId
                    && item.Id == studentId && item.IsActive).Select(item => item.UserId).SingleOrDefaultAsync(ct);
            if (studentUserId.HasValue)
                await publishEndpoint.Publish(new CourseManagementAssignmentReviewedV1(assignmentId, workspaceId,
                    studentUserId.Value), ct);
            AddAudit(db, workspaceId, userId, recipient.Id, "Assignment.Reviewed");
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToView(recipient, submission, assignment.DueAt, string.Empty, []));
        });

        api.MapGet("/me/assignments", async (ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var userId = UserId(user);
            var recipients = await (from recipient in db.AssignmentRecipients.AsNoTracking()
                join student in db.Students.AsNoTracking() on recipient.StudentId equals student.Id
                join membership in db.Memberships.AsNoTracking() on new { student.WorkspaceId, UserId = student.UserId!.Value }
                    equals new { membership.WorkspaceId, membership.UserId }
                join assignment in db.Assignments.AsNoTracking() on recipient.AssignmentId equals assignment.Id
                join workspace in db.Workspaces.AsNoTracking() on recipient.WorkspaceId equals workspace.Id
                join course in db.Courses.AsNoTracking() on assignment.CourseId equals course.Id
                where student.UserId == userId && student.IsActive && membership.IsActive
                    && membership.Role == WorkspaceRole.Student
                orderby assignment.DueAt
                select new { student.Id, recipient, assignment, workspaceName = workspace.Name, courseName = course.Name })
                .Take(200).ToListAsync(ct);
            var assignmentIds = recipients.Select(row => row.assignment.Id).Distinct().ToArray();
            var studentIds = recipients.Select(row => row.Id).Distinct().ToArray();
            var now = DateTimeOffset.UtcNow;
            var submissions = assignmentIds.Length == 0 ? new Dictionary<Guid, CourseAssignmentSubmission>()
                : await db.AssignmentSubmissions.AsNoTracking().Where(item => Enumerable.Contains(studentIds, item.StudentId)
                    && Enumerable.Contains(assignmentIds, item.AssignmentId)).ToDictionaryAsync(item => item.AssignmentId, ct);
            var attachments = assignmentIds.Length == 0 ? [] : await db.AssignmentAttachments.AsNoTracking()
                .Where(item => Enumerable.Contains(assignmentIds, item.AssignmentId) && item.ExpiresAt > now).ToListAsync(ct);
            return Results.Ok(recipients.Select(row =>
            {
                submissions.TryGetValue(row.assignment.Id, out var submission);
                return new StudentAssignmentView(row.assignment.Id, row.assignment.WorkspaceId, row.workspaceName,
                    row.assignment.CourseId, row.courseName, row.assignment.Title, row.assignment.Instructions,
                    row.assignment.DueAt, SubmissionStatus(row.recipient, submission, row.assignment.DueAt),
                    submission is not null && submission.SubmittedAt > row.assignment.DueAt,
                    submission?.Text, submission?.SubmittedAt, row.recipient.Score, row.recipient.Feedback, row.recipient.ReviewedAt,
                    attachments.Where(item => item.AssignmentId == row.assignment.Id
                        && item.Purpose == CourseAssignmentAttachmentPurpose.TeacherMaterial)
                        .Select(AssignmentAttachmentEndpoints.ToView).ToArray(),
                    attachments.Where(item => item.AssignmentId == row.assignment.Id
                        && item.Purpose == CourseAssignmentAttachmentPurpose.StudentSubmission && item.StudentId == row.Id)
                        .Select(AssignmentAttachmentEndpoints.ToView).ToArray());
            }));
        });

        api.MapPost("/me/assignments/{assignmentId:guid}/submission", async (Guid assignmentId,
            SubmitCourseAssignmentRequest request, ClaimsPrincipal user, CourseManagementDbContext db,
            IPublishEndpoint publishEndpoint, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Trim().Length > 8000)
                return Results.BadRequest(new { code = "AssignmentSubmission.InvalidText" });
            var userId = UserId(user);
            var recipient = await (from item in db.AssignmentRecipients.AsNoTracking()
                join student in db.Students.AsNoTracking() on item.StudentId equals student.Id
                join membership in db.Memberships.AsNoTracking() on item.WorkspaceId equals membership.WorkspaceId
                where item.AssignmentId == assignmentId && student.UserId == userId && student.IsActive
                    && membership.UserId == userId && membership.IsActive && membership.Role == WorkspaceRole.Student
                select new { item.Id, item.WorkspaceId, item.StudentId }).SingleOrDefaultAsync(ct);
            if (recipient is null) return Results.NotFound();
            var assignment = await db.Assignments.SingleOrDefaultAsync(item => item.Id == assignmentId
                && item.WorkspaceId == recipient.WorkspaceId, ct);
            if (assignment is null) return Results.NotFound();
            var now = DateTimeOffset.UtcNow;
            var submission = await db.AssignmentSubmissions.SingleOrDefaultAsync(item => item.WorkspaceId == recipient.WorkspaceId
                && item.AssignmentId == assignmentId && item.StudentId == recipient.StudentId, ct);
            var created = submission is null;
            if (created)
            {
                submission = CourseAssignmentSubmission.Create(Guid.NewGuid(), recipient.WorkspaceId, assignmentId,
                    recipient.StudentId, request.Text, now);
                db.AssignmentSubmissions.Add(submission);
            }
            else if (!string.Equals(submission!.Text, request.Text.Trim(), StringComparison.Ordinal))
            {
                submission.UpdateSubmission(request.Text, now);
                (await db.AssignmentRecipients.SingleAsync(item => item.Id == recipient.Id, ct)).ClearReview();
            }
            else return Results.Ok(ToView(await db.AssignmentRecipients.AsNoTracking().SingleAsync(item => item.Id == recipient.Id, ct),
                submission, assignment.DueAt, string.Empty, []));
            AddAudit(db, recipient.WorkspaceId, userId, submission!.Id,
                created ? "Assignment.Submitted" : "Assignment.Revised");
            await publishEndpoint.Publish(new CourseManagementAssignmentSubmittedV1(assignmentId,
                recipient.WorkspaceId, assignment.TeacherUserId), ct);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception))
            {
                return Results.Conflict(new { code = "AssignmentSubmission.ConcurrentUpdate" });
            }
            var reviewed = await db.AssignmentRecipients.AsNoTracking().SingleAsync(item => item.Id == recipient.Id, ct);
            var view = ToView(reviewed, submission, assignment.DueAt, string.Empty, []);
            return created
                ? Results.Created($"/api/course-management/v1/me/assignments/{assignmentId}/submission", view)
                : Results.Ok(view);
        });

        // Homework without a student portal: the teacher marks each student in class (done, partial, not done).
        api.MapGet("/workspaces/{workspaceId:guid}/assignments/{assignmentId:guid}/completions", async (Guid workspaceId,
            Guid assignmentId, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var assignment = await db.Assignments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == assignmentId
                && item.WorkspaceId == workspaceId, ct);
            if (assignment is null || !await CanManageAssignment(db, assignment, UserId(user), ct)) return Results.NotFound();
            return Results.Ok(await CompletionViews(db, workspaceId, assignmentId, ct));
        });

        api.MapPut("/workspaces/{workspaceId:guid}/assignments/{assignmentId:guid}/completions", async (Guid workspaceId,
            Guid assignmentId, MarkAssignmentCompletionsRequest request, ClaimsPrincipal user, CourseManagementDbContext db,
            CancellationToken ct) =>
        {
            if (request.Items is null || request.Items.Length is 0 or > 200
                || request.Items.Select(item => item.StudentId).Distinct().Count() != request.Items.Length
                || request.Items.Any(item => item.StudentId == Guid.Empty || !Enum.IsDefined(item.Completion)
                    || item.Note?.Trim().Length > CourseAssignmentRecipient.MaxCompletionNoteLength))
                return Results.BadRequest(new { code = "AssignmentCompletion.InvalidInput" });
            var assignment = await db.Assignments.AsNoTracking().SingleOrDefaultAsync(item => item.Id == assignmentId
                && item.WorkspaceId == workspaceId, ct);
            var userId = UserId(user);
            if (assignment is null || !await CanManageAssignment(db, assignment, userId, ct)) return Results.NotFound();
            var studentIds = request.Items.Select(item => item.StudentId).ToArray();
            var recipients = await db.AssignmentRecipients.Where(item => item.WorkspaceId == workspaceId
                && item.AssignmentId == assignmentId && Enumerable.Contains(studentIds, item.StudentId))
                .ToDictionaryAsync(item => item.StudentId, ct);
            if (recipients.Count != studentIds.Length) return Results.NotFound();
            var now = DateTimeOffset.UtcNow;
            foreach (var item in request.Items)
            {
                var recipient = recipients[item.StudentId];
                if (recipient.MarkCompletion(item.Completion, item.Note, userId, now))
                    AddAudit(db, workspaceId, userId, recipient.Id, "Assignment.CompletionMarked");
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(await CompletionViews(db, workspaceId, assignmentId, ct));
        });

        // 20.11.2026 live test: homework saved in class could not be seen, corrected or taken back.
        api.MapPut("/workspaces/{workspaceId:guid}/assignments/{assignmentId:guid}", async (Guid workspaceId, Guid assignmentId,
            ReviseCourseAssignmentRequest request, ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            if (request.DueAt is null || string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 160
                || request.Instructions?.Length > 4000)
                return Results.BadRequest(new { code = "Assignment.InvalidInput" });
            var assignment = await db.Assignments.SingleOrDefaultAsync(item => item.Id == assignmentId && item.WorkspaceId == workspaceId, ct);
            var userId = UserId(user);
            if (assignment is null || !await CanManageAssignment(db, assignment, userId, ct)) return Results.NotFound();
            assignment.Revise(request.Title, request.Instructions, request.DueAt.Value);
            var recipientUserIds = await (from recipient in db.AssignmentRecipients.AsNoTracking()
                join student in db.Students.AsNoTracking() on recipient.StudentId equals student.Id
                where recipient.AssignmentId == assignmentId && recipient.WorkspaceId == workspaceId && student.UserId != null
                select student.UserId!.Value).Distinct().ToArrayAsync(ct);
            var now = DateTimeOffset.UtcNow;
            await CourseManagementReminderScheduling.ScheduleAssignmentAsync(db, workspaceId, assignmentId, assignment.DueAt,
                recipientUserIds, now, ct);
            AddAudit(db, workspaceId, userId, assignmentId, "Assignment.Changed");
            await db.SaveChangesAsync(ct);
            var recipientCount = await db.AssignmentRecipients.CountAsync(item => item.AssignmentId == assignmentId, ct);
            var submissionCount = await db.AssignmentSubmissions.CountAsync(item => item.AssignmentId == assignmentId, ct);
            return Results.Ok(ToView(assignment, recipientCount, submissionCount));
        });

        // Homework given by mistake is taken back while nothing hangs on it: no mark, no submission, no file.
        api.MapDelete("/workspaces/{workspaceId:guid}/assignments/{assignmentId:guid}", async (Guid workspaceId, Guid assignmentId,
            ClaimsPrincipal user, CourseManagementDbContext db, CancellationToken ct) =>
        {
            var assignment = await db.Assignments.SingleOrDefaultAsync(item => item.Id == assignmentId && item.WorkspaceId == workspaceId, ct);
            var userId = UserId(user);
            if (assignment is null || !await CanManageAssignment(db, assignment, userId, ct)) return Results.NotFound();
            var inUse = await db.AssignmentRecipients.AnyAsync(item => item.AssignmentId == assignmentId
                    && item.Completion != CourseAssignmentCompletion.NotMarked, ct)
                || await db.AssignmentSubmissions.AnyAsync(item => item.AssignmentId == assignmentId, ct)
                || await db.AssignmentAttachments.AnyAsync(item => item.AssignmentId == assignmentId, ct);
            if (inUse) return Results.Conflict(new { code = "Assignment.InUse" });
            db.AssignmentRecipients.RemoveRange(await db.AssignmentRecipients.Where(item => item.AssignmentId == assignmentId).ToListAsync(ct));
            await CourseManagementReminderScheduling.CancelEntityAsync(db, workspaceId, assignmentId, ct);
            db.Assignments.Remove(assignment);
            AddAudit(db, workspaceId, userId, assignmentId, "Assignment.Deleted");
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        api.MapAssignmentAttachmentEndpoints();
    }

    private static async Task<AssignmentCompletionView[]> CompletionViews(CourseManagementDbContext db, Guid workspaceId,
        Guid assignmentId, CancellationToken ct) =>
        (await (from recipient in db.AssignmentRecipients.AsNoTracking()
            join student in db.Students.AsNoTracking() on recipient.StudentId equals student.Id
            where recipient.WorkspaceId == workspaceId && recipient.AssignmentId == assignmentId
            orderby student.DisplayName, student.Id
            select new AssignmentCompletionView(student.Id, student.DisplayName, recipient.Completion.ToString(),
                recipient.CompletionNote, recipient.CompletionMarkedAt, recipient.Score, recipient.Feedback,
                recipient.ReviewedAt)).ToListAsync(ct)).ToArray();

    private static bool Matches(CourseAssignment assignment, Guid workspaceId, CreateCourseAssignmentRequest request) =>
        assignment.WorkspaceId == workspaceId && assignment.CourseId == request.CourseId
        && assignment.GroupId == request.GroupId && assignment.StudentId == request.StudentId
        && assignment.Title == request.Title.Trim() && assignment.Instructions == Normalize(request.Instructions)
        && assignment.DueAt == request.DueAt!.Value.ToUniversalTime();

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    internal static async Task<bool> CanManageAssignment(CourseManagementDbContext db, CourseAssignment assignment,
        Guid userId, CancellationToken ct)
    {
        if (await IsOwner(db, assignment.WorkspaceId, userId, ct)) return true;
        if (!await IsActiveTeacher(db, assignment.WorkspaceId, userId, ct)) return false;
        if (assignment.TeacherUserId == userId) return true;
        if (assignment.GroupId is Guid groupId)
            return await db.Groups.AnyAsync(group => group.Id == groupId && group.WorkspaceId == assignment.WorkspaceId
                && group.TeacherUserId == userId, ct);
        if (assignment.StudentId is Guid oneToOneStudentId && await db.Students.AnyAsync(student => student.Id == oneToOneStudentId
                && student.WorkspaceId == assignment.WorkspaceId && student.OneToOneTeacherUserId == userId, ct))
            return true;
        return assignment.StudentId is Guid studentId && await (from enrollment in db.Enrollments
            join courseGroup in db.Groups on enrollment.GroupId equals courseGroup.Id
            where enrollment.WorkspaceId == assignment.WorkspaceId && enrollment.StudentId == studentId
                && enrollment.Status == EnrollmentStatus.Active && courseGroup.CourseId == assignment.CourseId
                && courseGroup.TeacherUserId == userId
            select enrollment.Id).AnyAsync(ct);
    }

    private static Task<bool> IsOwner(CourseManagementDbContext db, Guid workspaceId, Guid userId, CancellationToken ct) =>
        db.Workspaces.AnyAsync(workspace => workspace.Id == workspaceId && workspace.OwnerUserId == userId, ct);

    private static Task<bool> IsActiveTeacher(CourseManagementDbContext db, Guid workspaceId, Guid userId, CancellationToken ct) =>
        db.Memberships.AnyAsync(member => member.WorkspaceId == workspaceId && member.UserId == userId
            && member.IsActive && member.Role == WorkspaceRole.Teacher, ct);

    internal static Guid UserId(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue("sub")!);

    internal static void AddAudit(CourseManagementDbContext db, Guid workspaceId, Guid actorId, Guid targetId, string action) =>
        db.AuditEntries.Add(WorkspaceAuditEntry.Create(workspaceId, actorId, targetId, action));

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string SubmissionStatus(CourseAssignmentRecipient recipient, CourseAssignmentSubmission? submission,
        DateTimeOffset dueAt) => recipient.ReviewedAt is not null ? "Reviewed"
        : submission is null ? "Pending" : submission.SubmittedAt > dueAt ? "Late" : "Submitted";

    private static AssignmentView ToView(CourseAssignment assignment, int recipientCount, int? submissionCount,
        string? courseName = null) => new(assignment.Id, assignment.WorkspaceId, assignment.CourseId, courseName,
        assignment.GroupId, assignment.StudentId, assignment.TeacherUserId, assignment.Title, assignment.Instructions,
        assignment.DueAt, assignment.CreatedAt, recipientCount, submissionCount);

    private static AssignmentSubmissionView ToView(CourseAssignmentRecipient recipient, CourseAssignmentSubmission? submission,
        DateTimeOffset dueAt, string studentName, CourseAssignmentAttachmentView[] attachments) =>
        new(recipient.StudentId, studentName, submission?.Id, submission?.Text, SubmissionStatus(recipient, submission, dueAt),
            submission is not null && submission.SubmittedAt > dueAt, submission?.SubmittedAt, recipient.Score, recipient.Feedback,
            recipient.ReviewedAt, attachments);
}

public sealed record ReviseCourseAssignmentRequest(string? Title, string? Instructions, DateTimeOffset? DueAt);

public sealed record CreateCourseAssignmentRequest(Guid Id, Guid CourseId, Guid? GroupId, Guid? StudentId,
    string Title, string? Instructions, DateTimeOffset? DueAt);
public sealed record SubmitCourseAssignmentRequest(string? Text);
public sealed record MarkAssignmentCompletionsRequest(AssignmentCompletionItem[]? Items);
public sealed record AssignmentCompletionItem(Guid StudentId, CourseAssignmentCompletion Completion, string? Note);
public sealed record AssignmentCompletionView(Guid StudentId, string StudentName, string Completion, string? Note,
    DateTimeOffset? MarkedAt, decimal? Score, string? Feedback, DateTimeOffset? ReviewedAt);
public sealed record ReviewCourseAssignmentRequest(decimal? Score, string? Feedback);
public sealed record AssignmentView(Guid Id, Guid WorkspaceId, Guid CourseId, string? CourseName, Guid? GroupId,
    Guid? StudentId, Guid TeacherUserId, string Title, string? Instructions, DateTimeOffset DueAt,
    DateTimeOffset CreatedAt, int RecipientCount, int? SubmissionCount);
public sealed record StudentAssignmentView(Guid Id, Guid WorkspaceId, string WorkspaceName, Guid CourseId,
    string CourseName, string Title, string? Instructions, DateTimeOffset DueAt, string Status, bool IsLate,
    string? SubmissionText, DateTimeOffset? SubmittedAt, decimal? Score, string? Feedback, DateTimeOffset? ReviewedAt,
    CourseAssignmentAttachmentView[] Materials, CourseAssignmentAttachmentView[] SubmissionAttachments);
public sealed record AssignmentSubmissionView(Guid StudentId, string StudentName, Guid? SubmissionId, string? Text,
    string Status, bool IsLate, DateTimeOffset? SubmittedAt, decimal? Score, string? Feedback, DateTimeOffset? ReviewedAt,
    CourseAssignmentAttachmentView[] Attachments);
