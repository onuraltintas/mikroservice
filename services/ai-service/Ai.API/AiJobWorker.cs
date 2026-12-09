using Ai.Application;
using EduPlatform.Shared.Contracts.Events;
using EduPlatform.Shared.Contracts.Events.Privacy;
using MassTransit;

namespace Ai.API;

/// <summary>
/// ADR-005 (A2): runs queued jobs, as many at a time as the panel's setting allows. Live jobs go first; batch jobs wait
/// while our own server is busy. Jobs left running by a restart go back to the queue once, at start.
/// </summary>
public sealed class AiJobWorker(IServiceScopeFactory scopes, AiOptions options, ILogger<AiJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var requeued = await scope.ServiceProvider.GetRequiredService<IAiJobs>().RecoverAsync(stoppingToken);
            if (requeued > 0) logger.LogWarning("{Count} AI jobs were running when the service stopped; they are queued again", requeued);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "AI job recovery failed; the worker continues");
        }

        var running = new List<Task<bool>>();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                running.RemoveAll(task => task.IsCompleted);
                int limit;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    limit = (await scope.ServiceProvider.GetRequiredService<IAiManagement>().SettingsAsync(stoppingToken)).JobConcurrency;
                    await scope.ServiceProvider.GetRequiredService<IAiJobs>().PublishPendingAsync(stoppingToken);
                }
                var started = false;
                while (running.Count < limit)
                {
                    var task = RunOneAsync(stoppingToken);
                    // A job that could not be claimed answers at once: the queue is empty (or holds only waiting batch work).
                    if (await Task.WhenAny(task, Task.Delay(200, stoppingToken)) == task && !await task) break;
                    running.Add(task);
                    started = true;
                }
                if (!started) await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(options.JobPollSeconds, 1, 60)), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The AI job worker hit an error; it retries shortly");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    /// <summary>Each job in its own scope: its own database context.</summary>
    private async Task<bool> RunOneAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IAiJobs>().RunNextAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "An AI job could not be run");
            return false;
        }
    }
}

/// <summary>
/// "ai.job.completed.v1" and "ai.job.failed.v1" on RabbitMQ, where it is configured. The event carries who and what, not
/// the answer: the caller reads the result from ai-service with the job id.
/// </summary>
public sealed class BusJobEvents(IPublishEndpoint bus) : IJobEvents
{
    public Task PublishAsync(Ai.Domain.AiJob job, CancellationToken cancellationToken) => job.Status == Ai.Domain.JobStatus.Completed
        ? bus.Publish(new AiJobCompletedV1(job.Id, job.CallerService, job.UseKey, job.CorrelationId, job.FinishedAt ?? DateTimeOffset.UtcNow), cancellationToken)
        : bus.Publish(new AiJobFailedV1(job.Id, job.CallerService, job.UseKey, job.CorrelationId, job.ErrorCode ?? "Ai.JobError", job.FinishedAt ?? DateTimeOffset.UtcNow), cancellationToken);
}

/// <summary>Decision 5: the alert e-mail is laid out and sent by notification-service; this service only says to whom and what.</summary>
public sealed class BusStaffMail(IPublishEndpoint bus) : IStaffMail
{
    public Task SendAsync(Guid alertId, string recipient, string subject, string title, IReadOnlyList<string> paragraphs, CancellationToken cancellationToken)
    {
        // One e-mail per alert and recipient, however often the event is delivered.
        var id = new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes($"{alertId:N}|{recipient.ToLowerInvariant()}")));
        return bus.Publish(new PlatformStaffEmailRequestedV1(id, recipient, subject, title, paragraphs, "Yapay Zekâ"), publish => publish.MessageId = id, cancellationToken);
    }
}

/// <summary>
/// ADR-005 A4: ai-service in the account-erasure chain (like every service that keeps a person's data). Identity asks first
/// and then orders the erasure. Conversations go at once, whatever the deletion switch and postponements say (decision 6).
/// </summary>
public sealed class AiErasureAssessmentConsumer(IAiConversations conversations, TimeProvider clock) : IConsumer<PersonalDataErasureAssessmentRequestedV1>
{
    public const string ServiceName = "Ai";

