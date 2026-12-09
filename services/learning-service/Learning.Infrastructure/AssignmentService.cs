using EduPlatform.Shared.Kernel.Exceptions;
using Learning.Application;
using Learning.Domain;
using Microsoft.EntityFrameworkCore;

namespace Learning.Infrastructure;

/// <summary>
/// ADR-004 L2.1–L2.2: classes joined with a code and assignments of topic-package items. A teacher sees and changes only
/// their own classes; a student only their own work. The test answers stay in the test sessions; an assignment adds up
/// the sessions solved for it.
/// </summary>
public sealed class AssignmentService(LearningDbContext db, ICurriculumTree curriculum, TestService tests, TimeProvider clock, ILearningNotifier notifier)
    : ITeacherAssignments, IStudentAssignments
{
    public const int MaxClassesPerTeacher = 200;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---- teacher: what to pick from ----

    public async Task<IReadOnlyList<CurriculumLessonInfo>> LessonsAsync(CancellationToken cancellationToken)
    {
        var withPackages = await db.Packages.AsNoTracking().Where(package => package.Status == PackageStatus.Published)
            .Select(package => package.LessonId).Distinct().ToListAsync(cancellationToken);
        return (await curriculum.ListLessonsAsync(cancellationToken)).Where(lesson => lesson.IsActive && withPackages.Contains(lesson.Id))
            .OrderBy(lesson => lesson.Grade ?? 99).ThenBy(lesson => lesson.ExamCode ?? "").ThenBy(lesson => lesson.Name, StringComparer.Create(new("tr-TR"), true))
            .ToArray();
    }

    public async Task<TeacherLesson?> LessonAsync(Guid lessonId, CancellationToken cancellationToken)
    {
        if (await curriculum.GetLessonAsync(lessonId, cancellationToken) is not { } tree) return null;
        var packages = await db.Packages.AsNoTracking().Include(package => package.Items)
            .Where(package => package.LessonId == lessonId && package.Status == PackageStatus.Published).ToListAsync(cancellationToken);
        var byTopic = packages.ToDictionary(package => package.TopicId);
        var units = tree.Units.ToDictionary(unit => unit.Id);
        var topics = tree.Topics.Where(topic => topic.IsActive && byTopic.ContainsKey(topic.Id))
            .OrderBy(topic => units.TryGetValue(topic.UnitId, out var unit) ? unit.Order : int.MaxValue).ThenBy(topic => topic.Order)
            .Select(topic => new TeacherTopic(topic.Id, topic.Name, units.TryGetValue(topic.UnitId, out var unit) ? unit.Name : "",
                byTopic[topic.Id].Items.OrderBy(item => item.SortOrder).Select(item => new TeacherTopicItem(item.Id, item.ContentId, item.ContentType,
                    item.Title, item.Role, PackageRules.RoleName(item.Role))).ToArray()))
            .ToArray();
        return new TeacherLesson(tree.Lesson, topics);
    }

    // ---- teacher: classes ----

    public async Task<IReadOnlyList<ClassView>> ClassesAsync(Guid ownerId, CancellationToken cancellationToken) =>
        await db.Classes.AsNoTracking().Where(item => item.OwnerId == ownerId).OrderBy(item => item.ArchivedAt != null).ThenBy(item => item.Name)
            .Select(item => new ClassView(item.Id, item.Name, item.Code, db.ClassMembers.Count(member => member.ClassId == item.Id), item.CreatedAt, item.ArchivedAt))
            .ToListAsync(cancellationToken);

    public async Task<ClassView> CreateClassAsync(Guid ownerId, string product, ClassRequest request, CancellationToken cancellationToken)
    {
        if (await db.Classes.CountAsync(item => item.OwnerId == ownerId, cancellationToken) >= MaxClassesPerTeacher)
            throw new BusinessRuleException("Learning.ClassLimit", $"En çok {MaxClassesPerTeacher} sınıf açılabilir.");
        var created = LearningClass.Create(ownerId, product, request.Name, Now);
        db.Classes.Add(created);
        await SaveUniqueAsync(created, cancellationToken);
        return new ClassView(created.Id, created.Name, created.Code, 0, created.CreatedAt, null);
    }

    public async Task<ClassView?> RenameClassAsync(Guid ownerId, Guid classId, ClassRequest request, CancellationToken cancellationToken)
    {
        if (await OwnClass(ownerId, classId, cancellationToken) is not { } found) return null;
        found.Rename(request.Name);
        await db.SaveChangesAsync(cancellationToken);
        return await ClassViewAsync(found, cancellationToken);
    }

    public async Task<ClassView?> NewCodeAsync(Guid ownerId, Guid classId, CancellationToken cancellationToken)
    {
        if (await OwnClass(ownerId, classId, cancellationToken) is not { } found) return null;
        found.NewJoinCode();
        await SaveUniqueAsync(found, cancellationToken);
        return await ClassViewAsync(found, cancellationToken);
    }

    public async Task<bool> ArchiveClassAsync(Guid ownerId, Guid classId, CancellationToken cancellationToken)
    {
        if (await OwnClass(ownerId, classId, cancellationToken) is not { } found) return false;
        found.Archive(Now);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<MemberView>?> MembersAsync(Guid ownerId, Guid classId, CancellationToken cancellationToken)
    {
        if (await OwnClass(ownerId, classId, cancellationToken) is null) return null;
        return await db.ClassMembers.AsNoTracking().Where(member => member.ClassId == classId).OrderBy(member => member.DisplayName)
            .Select(member => new MemberView(member.StudentId, member.DisplayName, member.JoinedAt)).ToListAsync(cancellationToken);
    }

    public async Task<bool> RemoveMemberAsync(Guid ownerId, Guid classId, Guid studentId, CancellationToken cancellationToken)
    {
        if (await OwnClass(ownerId, classId, cancellationToken) is null) return false;
        return await db.ClassMembers.Where(member => member.ClassId == classId && member.StudentId == studentId).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    // ---- teacher: assignments ----

    public async Task<Paged<AssignmentView>> AssignmentsAsync(Guid ownerId, AssignmentQuery filter, CancellationToken cancellationToken)
    {
        var query = db.Assignments.AsNoTracking().Where(item => item.OwnerId == ownerId);
        if (filter.ClassId is { } id) query = query.Where(item => item.ClassId == id);
        if (filter.Status is { } status) query = query.Where(item => item.Status == status);
        if (Paging.Pattern(filter.Search) is { } pattern) query = query.Where(item => EF.Functions.ILike(item.Title.Replace("İ", "i").Replace("I", "i").Replace("ı", "i"), pattern, "\\"));
        var (page, size) = Paging.Clamp(filter.Page, filter.PageSize);
        var total = await query.CountAsync(cancellationToken);
        var list = await query.Include(item => item.Items).OrderByDescending(item => item.DueAt).ThenBy(item => item.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
        var views = new List<AssignmentView>();
        foreach (var item in list) views.Add(await ViewAsync(item, cancellationToken));
        return new Paged<AssignmentView>(views, total, page, size);
    }

    public async Task<AssignmentView?> CreateAsync(Guid ownerId, AssignmentRequest request, CancellationToken cancellationToken)
    {
        if (await OwnClass(ownerId, request.ClassId, cancellationToken) is not { ArchivedAt: null }) return null;
        var assignment = Assignment.Create(request.ClassId, ownerId, Now);
        await ApplyAsync(assignment, request, cancellationToken);
        db.Assignments.Add(assignment);
        db.AssignmentItems.AddRange(assignment.Items);
        await db.SaveChangesAsync(cancellationToken);
        return await ViewAsync(assignment, cancellationToken);
    }

    public async Task<AssignmentView?> EditAsync(Guid ownerId, Guid assignmentId, AssignmentRequest request, CancellationToken cancellationToken)
    {
        if (await OwnAssignment(ownerId, assignmentId, cancellationToken) is not { } assignment) return null;
        if (request.ClassId != assignment.ClassId) throw new BusinessRuleException("Learning.AssignmentClass", "Ödevin sınıfı değiştirilemez.");
        var old = assignment.Items.ToArray();
        await ApplyAsync(assignment, request, cancellationToken);
        db.AssignmentItems.RemoveRange(old);
        db.AssignmentItems.AddRange(assignment.Items);
        await db.SaveChangesAsync(cancellationToken);
        return await ViewAsync(assignment, cancellationToken);
    }

    public async Task<AssignmentView?> PublishAsync(Guid ownerId, Guid assignmentId, CancellationToken cancellationToken)
    {
        if (await OwnAssignment(ownerId, assignmentId, cancellationToken) is not { } assignment) return null;
        var members = await db.ClassMembers.AsNoTracking().Where(member => member.ClassId == assignment.ClassId).Select(member => member.StudentId)
            .ToListAsync(cancellationToken);
        var students = assignment.AllMembers ? members : await PickedAsync(assignment.Id, cancellationToken);
        assignment.Publish(Now);
        foreach (var student in students.Where(members.Contains).Distinct())
            if (!await db.AssignmentRecipients.AnyAsync(row => row.AssignmentId == assignment.Id && row.StudentId == student, cancellationToken))
                db.AssignmentRecipients.Add(AssignmentRecipient.Assign(assignment.Id, student, Now));
        await db.SaveChangesAsync(cancellationToken);
        var recipients = students.Where(members.Contains).Distinct().ToArray();
        await notifier.NotifyAsync(recipients, "assignment", "Yeni ödev: " + assignment.Title,
            $"Son gün {Turkish(assignment.DueAt)}. Ödevlerim'den açabilirsin.", $"/odev/{assignment.Id}", cancellationToken);
        return await ViewAsync(assignment, cancellationToken);
    }

    public async Task<AssignmentView?> CloseAsync(Guid ownerId, Guid assignmentId, CancellationToken cancellationToken)
    {
        if (await OwnAssignment(ownerId, assignmentId, cancellationToken) is not { } assignment) return null;
        assignment.Close();
        await db.SaveChangesAsync(cancellationToken);
        return await ViewAsync(assignment, cancellationToken);
    }

    public async Task<AssignmentReport?> ReportAsync(Guid ownerId, Guid assignmentId, CancellationToken cancellationToken)
    {
        var assignment = await db.Assignments.AsNoTracking().Include(item => item.Items)
            .FirstOrDefaultAsync(item => item.Id == assignmentId && item.OwnerId == ownerId, cancellationToken);
        if (assignment is null) return null;
        var rows = await RecipientRowsAsync(assignment, null, cancellationToken);
        var graded = rows.Where(row => row.Percent is not null).ToArray();
        return new AssignmentReport(await ViewAsync(assignment, cancellationToken), rows,
            graded.Length == 0 ? null : Math.Round(graded.Average(row => row.Percent!.Value), 1));
    }

    public async Task<StudentWork?> WorkAsync(Guid ownerId, Guid assignmentId, Guid studentId, CancellationToken cancellationToken)
    {
        var assignment = await db.Assignments.AsNoTracking().Include(item => item.Items)
            .FirstOrDefaultAsync(item => item.Id == assignmentId && item.OwnerId == ownerId, cancellationToken);
        if (assignment is null) return null;
        var row = (await RecipientRowsAsync(assignment, studentId, cancellationToken)).FirstOrDefault();
        if (row is null) return null;
        var answers = await (from answer in db.TestAnswers.AsNoTracking()
                             join session in db.TestSessions.AsNoTracking() on answer.SessionId equals session.Id
                             where session.AssignmentId == assignmentId && session.StudentId == studentId
                             orderby session.StartedAt, answer.Index
                             select new GradingAnswer(session.Id, answer.Index, answer.ContentId, answer.VersionNo, answer.Outcome,
                                 answer.Score ?? 0, answer.Max ?? answer.Points ?? 1, answer.ResponseJson)).ToListAsync(cancellationToken);
        return new StudentWork(row, answers);
    }

    public async Task<RecipientRow?> GradeAsync(Guid ownerId, Guid assignmentId, Guid studentId, GradeRequest request, CancellationToken cancellationToken)
    {
        if (await OwnAssignment(ownerId, assignmentId, cancellationToken) is not { } assignment) return null;
        var recipient = await db.AssignmentRecipients.FirstOrDefaultAsync(row => row.AssignmentId == assignmentId && row.StudentId == studentId, cancellationToken);
        if (recipient is null) return null;
        var sessions = await db.TestSessions.Include(session => session.Answers)
            .Where(session => session.AssignmentId == assignmentId && session.StudentId == studentId).ToListAsync(cancellationToken);
        foreach (var grade in request.Answers ?? Array.Empty<AnswerGrade>())
        {
            var answer = sessions.FirstOrDefault(session => session.Id == grade.SessionId)?.Answers.FirstOrDefault(item => item.Index == grade.Index)
                ?? throw new BusinessRuleException("Learning.AnswerMissing", "Puanlanacak cevap bulunamadı.");
            answer.GradeManually(grade.Score);
        }
        foreach (var session in sessions) session.Recount();
        if (sessions.Any(session => session.NeedsManual))
            throw new BusinessRuleException("Learning.GradingIncomplete", "Puanlanmamış açık uçlu cevap kaldı. Hepsini puanlayın.");
        recipient.Grade(sessions.Sum(session => session.Score), Math.Max(sessions.Sum(session => session.Max), 0), request.Note, Now);
        await db.SaveChangesAsync(cancellationToken);
        await notifier.NotifyAsync([studentId], "assignment-graded", "Ödevin değerlendirildi: " + assignment.Title,
            recipient.Percent is { } percent ? $"Başarın %{Math.Round(percent)}." : "Öğretmeninin notunu ödevde görebilirsin.", $"/odev/{assignment.Id}", cancellationToken);
        return (await RecipientRowsAsync(assignment, studentId, cancellationToken)).FirstOrDefault();
    }

    // ---- student ----

    public async Task<StudentClassView> JoinAsync(Guid studentId, string displayName, JoinClassRequest request, CancellationToken cancellationToken)
    {
        var code = LearningClass.NormalizeCode(request.Code);
        var found = code.Length == 8 ? await db.Classes.FirstOrDefaultAsync(item => item.Code == code && item.ArchivedAt == null, cancellationToken) : null;
        if (found is null) throw new BusinessRuleException("Learning.ClassCode", "Bu kodla bir sınıf bulunamadı. Kodu öğretmeninden tekrar iste.");
        var member = await db.ClassMembers.AsNoTracking().FirstOrDefaultAsync(row => row.ClassId == found.Id && row.StudentId == studentId, cancellationToken);
        if (member is not null) return new StudentClassView(found.Id, found.Name, member.JoinedAt);
        if (await db.ClassMembers.CountAsync(row => row.ClassId == found.Id, cancellationToken) >= LearningClass.MaxMembers)
            throw new BusinessRuleException("Learning.ClassFull", "Bu sınıf dolu. Öğretmenine haber ver.");
        var joined = ClassMember.Join(found.Id, studentId, displayName, Now);
        db.ClassMembers.Add(joined);
        // The class's open assignments for everyone reach the new student too.
        var open = await db.Assignments.Where(item => item.ClassId == found.Id && item.AllMembers && item.Status == AssignmentStatus.Published)
            .Select(item => item.Id).ToListAsync(cancellationToken);
        foreach (var id in open) db.AssignmentRecipients.Add(AssignmentRecipient.Assign(id, studentId, Now));
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { throw new BusinessRuleException("Learning.ClassJoin", "Sınıfa zaten katıldın. Sayfayı yenile."); }
        return new StudentClassView(found.Id, found.Name, joined.JoinedAt);
    }

    public async Task<IReadOnlyList<StudentClassView>> MyClassesAsync(Guid studentId, CancellationToken cancellationToken) =>
        await (from member in db.ClassMembers.AsNoTracking()
               join item in db.Classes.AsNoTracking() on member.ClassId equals item.Id
               where member.StudentId == studentId && item.ArchivedAt == null
               orderby item.Name
               select new StudentClassView(item.Id, item.Name, member.JoinedAt)).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MyAssignmentRow>> AssignmentsAsync(Guid studentId, CancellationToken cancellationToken)
    {
        var recipients = await db.AssignmentRecipients.AsNoTracking().Where(row => row.StudentId == studentId).ToListAsync(cancellationToken);
        var ids = recipients.Select(row => row.AssignmentId).ToArray();
        var assignments = await db.Assignments.AsNoTracking().Include(item => item.Items)
            .Where(item => ids.Contains(item.Id) && item.Status != AssignmentStatus.Draft).OrderBy(item => item.DueAt).Take(500).ToListAsync(cancellationToken);
        var classIds = assignments.Select(item => item.ClassId).Distinct().ToArray();
        var names = await db.Classes.AsNoTracking().Where(item => classIds.Contains(item.Id)).ToDictionaryAsync(item => item.Id, item => item.Name, cancellationToken);
        var result = new List<MyAssignmentRow>();
        foreach (var assignment in assignments)
            result.Add(MyRow(assignment, recipients.First(row => row.AssignmentId == assignment.Id), names.GetValueOrDefault(assignment.ClassId, ""),
                await DoneAsync(studentId, assignment, cancellationToken)));
        return result;
    }

    public async Task<MyAssignment?> AssignmentAsync(Guid studentId, Guid assignmentId, CancellationToken cancellationToken)
    {
        if (await MineAsync(studentId, assignmentId, cancellationToken) is not { } mine) return null;
        var (assignment, recipient, className) = mine;
        var sessions = await db.TestSessions.AsNoTracking().Where(session => session.AssignmentId == assignmentId && session.StudentId == studentId)
            .ToListAsync(cancellationToken);
        var ids = assignment.Items.Select(item => item.PackageItemId).ToArray();
        var studied = await db.StudyRecords.AsNoTracking()
            .Where(row => row.StudentId == studentId && ids.Contains(row.PackageItemId) && row.CompletedAt != null)
            .Select(row => row.PackageItemId).ToListAsync(cancellationToken);
        var items = assignment.Items.OrderBy(item => item.Order).Select(item =>
        {
            var session = sessions.Where(row => row.PackageItemId == item.PackageItemId).OrderByDescending(row => row.StartedAt).FirstOrDefault();
            var done = item.IsTest ? session?.Status == TestStatus.Submitted : studied.Contains(item.PackageItemId);
            return new MyAssignmentItem(item.Id, item.PackageItemId, item.TopicId, item.ContentType, item.Title, item.Role, PackageRules.RoleName(item.Role),
                item.IsTest, done, session?.Id, session?.Status == TestStatus.Submitted ? session.Percent : null);
        }).ToArray();
        return new MyAssignment(MyRow(assignment, recipient, className, items.Count(item => item.Done)), assignment.Instructions, recipient.TeacherNote, items);
    }

    public async Task<TestSessionView?> StartTestAsync(Guid studentId, Guid assignmentId, Guid assignmentItemId, CancellationToken cancellationToken)
    {
        if (await MineAsync(studentId, assignmentId, cancellationToken) is not { } mine) return null;
        var (assignment, recipient, _) = mine;
        var item = assignment.Items.FirstOrDefault(row => row.Id == assignmentItemId);
        if (item is null || !item.IsTest) return null;
        if (recipient.Status != RecipientStatus.Assigned) throw new BusinessRuleException("Learning.AssignmentSubmitted", "Ödevi teslim ettin; testler artık değişmez.");
        if (!assignment.IsOpenFor(Now)) throw new BusinessRuleException("Learning.AssignmentClosed", "Bu ödev şu anda çözülemiyor.");
        return await tests.StartAsync(studentId, item.PackageItemId, assignmentId, cancellationToken);
    }

    public async Task<MyAssignmentRow?> SubmitAsync(Guid studentId, Guid assignmentId, CancellationToken cancellationToken)
    {
        if (await MineAsync(studentId, assignmentId, cancellationToken) is not { } mine) return null;
        var (assignment, _, className) = mine;
        if (!assignment.IsOpenFor(Now)) throw new BusinessRuleException("Learning.AssignmentClosed", "Bu ödevin teslim süresi geçti.");
        // A test left open is submitted with the assignment.
        var open = await db.TestSessions.AsNoTracking()
            .Where(session => session.AssignmentId == assignmentId && session.StudentId == studentId && session.Status == TestStatus.InProgress)
            .Select(session => session.Id).ToListAsync(cancellationToken);
        foreach (var id in open) await tests.SubmitAsync(studentId, id, cancellationToken);

        var sessions = await db.TestSessions.AsNoTracking()
            .Where(session => session.AssignmentId == assignmentId && session.StudentId == studentId && session.Status == TestStatus.Submitted)
            .ToListAsync(cancellationToken);
        var recipient = await db.AssignmentRecipients.FirstAsync(row => row.AssignmentId == assignmentId && row.StudentId == studentId, cancellationToken);
        recipient.Submit(sessions.Sum(session => session.Score), sessions.Sum(session => session.Max), sessions.Any(session => session.NeedsManual),
            assignment.DueAt, Now);
        await db.SaveChangesAsync(cancellationToken);
        return MyRow(assignment, recipient, className, await DoneAsync(studentId, assignment, cancellationToken));
    }

    // ---- helpers ----

    private async Task ApplyAsync(Assignment assignment, AssignmentRequest request, CancellationToken cancellationToken)
    {
        var ids = (request.PackageItemIds ?? Array.Empty<Guid>()).Distinct().ToArray();
        var found = await (from item in db.PackageItems.AsNoTracking()
                           join package in db.Packages.AsNoTracking() on item.PackageId equals package.Id
                           where ids.Contains(item.Id) && package.Status == PackageStatus.Published
                           select new { Item = item, package.TopicId }).ToListAsync(cancellationToken);
        if (found.Count != ids.Length)
            throw new BusinessRuleException("Learning.AssignmentContent", "Seçilen içeriklerden biri artık yayında değil. Listeyi yenileyin.");
        var byId = found.ToDictionary(row => row.Item.Id);
        assignment.Edit(request.Title, request.Instructions, Utc(request.AvailableFrom), Utc(request.DueAt)!.Value, request.AllowLate, request.StudentIds is null,
            ids.Select(id => AssignmentItem.From(byId[id].Item, byId[id].TopicId)).ToArray(), Now);
        if (request.StudentIds is { } students)
        {
            var members = await db.ClassMembers.AsNoTracking().Where(member => member.ClassId == assignment.ClassId).Select(member => member.StudentId)
                .ToListAsync(cancellationToken);
            if (students.Count == 0 || students.Any(student => !members.Contains(student)))
                throw new BusinessRuleException("Learning.AssignmentStudents", "Öğrenciler sınıfın üyelerinden seçilmelidir.");
            // The picked students are kept as recipients right away; publishing makes the assignment visible to them.
            await db.AssignmentRecipients.Where(row => row.AssignmentId == assignment.Id).ExecuteDeleteAsync(cancellationToken);
            foreach (var student in students.Distinct()) db.AssignmentRecipients.Add(AssignmentRecipient.Assign(assignment.Id, student, Now));
        }
    }

    /// <summary>"12 Ara 2026 18:00" in Turkey's time.</summary>
    internal static string Turkish(DateTime utc)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone)
            .ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
    }

    /// <summary>ADR-004 L2.4: one notice a day before the due time to the students who have not handed in.</summary>
    public async Task<int> RemindAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var soon = now.AddHours(24);
        var due = await (from recipient in db.AssignmentRecipients
                         join assignment in db.Assignments on recipient.AssignmentId equals assignment.Id
                         where assignment.Status == AssignmentStatus.Published && recipient.Status == RecipientStatus.Assigned
                             && recipient.ReminderSentAt == null && assignment.DueAt > now && assignment.DueAt <= soon
                         select new { recipient, assignment.Id, assignment.Title, assignment.DueAt }).Take(500).ToListAsync(cancellationToken);
        foreach (var group in due.GroupBy(row => row.Id))
        {
            var first = group.First();
            await notifier.NotifyAsync(group.Select(row => row.recipient.StudentId).ToArray(), "assignment-due", "Son gün yaklaşıyor: " + first.Title,
                $"Teslim {Turkish(first.DueAt)}.", $"/odev/{first.Id}", cancellationToken);
            foreach (var row in group) row.recipient.Reminded(now);
        }
        await db.SaveChangesAsync(cancellationToken);
        return due.Count;
    }

    private static DateTime? Utc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } utc => utc,
        { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
        { } unspecified => DateTime.SpecifyKind(unspecified, DateTimeKind.Utc)
    };

    private async Task<IReadOnlyList<Guid>> PickedAsync(Guid assignmentId, CancellationToken cancellationToken) =>
        await db.AssignmentRecipients.AsNoTracking().Where(row => row.AssignmentId == assignmentId).Select(row => row.StudentId).ToListAsync(cancellationToken);

    private async Task<(Assignment Assignment, AssignmentRecipient Recipient, string ClassName)?> MineAsync(Guid studentId, Guid assignmentId,
        CancellationToken cancellationToken)
    {
        var recipient = await db.AssignmentRecipients.AsNoTracking()
            .FirstOrDefaultAsync(row => row.StudentId == studentId && row.AssignmentId == assignmentId, cancellationToken);
        if (recipient is null) return null;
        var assignment = await db.Assignments.AsNoTracking().Include(item => item.Items)
            .FirstOrDefaultAsync(item => item.Id == assignmentId && item.Status != AssignmentStatus.Draft, cancellationToken);
        if (assignment is null) return null;
        var className = await db.Classes.AsNoTracking().Where(item => item.Id == assignment.ClassId).Select(item => item.Name).FirstOrDefaultAsync(cancellationToken) ?? "";
        return (assignment, recipient, className);
    }

    private async Task<int> DoneAsync(Guid studentId, Assignment assignment, CancellationToken cancellationToken)
    {
        var tests = assignment.Items.Where(item => item.IsTest).Select(item => item.PackageItemId).ToArray();
        var content = assignment.Items.Where(item => !item.IsTest).Select(item => item.PackageItemId).ToArray();
        var testsDone = await db.TestSessions.AsNoTracking()
            .Where(session => session.AssignmentId == assignment.Id && session.StudentId == studentId && session.Status == TestStatus.Submitted
                && tests.Contains(session.PackageItemId))
            .Select(session => session.PackageItemId).Distinct().CountAsync(cancellationToken);
        var contentDone = await db.StudyRecords.AsNoTracking()
            .CountAsync(row => row.StudentId == studentId && content.Contains(row.PackageItemId) && row.CompletedAt != null, cancellationToken);
        return testsDone + contentDone;
    }

    private async Task<IReadOnlyList<RecipientRow>> RecipientRowsAsync(Assignment assignment, Guid? onlyStudent, CancellationToken cancellationToken)
    {
        var query = from recipient in db.AssignmentRecipients.AsNoTracking()
                    join member in db.ClassMembers.AsNoTracking() on new { recipient.StudentId, ClassId = assignment.ClassId } equals new { member.StudentId, member.ClassId } into joined
                    from member in joined.DefaultIfEmpty()
                    where recipient.AssignmentId == assignment.Id
                    select new { recipient, Name = member != null ? member.DisplayName : "Ayrılan öğrenci" };
        if (onlyStudent is { } id) query = query.Where(row => row.recipient.StudentId == id);
        var rows = await query.ToListAsync(cancellationToken);
        var result = new List<RecipientRow>();
        foreach (var row in rows.OrderBy(row => row.Name, StringComparer.Create(new("tr-TR"), true)))
        {
            var r = row.recipient;
            result.Add(new RecipientRow(r.StudentId, row.Name, r.Status, r.SubmittedAt, r.Late, r.Score, r.Max, r.Percent, r.NeedsGrading, r.TeacherNote,
                await DoneAsync(r.StudentId, assignment, cancellationToken)));
        }
        return result;
    }

    private static MyAssignmentRow MyRow(Assignment assignment, AssignmentRecipient recipient, string className, int done) =>
        new(assignment.Id, assignment.Title, className, assignment.AvailableFrom, assignment.DueAt, assignment.AllowLate, recipient.Status,
            recipient.SubmittedAt, recipient.Late, recipient.Percent, recipient.NeedsGrading, assignment.Items.Count, done,
            assignment.Status == AssignmentStatus.Published && recipient.Status == RecipientStatus.Assigned);

    private async Task<AssignmentView> ViewAsync(Assignment assignment, CancellationToken cancellationToken)
    {
        var className = await db.Classes.AsNoTracking().Where(item => item.Id == assignment.ClassId).Select(item => item.Name).FirstOrDefaultAsync(cancellationToken) ?? "";
        var recipients = db.AssignmentRecipients.AsNoTracking().Where(row => row.AssignmentId == assignment.Id);
        var all = await recipients.CountAsync(cancellationToken);
        var submitted = await recipients.CountAsync(row => row.Status != RecipientStatus.Assigned, cancellationToken);
        var grading = await recipients.CountAsync(row => row.NeedsGrading, cancellationToken);
        return new AssignmentView(assignment.Id, assignment.ClassId, className, assignment.Title, assignment.Instructions, assignment.AvailableFrom,
            assignment.DueAt, assignment.AllowLate, assignment.AllMembers, assignment.Status, assignment.CreatedAt, assignment.PublishedAt,
            assignment.Items.OrderBy(item => item.Order).Select(item => new AssignmentItemView(item.Id, item.Order, item.PackageItemId, item.TopicId,
                item.ContentId, item.ContentType, item.Title, item.Role, PackageRules.RoleName(item.Role), item.IsTest)).ToArray(),
            all, submitted, grading);
    }

    private async Task<ClassView> ClassViewAsync(LearningClass item, CancellationToken cancellationToken) =>
        new(item.Id, item.Name, item.Code, await db.ClassMembers.CountAsync(member => member.ClassId == item.Id, cancellationToken), item.CreatedAt, item.ArchivedAt);

    private Task<LearningClass?> OwnClass(Guid ownerId, Guid classId, CancellationToken cancellationToken) =>
        db.Classes.FirstOrDefaultAsync(item => item.Id == classId && item.OwnerId == ownerId, cancellationToken);

    private Task<Assignment?> OwnAssignment(Guid ownerId, Guid assignmentId, CancellationToken cancellationToken) =>
        db.Assignments.Include(item => item.Items).FirstOrDefaultAsync(item => item.Id == assignmentId && item.OwnerId == ownerId, cancellationToken);

    /// <summary>A join code is unique; on the rare clash a new one is drawn.</summary>
    private async Task SaveUniqueAsync(LearningClass item, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
                item.NewJoinCode();
            }
        }
    }
}
