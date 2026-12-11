using System.Security.Claims;
using Learning.Application;
using Learning.Domain;
using Learning.Infrastructure;

namespace Learning.API;

public static class LearningPolicies
{
    /// <summary>A student signed in to maxöğren.</summary>
    public const string Student = "LearningStudent";

    /// <summary>Editors and the system admin: topic packages.</summary>
    public const string Manager = "LearningManager";

    /// <summary>Teachers, kurs and kurum staff, in any product: assignments and reports for their own students.</summary>
    public const string Teacher = "LearningTeacher";

    /// <summary>A parent on the parent panel, any product's token; Identity authorizes each read.</summary>
    public const string Parent = "LearningParent";
}

public static class LearningAccess
{
    public static bool HasUser(ClaimsPrincipal user) => UserId(user) is not null;

    public static Guid? UserId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) && id != Guid.Empty ? id : null;

    public static bool Has(ClaimsPrincipal user, string permission) =>
        user.IsInRole("SystemAdmin") || user.HasClaim("permission", permission);

    public static bool IsStudent(ClaimsPrincipal user) =>
        user.IsInRole("Student") && string.Equals(user.FindFirstValue("platform_product"), LearningProduct.Code, StringComparison.Ordinal);

    /// <summary>The name a teacher sees for a student who joins a class.</summary>
    public static string DisplayName(ClaimsPrincipal user)
    {
        var name = string.Join(' ', new[] { user.FindFirstValue("given_name") ?? user.FindFirstValue(ClaimTypes.GivenName),
            user.FindFirstValue("family_name") ?? user.FindFirstValue(ClaimTypes.Surname) }.Where(part => !string.IsNullOrWhiteSpace(part)));
        return !string.IsNullOrWhiteSpace(name) ? name : user.FindFirstValue("email") ?? user.FindFirstValue(ClaimTypes.Email) ?? "Öğrenci";
    }

    public static string Product(ClaimsPrincipal user) => user.FindFirstValue("platform_product") ?? "";

    /// <summary>The signed-in user's id; the policies have already checked it is there.</summary>
    public static Guid Id(ClaimsPrincipal user) => UserId(user) ?? throw new InvalidOperationException("No user id.");
}

public static class LearningEndpoints
{
    public const string Prefix = "/api/learning/v1";
    public const string InternalPrefix = "/internal/learning/v1";

