using Coaching.Application.Authorization;
using Coaching.Application.Interfaces;
using Coaching.Domain.Entities;
using Coaching.Infrastructure.Data;
using Coaching.Infrastructure.Messaging;
using Coaching.Infrastructure.StudyPlanning;
using Coaching.Infrastructure.Privacy;
using EduPlatform.Shared.Contracts.Events.Privacy;
using EduPlatform.Shared.Security.Interfaces;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Shared.IntegrationTests.Fixtures;
using System.Security.Claims;

namespace Identity.API.IntegrationTests;

[Collection("Database")]
public sealed class CoachingStudyPlanOutboxTests(PostgresFixture postgres)
{
    [Fact]
    public async Task PublishingPlan_PersistsNotificationInSameTransactionWithoutRunningBroker()
    {
        var services = new ServiceCollection(); services.AddLogging();
        var fault = new PublicationFault();
        var acknowledgement = new CommitAcknowledgementFault();
        services.AddDbContext<CoachingDbContext>(o => o.UseNpgsql(postgres.ConnectionString, x => x.EnableRetryOnFailure())
            .AddInterceptors(fault, acknowledgement));
        services.AddMassTransit(x => {
            x.AddEntityFrameworkOutbox<CoachingDbContext>(o => { o.UsePostgres(); o.UseBusOutbox(); });
            x.UsingInMemory((context, cfg) => cfg.ConfigureEndpoints(context));
        });
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachingDbContext>();
        await db.Database.EnsureDeletedAsync(); await db.Database.EnsureCreatedAsync();
        try
        {
            var access = new CoachingAccessPolicy(new Actor());
            var service = new CoachingManualStudyPlanService(db, access, new CoachingAutomaticStudyPlanPreviewService(db, access, curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db)),
                new MassTransitCoachingEventPublisher(scope.ServiceProvider.GetRequiredService<IPublishEndpoint>()), curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            var draft = await service.CreateDraftAsync(new("Test plan", [new(new(2026, 10, 2), "Read", 30, null, false)]));
            Assert.Equal(0, await db.Set<OutboxMessage>().CountAsync());
            fault.Enabled = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.PublishAsync(draft.Id, draft.Version));
            Assert.Equal(0, await db.Set<OutboxMessage>().AsNoTracking().CountAsync());
            Assert.Equal(StudyPlanStatus.Draft, (await service.GetAsync(draft.Id))!.Status);
            fault.Enabled = false;
            acknowledgement.Enabled = true;
            var active = await service.PublishAsync(draft.Id, draft.Version);
            Assert.Equal(StudyPlanStatus.Active, active.Status);
            var message = Assert.Single(await db.Set<OutboxMessage>().AsNoTracking().ToListAsync());
            Assert.Contains("StudyPlanPublishedEvent", message.MessageType);
            Assert.Contains(active.Id.ToString(), message.Body);
            Assert.DoesNotContain("Test plan", message.Body);
            await Assert.ThrowsAsync<EduPlatform.Shared.Kernel.Exceptions.BusinessRuleException>(() => service.PublishAsync(draft.Id, draft.Version));
            Assert.Equal(1, await db.Set<OutboxMessage>().CountAsync());
            var next = await service.CreateDraftAsync(new("Next plan", [new(new(2026, 10, 3), "Next read", 30, null, false)]));
            await service.PublishAsync(next.Id, next.Version);
            Assert.Equal(2, await db.Set<OutboxMessage>().CountAsync());
            var otherAccess = new CoachingAccessPolicy(new Actor());
            var otherService = new CoachingManualStudyPlanService(db, otherAccess, new CoachingAutomaticStudyPlanPreviewService(db, otherAccess, curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db)),
                new MassTransitCoachingEventPublisher(scope.ServiceProvider.GetRequiredService<IPublishEndpoint>()), curriculum: Coaching.Curriculum.IntegrationTests.CurriculumMirror.ExamsOf(db));
            var otherDraft = await otherService.CreateDraftAsync(new("Other plan", [new(new(2026, 10, 3), "Read", 30, null, false)]));
            await otherService.PublishAsync(otherDraft.Id, otherDraft.Version);
            var requestId = Guid.NewGuid(); var eventId = Guid.NewGuid(); var now = DateTime.UtcNow;
            var student = access.CurrentUserId!.Value;
            var assessment = await new CoachingErasureAssessmentService(db, TimeProvider.System)
                .AssessAsync(new(eventId, requestId, student, now, true, PersonalDataScope.Coaching), CancellationToken.None);
            Assert.Equal(6, assessment.StudyPlanningRecordCount);
            await using var gate = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>().UseNpgsql(postgres.ConnectionString).Options);
            await using var transaction = await gate.Database.BeginTransactionAsync();
            var key = "coaching-study-plan:" + student;
            await gate.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))");
            var erase = Task.Run(async () =>
            {
                await using var concurrent = new CoachingDbContext(new DbContextOptionsBuilder<CoachingDbContext>().UseNpgsql(postgres.ConnectionString).Options);
                return await new CoachingErasureExecutionService(concurrent, new CoachingStudyPlanningPrivacyTests.NoAttachments(), TimeProvider.System)
                    .ExecuteAsync(new(eventId, requestId, student, now, PersonalDataScope.Coaching), CancellationToken.None);
            });
            var waiting = 0; var deadline = DateTime.UtcNow.AddSeconds(5);
            try
            {
                while (waiting == 0 && !erase.IsCompleted && DateTime.UtcNow < deadline)
                {
                    waiting = await gate.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM pg_locks WHERE locktype = 'advisory' AND NOT granted").SingleAsync();
                    if (waiting == 0) await Task.Delay(20);
                }
                Assert.True(waiting > 0, "Erasure must wait on the plan publisher's student lock.");
            }
            finally { await transaction.CommitAsync(); await erase; }
            var remaining = Assert.Single(await db.Set<OutboxMessage>().AsNoTracking().ToListAsync());
            Assert.Contains(otherDraft.Id.ToString(), remaining.Body);
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }

    private sealed class Actor : ICurrentUserService
    {
        public Guid? UserId { get; } = Guid.NewGuid(); public string? Email => null; public string? FullName => null;
        public IEnumerable<string> Roles => ["Student"]; public bool IsAuthenticated => true; public ClaimsPrincipal? User => null;
    }
    private sealed class PublicationFault : SaveChangesInterceptor
    {
        public bool Enabled;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && eventData.Context!.ChangeTracker.Entries<StudyPlanRevision>().Any(x => x.Entity.IsActive))
                throw new InvalidOperationException("Simulated publication failure.");
            return ValueTask.FromResult(result);
        }
    }
    private sealed class CommitAcknowledgementFault : DbTransactionInterceptor
    {
        public bool Enabled;
        public override Task TransactionCommittedAsync(System.Data.Common.DbTransaction transaction,
            TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Enabled)
            {
                Enabled = false;
                throw new Npgsql.NpgsqlException("Simulated lost COMMIT acknowledgement.", new IOException("Connection interrupted."));
            }
            return Task.CompletedTask;
        }
    }
}

internal sealed class RecordingStudyPublisher : ICoachingEventPublisher
{
    public List<object> Messages { get; } = [];
    public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default) where T : class
    { Messages.Add(message); return Task.CompletedTask; }
}
