using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.Messaging;
using Coaching.Infrastructure.Reminders;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.API.IntegrationTests;

// User decision 17.12.2026: an assignment not handed in on time is announced once for the parents, in the morning.
public sealed partial class CoachingReminderTests
{
    [Fact]
    public async Task OverdueAssignmentIsAnnouncedOncePerDueDateFromNineAndOnlyWhenRecent()
    {
        // 05:00 UTC is 08:00 in Istanbul.
        var clock = new Clock { Now = new(DateTime.UtcNow.Date.AddDays(10).AddHours(5), TimeSpan.Zero) }; var start = clock.Now.UtcDateTime;
        var teacher = Guid.NewGuid(); var late = Guid.NewGuid(); var done = Guid.NewGuid();
        await using var provider = Services().BuildServiceProvider(); await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachingDbContext>(); await db.Database.EnsureDeletedAsync(); await db.Database.MigrateAsync();
        try
        {
            var missed = Assignment.Create(teacher, "Çarpanlar testi", start.AddHours(-8)); missed.AssignToStudents([late, done]); missed.SubmitAssignment(done);
            var old = Assignment.Create(teacher, "Eski ödev", start.AddDays(-5)); old.AssignToStudents([late]);
            var cancelled = Assignment.Create(teacher, "İptal", start.AddHours(-8)); cancelled.AssignToStudents([late]); cancelled.Cancel();
            db.AddRange(missed, old, cancelled); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var processor = new CoachingReminderProcessor(db, new MassTransitCoachingEventPublisher(scope.ServiceProvider.GetRequiredService<IPublishEndpoint>()), clock);

            Assert.Equal(0, await processor.ProcessAsync());
            clock.Now = clock.Now.AddHours(1);
            Assert.Equal(1, await processor.ProcessAsync());
            var receipt = Assert.Single(await db.CoachingReminderReceipts.AsNoTracking().ToListAsync());
            Assert.Equal(("AssignmentOverdue", late, missed.Id), (receipt.Kind, receipt.RecipientUserId, receipt.SourceId));
            var message = Assert.Single(await db.Set<OutboxMessage>().AsNoTracking().ToListAsync());
            Assert.Contains("AssignmentOverdueEvent", message.MessageType); Assert.Contains("Çarpanlar testi", message.Body);
            Assert.Equal(0, await processor.ProcessAsync());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