    public async Task Consume(ConsumeContext<PersonalDataErasureAssessmentRequestedV1> context)
    {
        if (context.Message.Scope != PersonalDataScope.Account) return;
        var count = await conversations.CountOfSubjectAsync(context.Message.SubjectUserId, context.CancellationToken);
        var completion = new PersonalDataErasureAssessmentCompletedV1(Guid.NewGuid(), context.Message.RequestId, context.Message.SubjectUserId, ServiceName, CanProceed: true,
            HasActiveLegalHold: false, AssignmentCount: 0, AttachmentCount: 0, ExamResultCount: 0, GoalCount: 0, SessionCount: count, AgreementCount: 0, clock.GetUtcNow().UtcDateTime,
            new Dictionary<string, int> { ["Conversations"] = count });
        await context.Publish(completion, publish =>
        {
            publish.MessageId = completion.EventId;
            publish.CorrelationId = context.Message.RequestId;
        }, context.CancellationToken);
    }
}

public sealed class AiErasureExecutionConsumer(IAiConversations conversations, TimeProvider clock) : IConsumer<PersonalDataErasureExecutionRequestedV1>
{
    public async Task Consume(ConsumeContext<PersonalDataErasureExecutionRequestedV1> context)
    {
        if (context.Message.Scope != PersonalDataScope.Account) return;
        var deleted = await conversations.EraseSubjectAsync(context.Message.SubjectUserId, context.CancellationToken);
        var completion = new PersonalDataErasureExecutionCompletedV1(Guid.NewGuid(), context.Message.RequestId, AiErasureAssessmentConsumer.ServiceName, deleted, clock.GetUtcNow().UtcDateTime);
        await context.Publish(completion, publish =>
        {
            publish.MessageId = completion.EventId;
            publish.CorrelationId = context.Message.RequestId;
        }, context.CancellationToken);
    }
}

/// <summary>Once a day: deletes what is due, writes the weekly summary, and sends the alert e-mails that are waiting (every few minutes).</summary>
public sealed class AiRetentionWorker(IServiceScopeFactory scopes, ILogger<AiRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastSweep = DateTimeOffset.MinValue;
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var conversations = scope.ServiceProvider.GetRequiredService<IAiConversations>();
                if (DateTimeOffset.UtcNow - lastSweep >= TimeSpan.FromHours(24))
                {
                    await conversations.SweepAsync(stoppingToken);
                    lastSweep = DateTimeOffset.UtcNow;
                }
                await conversations.MailAlertsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogError(exception, "The AI retention worker hit an error; it retries shortly");
            }
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }
}

public static class AiMessagingRegistration
{
    /// <summary>
    /// RabbitMQ where it is configured (always in production: the erasure chain and job events depend on it); otherwise an
    /// in-memory bus, so local runs and tests behave the same without a broker.
    /// </summary>
    public static IServiceCollection AddAiMessaging(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var host = Environment.GetEnvironmentVariable("RABBITMQ_HOST") ?? configuration["RabbitMQ:Host"];
        var user = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_USER") ?? configuration["RabbitMQ:Username"];
        var password = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_PASS") ?? configuration["RabbitMQ:Password"];
        var useRabbitMq = !string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(password);
        if (environment.IsProduction() && !useRabbitMq) throw new InvalidOperationException("Production AI service needs RabbitMQ for job events and the account-erasure chain.");
        services.AddMassTransit(bus =>
        {
            bus.AddConsumer<AiErasureAssessmentConsumer>();
            bus.AddConsumer<AiErasureExecutionConsumer>();
            bus.AddConfigureEndpointsCallback((_, _, endpoint) =>
                endpoint.UseMessageRetry(retry => retry.Exponential(5, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5))));
            if (useRabbitMq)
                bus.UsingRabbitMq((context, rabbit) =>
                {
                    rabbit.Host(host!, "/", settings => { settings.Username(user!); settings.Password(password!); });
                    rabbit.ConfigureEndpoints(context);
                });
            else
                bus.UsingInMemory((context, memory) => memory.ConfigureEndpoints(context));
        });
        services.AddScoped<IJobEvents, BusJobEvents>();
        services.AddScoped<IStaffMail, BusStaffMail>();
        return services;
    }
}
