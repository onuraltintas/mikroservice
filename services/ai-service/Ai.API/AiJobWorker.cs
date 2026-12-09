using Ai.Application;
using EduPlatform.Shared.Contracts.Events;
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

public static class AiJobEventsRegistration
{
    /// <summary>With RabbitMQ configured, finished jobs are announced on the bus; without it (local runs, tests) callers read the feed.</summary>
    public static IServiceCollection AddAiJobEvents(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var host = Environment.GetEnvironmentVariable("RABBITMQ_HOST") ?? configuration["RabbitMQ:Host"];
        var user = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_USER") ?? configuration["RabbitMQ:Username"];
        var password = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_PASS") ?? configuration["RabbitMQ:Password"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(password))
        {
            if (environment.IsProduction()) throw new InvalidOperationException("Production AI job events require RabbitMQ host and credentials.");
            services.AddScoped<IJobEvents, NoJobEvents>();
            return services;
        }
        services.AddMassTransit(bus => bus.UsingRabbitMq((_, rabbit) => rabbit.Host(host, "/", settings =>
        {
            settings.Username(user);
            settings.Password(password);
        })));
        services.AddScoped<IJobEvents, BusJobEvents>();
        return services;
    }
}
