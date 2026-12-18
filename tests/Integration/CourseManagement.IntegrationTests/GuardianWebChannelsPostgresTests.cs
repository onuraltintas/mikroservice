using CourseManagement.API;
using CourseManagement.Domain;
using CourseManagement.Infrastructure;
using EduPlatform.Shared.Contracts.Events.CourseManagement;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shared.IntegrationTests.Fixtures;

namespace CourseManagement.IntegrationTests;

// Veli planı Aşama 6 (18.12.2026): notices reach only children with guardian accounts, once, and a corrected mark tells no one;
// the payer alone sees the payments; conversations are deleted a year after their last message.
public sealed class GuardianWebChannelsPostgresTests
{
    [Fact]
    public async Task Notices_payer_view_and_message_retention_work_on_postgres()
    {
        var postgres = new PostgresFixture();
        await postgres.InitializeAsync();
        try
        {
            var options = new DbContextOptionsBuilder<CourseManagementDbContext>().UseNpgsql(postgres.ConnectionString).Options;
            await using (var migrate = new CourseManagementDbContext(options)) await migrate.Database.MigrateAsync();

            var now = DateTimeOffset.UtcNow;
            var guardianUser = Guid.NewGuid();
            var teacher = Guid.NewGuid();
            var owner = Guid.NewGuid();
            var workspace = Workspace.Create(Guid.NewGuid(), owner, "TEST Kurum", WorkspaceType.Institution);
            var child = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Ada", null, null, now);
            var noAccount = StudentRecord.Create(Guid.NewGuid(), workspace.Id, "TEST Hesapsız", null, null, now);
            var guardian = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "TEST Veli", "veli@ornek.test", null, now);
            guardian.LinkAccount(guardianUser, now);
            var plain = GuardianContact.Create(Guid.NewGuid(), workspace.Id, "TEST Diğer Veli", "diger@ornek.test", null, now);
            var link = StudentGuardianLink.Create(Guid.NewGuid(), workspace.Id, child.Id, guardian.Id, GuardianRelationship.Mother, now);
            var course = Course.Create(Guid.NewGuid(), workspace.Id, "TEST Matematik", "Matematik", now);
            var lesson = LessonSession.Create(Guid.NewGuid(), workspace.Id, course.Id, null, teacher, now.AddHours(-2), now.AddHours(-1), now.AddDays(-1));
            var assignment = CourseAssignment.Create(Guid.NewGuid(), workspace.Id, course.Id, null, child.Id, teacher, "TEST Ödev", null,
                now.AddDays(3), now.AddMinutes(-40));
            var otherAssignment = CourseAssignment.Create(Guid.NewGuid(), workspace.Id, course.Id, null, noAccount.Id, teacher, "TEST Ödev 2", null,
                now.AddDays(3), now.AddMinutes(-40));
            var agreement = FeeAgreement.Create(Guid.NewGuid(), workspace.Id, child.Id, course.Id, owner, FeeModel.MonthlyFixed, 1000m, null, null, null, now);
            var first = Installment.Create(Guid.NewGuid(), workspace.Id, agreement.Id, child.Id, "Ocak", 1000m, new DateOnly(2027, 1, 5), now);
            var cancelled = Installment.Create(Guid.NewGuid(), workspace.Id, agreement.Id, child.Id, "Yanlış", 300m, new DateOnly(2027, 1, 6), now);
            var payment = Payment.Create(Guid.NewGuid(), workspace.Id, child.Id, owner, PaymentMethod.Cash, 400m, now, "iç not");

            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Workspaces.Add(workspace);
                seed.Students.AddRange(child, noAccount);
                seed.Guardians.AddRange(guardian, plain);
                seed.StudentGuardianLinks.AddRange(link,
                    StudentGuardianLink.Create(Guid.NewGuid(), workspace.Id, noAccount.Id, plain.Id, GuardianRelationship.Father, now));
                seed.Courses.Add(course);
                seed.LessonSessions.Add(lesson);
                seed.AttendanceRecords.AddRange(
                    AttendanceRecord.Create(Guid.NewGuid(), workspace.Id, lesson.Id, child.Id, LessonAttendanceStatus.Absent, teacher, now.AddMinutes(-30)),
                    AttendanceRecord.Create(Guid.NewGuid(), workspace.Id, lesson.Id, noAccount.Id, LessonAttendanceStatus.Absent, teacher, now.AddMinutes(-30)));
                seed.Assignments.AddRange(assignment, otherAssignment);
                seed.AssignmentRecipients.AddRange(
                    CourseAssignmentRecipient.Create(Guid.NewGuid(), workspace.Id, assignment.Id, child.Id),
                    CourseAssignmentRecipient.Create(Guid.NewGuid(), workspace.Id, otherAssignment.Id, noAccount.Id));
                seed.FeeAgreements.Add(agreement);
                seed.Installments.AddRange(first, cancelled, Installment.CreateReversal(Guid.NewGuid(), cancelled, now));
                seed.Payments.Add(payment);
                seed.PaymentAllocations.Add(PaymentAllocation.Create(Guid.NewGuid(), workspace.Id, payment.Id, first.Id, 400m, now));
                await seed.SaveChangesAsync();
            }

            // Collecting twice keeps one notice per occasion, and only for the child whose guardian has an account.
            await using (var collect = new CourseManagementDbContext(options))
            {
                await CourseGuardianNoticeCollector.CollectAsync(collect, TimeSpan.FromMinutes(10), now, CancellationToken.None);
                await CourseGuardianNoticeCollector.CollectAsync(collect, TimeSpan.FromMinutes(10), now, CancellationToken.None);
            }
            await using (var read = new CourseManagementDbContext(options))
            {
                var notices = await read.GuardianNotices.AsNoTracking().ToListAsync();
                Assert.All(notices, item => Assert.Equal(child.Id, item.StudentId));
                Assert.Equal([CourseGuardianNoticeKind.AssignmentNew, CourseGuardianNoticeKind.Absence],
                    notices.Select(item => item.Kind).OrderBy(kind => kind).ToArray());
            }

