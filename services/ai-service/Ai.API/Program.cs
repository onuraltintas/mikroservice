using System.Text.Json.Serialization;
using Ai.API;
using Ai.Application;
using Ai.Application.Providers;
using Ai.Infrastructure;
using EduPlatform.Shared.Infrastructure.Extensions;
using EduPlatform.Shared.Infrastructure.Observability;
using EduPlatform.Shared.Security.Extensions;
using EduPlatform.Shared.Security.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;

// Yapay zekâ servisi (ADR-005): the one door to every model, ours and the clouds'. Other services name a use and send
// variables; this service picks the model the data may go to, checks the answer and records the cost.
var builder = WebApplication.CreateBuilder(args);
var migrationOnly = args.Any(argument =>
    string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));
var connectionString = builder.Configuration["AI_CONNECTION_STRING"]
    ?? builder.Configuration.GetConnectionString("Ai")
    ?? throw new InvalidOperationException("AI database connection is not configured.");
builder.Services.AddDbContext<AiDbContext>(options => options.UseAiDatabase(connectionString));
// Provider keys are encrypted with a deployment secret; there is no fallback value.
var keyProtector = new ApiKeyProtector(builder.Configuration[ApiKeyProtector.SettingName] ?? "");
builder.Services.AddSingleton<IApiKeyProtector>(keyProtector);
builder.Services.AddSingleton(TimeProvider.System);

if (migrationOnly)
{
    await using var migrationApp = builder.Build();
    await using var migrationScope = migrationApp.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<AiDbContext>();
    await migrationDb.Database.MigrateAsync();
    // The first uses and prompts; adds what is missing and changes nothing that exists (ADR-005 decision 8).
    var bootstrap = builder.Configuration.GetSection(AiBootstrapOptions.Section).Get<AiBootstrapOptions>() ?? new AiBootstrapOptions();
    await AiBootstrap.SeedAsync(migrationDb, keyProtector, bootstrap, TimeProvider.System.GetUtcNow(), CancellationToken.None);
    return;
}

var aiOptions = builder.Configuration.GetSection(AiOptions.Section).Get<AiOptions>() ?? new AiOptions();
builder.Services.AddSingleton(aiOptions);
// The engine sets the time limit of each call itself.
builder.Services.AddHttpClient<OpenAiCompatibleChatModel>(client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient<AnthropicChatModel>(client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddTransient<IChatModel>(services => services.GetRequiredService<OpenAiCompatibleChatModel>());
builder.Services.AddTransient<IChatModel>(services => services.GetRequiredService<AnthropicChatModel>());
builder.Services.AddScoped<IAiStore, AiStore>();
builder.Services.AddScoped<IAiCompletions, CompletionEngine>();
builder.Services.AddScoped<IAiManagement, AiManagement>();
// A2: one counter of local calls for the whole service; jobs, evaluation and verifiers.
builder.Services.AddSingleton<LocalLoad>();
builder.Services.AddScoped<IAiJobStore, AiJobStore>();
builder.Services.AddScoped<IAiJobs, AiJobs>();
builder.Services.AddScoped<IAiEvalStore, AiEvalStore>();
builder.Services.AddScoped<IAiEvals, AiEvals>();
builder.Services.AddScoped<IAiVerifiers, AiVerifiers>();
builder.Services.AddAiMessaging(builder.Configuration, builder.Environment);
builder.Services.AddHostedService<AiJobWorker>();
// A4: conversations, alerts, keeping and deleting.
builder.Services.AddScoped<IAiConversationStore, AiConversationStore>();
builder.Services.AddScoped<IAiConversations, AiConversations>();
builder.Services.AddHostedService<AiRetentionWorker>();
// A3: search, conversion and speech workers on the GPU server; an empty address switches that ability off.
builder.Services.AddSingleton(builder.Configuration.GetSection(AiWorkerOptions.Section).Get<AiWorkerOptions>() ?? new AiWorkerOptions());
builder.Services.AddHttpClient<IAiWorkers, HttpAiWorkers>(client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddScoped<IAiModeration, AiModeration>();
// A converted book may be large; the content service's own upload limit still applies before it gets here.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(form => form.MultipartBodyLengthLimit = 200 * 1024 * 1024);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 200 * 1024 * 1024);
// Other services call the internal API with the shared key; there is no fallback value.
InternalServiceAuthentication.ValidateConfiguration(builder.Configuration);
builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.Ai");

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddCustomAuthentication(builder.Configuration);
builder.Services.AddAuthorization(options =>
{
    // ADR-005: providers, keys, models, routing and usage belong to the system admin; the content roles edit prompts.
    options.AddPolicy(AiPolicies.Admin, policy => policy.RequireAuthenticatedUser()
        .RequireRole("SystemAdmin")
        .RequireAssertion(context => AiAccess.HasUser(context.User)));
    options.AddPolicy(AiPolicies.Prompts, policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => AiAccess.HasUser(context.User) && AiAccess.CanEditPrompts(context.User)));
});
builder.Services.AddGlobalExceptionHandler();
builder.Services.AddHealthChecks().AddDbContextCheck<AiDbContext>("ai-db", tags: ["ready"]);

var app = builder.Build();
app.UseExceptionHandler();
app.UseAiProblems();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapAiEndpoints(request => InternalServiceAuthentication.IsValid(request, app.Configuration));
app.Run();

public partial class Program { }