    public static void MapLearningEndpoints(this WebApplication app)
    {
        // ADR-004 L1.4: the student's catalog. A lesson or topic the student may not study answers 404, like one that is not there.
        var student = app.MapGroup(Prefix).RequireAuthorization(LearningPolicies.Student);
        student.MapGet("/catalog", (ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            catalog.GetCatalogAsync(LearningAccess.Id(user), cancellationToken));
        student.MapGet("/lessons/{lessonId:guid}", async (Guid lessonId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.GetLessonAsync(LearningAccess.Id(user), lessonId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        student.MapGet("/topics/{topicId:guid}", async (Guid topicId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.GetTopicAsync(LearningAccess.Id(user), topicId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        // ADR-005 A4: "Çalışma yardımcısı". The reply streams as server-sent events: delta {text}, then done {reply, blocked};
        // a failure after the first piece is an error {code, message} event (Learning.TutorBroken: drop what was shown).
        student.MapGet("/tutor", (ClaimsPrincipal user, ITutor tutor, CancellationToken cancellationToken) => tutor.StatusAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPost("/tutor/consent", (TutorConsentRequest request, ClaimsPrincipal user, ITutor tutor, CancellationToken cancellationToken) =>
            Tutor<TutorStatus>(async () => await tutor.ConsentAsync(LearningAccess.Id(user), request.Version ?? "", cancellationToken)));
        student.MapDelete("/tutor/consent", (ClaimsPrincipal user, ITutor tutor, CancellationToken cancellationToken) => tutor.WithdrawAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPost("/tutor/conversations", (TutorStartRequest request, ClaimsPrincipal user, ITutor tutor, CancellationToken cancellationToken) =>
            Tutor<TutorStarted>(async () => await tutor.StartAsync(LearningAccess.Id(user), request, cancellationToken)));
        student.MapPost("/tutor/conversations/{conversationId:guid}/messages", async (Guid conversationId, TutorMessageRequest request, ClaimsPrincipal user,
            ITutor tutor, HttpContext http) =>
        {
            var started = false;
            async ValueTask Send(string name, object data)
            {
                if (!started)
                {
                    started = true;
                    http.Response.ContentType = "text/event-stream";
                    http.Response.Headers.CacheControl = "no-cache";
                    http.Response.Headers["X-Accel-Buffering"] = "no";
                }
                await http.Response.WriteAsync($"event: {name}\ndata: {System.Text.Json.JsonSerializer.Serialize(data, TutorJson)}\n\n", http.RequestAborted);
                await http.Response.Body.FlushAsync(http.RequestAborted);
            }
            var names = new[] { user.FindFirstValue("given_name"), user.FindFirstValue("family_name") }.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name!).ToArray();
            try
            {
                var reply = await tutor.SayAsync(LearningAccess.Id(user), conversationId, request.Text, names, text => Send("delta", new { text }), http.RequestAborted);
                if (reply is null) { if (!started) return Results.NotFound(); return Results.Empty; }
                await Send("done", reply);
                return Results.Empty;
            }
            catch (TutorException exception)
            {
                if (!started) return Results.Json(new { success = false, code = exception.Code, message = exception.Message }, statusCode: exception.Status);
                await Send("error", new { code = exception.Code, message = exception.Message });
                return Results.Empty;
            }
        });

        // ADR-004 L5.2: "Bana göre soru çöz".
        student.MapPost("/topics/{topicId:guid}/adaptive-test", async (Guid topicId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.StartAdaptiveAsync(LearningAccess.Id(user), topicId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        // ADR-004 L5.1: outcome mastery and "Eksiklerim".
        student.MapGet("/mastery", (ClaimsPrincipal user, IMastery mastery, CancellationToken cancellationToken) =>
            mastery.OutcomesAsync(LearningAccess.Id(user), cancellationToken));
        student.MapGet("/gaps", (ClaimsPrincipal user, IMastery mastery, CancellationToken cancellationToken) =>
            mastery.GapsAsync(LearningAccess.Id(user), cancellationToken));
        // ADR-004 L4.3: "Öğretmeninden" on the topic page, and "Bildir".
        student.MapGet("/topics/{topicId:guid}/teacher-items", (Guid topicId, ClaimsPrincipal user, ITeacherContent teacherContent,
            CancellationToken cancellationToken) => teacherContent.TopicItemsAsync(LearningAccess.Id(user), topicId, cancellationToken));
        student.MapGet("/topics/{topicId:guid}/teacher-items/{contentId:guid}", async (Guid topicId, Guid contentId, ClaimsPrincipal user,
            ITeacherContent teacherContent, CancellationToken cancellationToken) =>
            await teacherContent.OpenAsync(LearningAccess.Id(user), topicId, contentId, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());
        student.MapPost("/topics/{topicId:guid}/teacher-items/{contentId:guid}/check", async (Guid topicId, Guid contentId, TeacherAnswerRequest request,
            ClaimsPrincipal user, ITeacherContent teacherContent, CancellationToken cancellationToken) =>
            await teacherContent.CheckAsync(LearningAccess.Id(user), topicId, contentId, request, cancellationToken) is { } check ? Results.Ok(check) : Results.NotFound());
        student.MapPost("/reports", (ReportRequest request, ClaimsPrincipal user, ITeacherContent teacherContent, CancellationToken cancellationToken) =>
            teacherContent.ReportAsync(LearningAccess.Id(user), request, cancellationToken));
        student.MapGet("/items/{itemId:guid}", async (Guid itemId, ClaimsPrincipal user, IStudentCatalog catalog, CancellationToken cancellationToken) =>
            await catalog.OpenItemAsync(LearningAccess.Id(user), itemId, cancellationToken) is { } item ? Results.Ok(item) : Results.NotFound());

        // ADR-004 L1.5: study records, progress, tests and reports.
        student.MapPost("/items/{itemId:guid}/study", async (Guid itemId, StudyReportRequest request, ClaimsPrincipal user, IStudy study,
            CancellationToken cancellationToken) =>
            await study.ReportAsync(LearningAccess.Id(user), itemId, request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/topics/{topicId:guid}/progress", async (Guid topicId, ClaimsPrincipal user, IStudy study, CancellationToken cancellationToken) =>
            await study.TopicProgressAsync(LearningAccess.Id(user), topicId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/lessons/{lessonId:guid}/progress", (Guid lessonId, ClaimsPrincipal user, IStudy study, CancellationToken cancellationToken) =>
            study.LessonProgressAsync(LearningAccess.Id(user), lessonId, cancellationToken));
        student.MapGet("/reports", (ClaimsPrincipal user, IStudy study, CancellationToken cancellationToken) =>
            study.GetReportAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPost("/items/{itemId:guid}/tests", async (Guid itemId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.StartAsync(LearningAccess.Id(user), itemId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/tests", (Guid? topicId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            tests.HistoryAsync(LearningAccess.Id(user), topicId, cancellationToken));
        student.MapGet("/tests/{sessionId:guid}", async (Guid sessionId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.GetAsync(LearningAccess.Id(user), sessionId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapPut("/tests/{sessionId:guid}/answers/{index:int}", async (Guid sessionId, int index, AnswerRequest request, ClaimsPrincipal user,
            ITests tests, CancellationToken cancellationToken) =>
            await tests.AnswerAsync(LearningAccess.Id(user), sessionId, index, request, cancellationToken) ? Results.NoContent() : Results.NotFound());
        student.MapPost("/tests/{sessionId:guid}/submit", async (Guid sessionId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.SubmitAsync(LearningAccess.Id(user), sessionId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapGet("/tests/{sessionId:guid}/result", async (Guid sessionId, ClaimsPrincipal user, ITests tests, CancellationToken cancellationToken) =>
            await tests.ResultAsync(LearningAccess.Id(user), sessionId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());

        // ADR-004 L1.6: favorites, notes, flagged questions, ratings.
        student.MapGet("/favorites", (ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.FavoritesAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPost("/favorites", (FavoriteRequest request, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.AddFavoriteAsync(LearningAccess.Id(user), request, cancellationToken));
        student.MapDelete("/favorites/{favoriteId:guid}", async (Guid favoriteId, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            await tracking.RemoveFavoriteAsync(LearningAccess.Id(user), favoriteId, cancellationToken) ? Results.NoContent() : Results.NotFound());
        student.MapGet("/notes", (Guid? itemId, Guid? topicId, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.NotesAsync(LearningAccess.Id(user), itemId, topicId, cancellationToken));
        student.MapPost("/notes", async (NoteRequest request, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            await tracking.AddNoteAsync(LearningAccess.Id(user), request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapPut("/notes/{noteId:guid}", async (Guid noteId, NoteEditRequest request, ClaimsPrincipal user, ITracking tracking,
            CancellationToken cancellationToken) =>
            await tracking.EditNoteAsync(LearningAccess.Id(user), noteId, request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapDelete("/notes/{noteId:guid}", async (Guid noteId, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            await tracking.RemoveNoteAsync(LearningAccess.Id(user), noteId, cancellationToken) ? Results.NoContent() : Results.NotFound());
        // 11.12.2026: what the student studies for (sign-up's first step, Profilim).
        student.MapGet("/goal", async (ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            new GoalView(await tracking.GoalAsync(LearningAccess.Id(user), cancellationToken)));
        student.MapPut("/goal", async (GoalRequest request, ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            await tracking.SetGoalAsync(LearningAccess.Id(user), request.Stage, cancellationToken)
                ? Results.NoContent()
                : Results.ValidationProblem(new Dictionary<string, string[]> { ["stage"] = ["Ne için çalıştığını listeden seç."] }));
        student.MapGet("/flagged", (ClaimsPrincipal user, ITracking tracking, CancellationToken cancellationToken) =>
            tracking.FlaggedAsync(LearningAccess.Id(user), cancellationToken));
        student.MapPut("/items/{itemId:guid}/rating", async (Guid itemId, RatingRequest request, ClaimsPrincipal user, ITracking tracking,
            CancellationToken cancellationToken) =>
            await tracking.RateAsync(LearningAccess.Id(user), itemId, request.Stars, cancellationToken) ? Results.NoContent() : Results.NotFound());

        // ADR-004 L1.9: "Verilerimi indir": everything maxöğren keeps about the student (KVKK m. 11).
        student.MapGet("/me/export", async (ClaimsPrincipal user, Learning.Infrastructure.LearningPrivacy privacy, CancellationToken cancellationToken) =>
            Results.Json(await privacy.ExportAsync(LearningAccess.Id(user), cancellationToken), contentType: "application/json",
                statusCode: StatusCodes.Status200OK));

        // ADR-004 L2.1–L2.2: the student's classes and assignments.
        student.MapPost("/classes/join", (JoinClassRequest request, ClaimsPrincipal user, IStudentAssignments assignments, CancellationToken cancellationToken) =>
            assignments.JoinAsync(LearningAccess.Id(user), LearningAccess.DisplayName(user), request, cancellationToken));
        student.MapGet("/classes", (ClaimsPrincipal user, IStudentAssignments assignments, CancellationToken cancellationToken) =>
            assignments.MyClassesAsync(LearningAccess.Id(user), cancellationToken));
        student.MapGet("/assignments", (ClaimsPrincipal user, IStudentAssignments assignments, CancellationToken cancellationToken) =>
            assignments.AssignmentsAsync(LearningAccess.Id(user), cancellationToken));
        student.MapGet("/assignments/{assignmentId:guid}", async (Guid assignmentId, ClaimsPrincipal user, IStudentAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.AssignmentAsync(LearningAccess.Id(user), assignmentId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapPost("/assignments/{assignmentId:guid}/items/{itemId:guid}/tests", async (Guid assignmentId, Guid itemId, ClaimsPrincipal user,
            IStudentAssignments assignments, CancellationToken cancellationToken) =>
            await assignments.StartTestAsync(LearningAccess.Id(user), assignmentId, itemId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        student.MapPost("/assignments/{assignmentId:guid}/submit", async (Guid assignmentId, ClaimsPrincipal user, IStudentAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.SubmitAsync(LearningAccess.Id(user), assignmentId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());

        // ADR-004 L2.1 and L2.3: teachers, kurs and kurum staff (any product) keep classes and assignments of their own.
        var teacher = app.MapGroup(Prefix + "/teacher").RequireAuthorization(LearningPolicies.Teacher);
        teacher.MapGet("/lessons", (ITeacherAssignments assignments, CancellationToken cancellationToken) => assignments.LessonsAsync(cancellationToken));
        teacher.MapGet("/lessons/{lessonId:guid}", async (Guid lessonId, ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            await assignments.LessonAsync(lessonId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        // ADR-004 L4.3: answers to the teacher's own questions; open-ended ones are graded by hand.
        teacher.MapGet("/item-answers", (string? status, Guid? classId, Guid? contentId, string? search, int? page, int? pageSize, ClaimsPrincipal user,
            ITeacherContent teacherContent, CancellationToken cancellationToken) =>
            teacherContent.AnswersAsync(LearningAccess.Id(user), new TeacherAnswerQuery(status, classId, contentId, search, page, pageSize), cancellationToken));
        teacher.MapGet("/item-answers/summary", (Guid? classId, ClaimsPrincipal user, ITeacherContent teacherContent, CancellationToken cancellationToken) =>
            teacherContent.AnswerSummaryAsync(LearningAccess.Id(user), classId, cancellationToken));
        teacher.MapPost("/item-answers/{answerId:guid}/grade", async (Guid answerId, GradeAnswerRequest request, ClaimsPrincipal user,
            ITeacherContent teacherContent, CancellationToken cancellationToken) =>
            await teacherContent.GradeAsync(LearningAccess.Id(user), answerId, request, cancellationToken) is { } row ? Results.Ok(row) : Results.NotFound());
        teacher.MapGet("/classes", (ClaimsPrincipal user, ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            assignments.ClassesAsync(LearningAccess.Id(user), cancellationToken));
        teacher.MapPost("/classes", (ClassRequest request, ClaimsPrincipal user, ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            assignments.CreateClassAsync(LearningAccess.Id(user), LearningAccess.Product(user), request, cancellationToken));
        teacher.MapPut("/classes/{classId:guid}", async (Guid classId, ClassRequest request, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.RenameClassAsync(LearningAccess.Id(user), classId, request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapPost("/classes/{classId:guid}/code", async (Guid classId, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.NewCodeAsync(LearningAccess.Id(user), classId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapDelete("/classes/{classId:guid}", async (Guid classId, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.ArchiveClassAsync(LearningAccess.Id(user), classId, cancellationToken) ? Results.NoContent() : Results.NotFound());
        teacher.MapGet("/classes/{classId:guid}/members", async (Guid classId, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.MembersAsync(LearningAccess.Id(user), classId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapDelete("/classes/{classId:guid}/members/{studentId:guid}", async (Guid classId, Guid studentId, ClaimsPrincipal user,
            ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            await assignments.RemoveMemberAsync(LearningAccess.Id(user), classId, studentId, cancellationToken) ? Results.NoContent() : Results.NotFound());
        // ADR-005 A4: the kurum's AI setting, read only (only the platform admin changes it, in ai-service).
        teacher.MapGet("/ai-setting", (ClaimsPrincipal user, InstitutionAiSettings settings, CancellationToken cancellationToken) =>
            settings.ForManagerAsync(LearningAccess.Id(user), cancellationToken));
        // ADR-004 L3.3: seats from the teacher's (or their kurum's) maxöğren package.
        teacher.MapGet("/seats", (ClaimsPrincipal user, ITeacherSeats seats, CancellationToken cancellationToken) =>
            seats.SeatsAsync(LearningAccess.Id(user), cancellationToken));
        teacher.MapPost("/seats/{studentId:guid}", (Guid studentId, ClaimsPrincipal user, ITeacherSeats seats, CancellationToken cancellationToken) =>
            seats.GiveAsync(LearningAccess.Id(user), studentId, cancellationToken));
        teacher.MapDelete("/seats/{studentId:guid}", (Guid studentId, ClaimsPrincipal user, ITeacherSeats seats, CancellationToken cancellationToken) =>
            seats.TakeBackAsync(LearningAccess.Id(user), studentId, cancellationToken));
        teacher.MapPost("/classes/{classId:guid}/seats", async (Guid classId, ClaimsPrincipal user, ITeacherSeats seats, CancellationToken cancellationToken) =>
            await seats.GiveClassAsync(LearningAccess.Id(user), classId, cancellationToken) is { } result ? Results.Ok(result) : Results.NotFound());
        teacher.MapGet("/assignments", (Guid? classId, AssignmentStatus? status, string? search, int? page, int? pageSize, ClaimsPrincipal user,
            ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            assignments.AssignmentsAsync(LearningAccess.Id(user), new AssignmentQuery(classId, status, search, page, pageSize), cancellationToken));
        teacher.MapPost("/assignments", async (AssignmentRequest request, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.CreateAsync(LearningAccess.Id(user), request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapPut("/assignments/{assignmentId:guid}", async (Guid assignmentId, AssignmentRequest request, ClaimsPrincipal user,
            ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            await assignments.EditAsync(LearningAccess.Id(user), assignmentId, request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapPost("/assignments/{assignmentId:guid}/publish", async (Guid assignmentId, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.PublishAsync(LearningAccess.Id(user), assignmentId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapPost("/assignments/{assignmentId:guid}/close", async (Guid assignmentId, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.CloseAsync(LearningAccess.Id(user), assignmentId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapGet("/assignments/{assignmentId:guid}/report", async (Guid assignmentId, ClaimsPrincipal user, ITeacherAssignments assignments,
            CancellationToken cancellationToken) =>
            await assignments.ReportAsync(LearningAccess.Id(user), assignmentId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapGet("/assignments/{assignmentId:guid}/students/{studentId:guid}", async (Guid assignmentId, Guid studentId, ClaimsPrincipal user,
            ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            await assignments.WorkAsync(LearningAccess.Id(user), assignmentId, studentId, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        teacher.MapPost("/assignments/{assignmentId:guid}/students/{studentId:guid}/grade", async (Guid assignmentId, Guid studentId, GradeRequest request,
            ClaimsPrincipal user, ITeacherAssignments assignments, CancellationToken cancellationToken) =>
            await assignments.GradeAsync(LearningAccess.Id(user), assignmentId, studentId, request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());

        // ADR-004 L1.2: editors keep the topic packages and see which topics still lack content.
        // ADR-004 L2.4: the parent card. A child the parent may not follow answers 403 with a reason the panel shows.
        var parent = app.MapGroup(Prefix + "/parents/me/children").RequireAuthorization(LearningPolicies.Parent);
        parent.MapGet("/{studentId:guid}/overview", async (Guid studentId, ClaimsPrincipal user, ILearningParentAccess access, IStudy study,
            IStudentAssignments assignments, CancellationToken cancellationToken) =>
        {
            if (!await access.CanReadAsync(LearningAccess.Id(user), studentId, cancellationToken))
                return Results.Json(new { code = "ParentReadForbidden", message = "Bu öğrencinin maxöğren bilgilerini görme iznin yok." },
                    statusCode: StatusCodes.Status403Forbidden);
            return Results.Ok(new ParentLearningOverview(await study.GetReportAsync(studentId, cancellationToken),
                await assignments.AssignmentsAsync(studentId, cancellationToken)));
        });

        var editor = app.MapGroup(Prefix + "/editor").RequireAuthorization(LearningPolicies.Manager);
        // ADR-004 L5.3: a question's discrimination index from maxöğren's tests.
        editor.MapGet("/items/{contentId:guid}/discrimination", (Guid contentId, IMastery mastery, CancellationToken cancellationToken) =>
            mastery.DiscriminationAsync(contentId, cancellationToken));
        editor.MapGet("/reports", (bool? closed, string? reason, string? search, int? page, int? pageSize, ITeacherContent teacherContent,
            CancellationToken cancellationToken) => teacherContent.ReportsAsync(new ReportQuery(closed == true, reason, search, page, pageSize), cancellationToken));
        editor.MapPost("/reports/{reportId:guid}/close", async (Guid reportId, CloseReportRequest request, ClaimsPrincipal user,
            ITeacherContent teacherContent, CancellationToken cancellationToken) =>
            await teacherContent.CloseAsync(reportId, LearningAccess.Id(user), request, cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        editor.MapGet("/lessons", (ITopicPackages packages, CancellationToken cancellationToken) => packages.ListLessonsAsync(cancellationToken));
        editor.MapGet("/lessons/{lessonId:guid}", async (Guid lessonId, ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.GetLessonAsync(lessonId, cancellationToken) is { } page ? Results.Ok(page) : Results.NotFound());
        editor.MapGet("/topics/{topicId:guid}", (Guid topicId, ITopicPackages packages, CancellationToken cancellationToken) =>
            packages.GetTopicAsync(topicId, cancellationToken));
        editor.MapPut("/topics/{topicId:guid}/package", (Guid topicId, SavePackageRequest request, ClaimsPrincipal user, ITopicPackages packages,
            CancellationToken cancellationToken) => packages.SaveAsync(topicId, request, LearningAccess.Id(user), cancellationToken));
        editor.MapPost("/topics/{topicId:guid}/package/publish", async (Guid topicId, PackageActionRequest request, ClaimsPrincipal user,
            ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.PublishAsync(topicId, request.Revision, LearningAccess.Id(user), cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
        editor.MapPost("/topics/{topicId:guid}/package/unpublish", async (Guid topicId, PackageActionRequest request, ClaimsPrincipal user,
            ITopicPackages packages, CancellationToken cancellationToken) =>
            await packages.UnpublishAsync(topicId, request.Revision, LearningAccess.Id(user), cancellationToken) is { } view ? Results.Ok(view) : Results.NotFound());
    }

    private static readonly System.Text.Json.JsonSerializerOptions TutorJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>A tutor refusal before anything was sent: the status and the Turkish reason; null answers 404.</summary>
    private static async Task<IResult> Tutor<T>(Func<Task<T?>> call) where T : class
    {
        try { return await call() is { } value ? Results.Ok(value) : Results.NotFound(); }
        catch (TutorException exception) { return Results.Json(new { success = false, code = exception.Code, message = exception.Message }, statusCode: exception.Status); }
    }
}

public sealed record TutorConsentRequest(string? Version);