            // The teacher corrects the absence before the notice is sent: only the homework notice goes out.
            await using (var correct = new CourseManagementDbContext(options))
            {
                var record = await correct.AttendanceRecords.SingleAsync(item => item.StudentId == child.Id);
                correct.AttendanceRecords.Remove(record);
                correct.AttendanceRecords.Add(AttendanceRecord.Create(Guid.NewGuid(), workspace.Id, lesson.Id, child.Id,
                    LessonAttendanceStatus.Present, teacher, now));
                await correct.SaveChangesAsync();
            }

            var services = new ServiceCollection();
            services.AddMassTransitTestHarness(configurator => configurator.UsingInMemory((context, bus) => bus.ConfigureEndpoints(context)));
            await using var provider = services.BuildServiceProvider(true);
            var harness = provider.GetRequiredService<ITestHarness>();
            await harness.Start();
            try
            {
                await using (var send = new CourseManagementDbContext(options))
                    Assert.Equal(1, await CourseGuardianNoticeSender.SendDueAsync(send, harness.Bus, now.AddMinutes(1), CancellationToken.None));
                var published = Assert.Single(harness.Published.Select<CourseManagementGuardianNoticeV1>().ToList());
                var message = published.Context.Message;
                Assert.Equal("AssignmentNew", message.Kind);
                Assert.Equal([guardianUser], message.RecipientUserIds);
                Assert.Contains("TEST Ada", message.Body);

                await using var after = new CourseManagementDbContext(options);
                var statuses = await after.GuardianNotices.AsNoTracking().Select(item => new { item.Kind, item.Status }).ToListAsync();
                Assert.Contains(statuses, item => item.Kind == CourseGuardianNoticeKind.Absence && item.Status == CourseGuardianNoticeStatus.Skipped);
                Assert.Contains(statuses, item => item.Kind == CourseGuardianNoticeKind.AssignmentNew && item.Status == CourseGuardianNoticeStatus.Sent);
            }
            finally
            {
                await harness.Stop();
            }

            // The payer mark opens the payments; reversed entries and notes stay out.
            await using (var read = new CourseManagementDbContext(options))
            {
                var before = await GuardianPanelEndpoints.ChildAsync(read, guardianUser, child.Id, CancellationToken.None);
                Assert.False(before!.IsPayer);
            }
            await using (var mark = new CourseManagementDbContext(options))
            {
                (await mark.StudentGuardianLinks.SingleAsync(item => item.Id == link.Id)).SetPayer(true);
                await mark.SaveChangesAsync();
            }
            await using (var read = new CourseManagementDbContext(options))
            {
                var payer = await GuardianPanelEndpoints.ChildAsync(read, guardianUser, child.Id, CancellationToken.None);
                Assert.True(payer!.IsPayer);
                var finance = await GuardianPanelEndpoints.FinanceAsync(read, payer, CancellationToken.None);
                Assert.Equal((1000m, 400m, 600m), (finance.TotalCharges, finance.TotalPayments, finance.Balance));
                var installment = Assert.Single(finance.Installments);
                Assert.Equal((first.Id, 600m), (installment.Id, installment.RemainingAmount));
                Assert.Equal(("Cash", 400m), (Assert.Single(finance.Payments).Method, finance.Payments[0].Amount));
            }

            // A conversation is deleted, with its messages and files, a year after its last message; a newer one stays.
            var old = CourseConversation.Create(Guid.NewGuid(), workspace.Id, CourseConversationKind.InstitutionGuardian, child.Id, guardian.Id, null,
                now.AddDays(-400));
            var oldMessage = CourseMessage.Create(Guid.NewGuid(), old, CourseMessageSide.Staff, owner, "Eski", now.AddDays(-400));
            old.Record(oldMessage);
            var recent = CourseConversation.Create(Guid.NewGuid(), workspace.Id, CourseConversationKind.TeacherGuardian, child.Id, guardian.Id, teacher,
                now.AddDays(-10));
            var recentMessage = CourseMessage.Create(Guid.NewGuid(), recent, CourseMessageSide.Guardian, guardianUser, "Yeni", now.AddDays(-10));
            recent.Record(recentMessage);
            var fileId = Guid.NewGuid();
            await using (var seed = new CourseManagementDbContext(options))
            {
                seed.Conversations.AddRange(old, recent);
                seed.Messages.AddRange(oldMessage, recentMessage);
                seed.MessageAttachments.Add(CourseMessageAttachment.Create(fileId, oldMessage, "eski.pdf", "application/pdf", 100, "abc",
                    CourseMessageAttachment.KeyFor(workspace.Id, old.Id, fileId), now.AddDays(-400)));
                await seed.SaveChangesAsync();
            }
            await using (var clean = new CourseManagementDbContext(options))
                Assert.Equal(1, await CourseMessageRetention.DeleteExpiredAsync(clean, now.AddDays(-365), now, CancellationToken.None));
            await using (var read = new CourseManagementDbContext(options))
            {
                Assert.Equal([recent.Id], await read.Conversations.Select(item => item.Id).ToListAsync());
                Assert.Equal([recentMessage.Id], await read.Messages.Select(item => item.Id).ToListAsync());
                Assert.Empty(await read.MessageAttachments.ToListAsync());
                Assert.True(await read.AttachmentCleanupRequests.AnyAsync());
            }
        }
        finally
        {
            await postgres.DisposeAsync();
        }
    }
}
