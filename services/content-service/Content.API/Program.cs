using EduPlatform.Shared.Ai;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Content.API;
using Content.Application;
using Content.Infrastructure;
using EduPlatform.Shared.Curriculum;
using EduPlatform.Shared.Infrastructure.Extensions;
using EduPlatform.Shared.Infrastructure.Observability;
using EduPlatform.Shared.Security.Extensions;
using EduPlatform.Shared.Security.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;

// İçerik servisi (ADR-002): authoring, review, versions and publishing of all learning content.
var builder = WebApplication.CreateBuilder(args);
var migrationOnly = args.Any(argument =>
    string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));
// ADR-002 F3: the same image runs the content worker (video to HLS with ffmpeg) when started with --worker.
var workerOnly = args.Any(argument => string.Equals(argument, "--worker", StringComparison.OrdinalIgnoreCase));
var connectionString = builder.Configuration["CONTENT_CONNECTION_STRING"]
    ?? builder.Configuration.GetConnectionString("Content")
    ?? throw new InvalidOperationException("Content database connection is not configured.");
builder.Services.AddDbContext<ContentDbContext>(options => options.UseContentDatabase(connectionString));

if (migrationOnly)
{
    await using var migrationApp = builder.Build();
    await using var migrationScope = migrationApp.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<ContentDbContext>();
    await migrationDb.Database.MigrateAsync();
    return;
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IContentLibraries, ContentLibraries>();
builder.Services.AddScoped<TeacherLibraryRetention>();
if (builder.Configuration.GetValue("Content:Retention:Enabled", true)) builder.Services.AddHostedService<TeacherLibraryRetentionWorker>();
builder.Services.AddScoped<IContentItems, ContentItems>();
builder.Services.AddScoped<IContentStudioSettings, ContentStudioSettingsStore>();
// ADR-002 F1: uploaded files. Production stores them in MinIO (Content:Assets:Provider=S3); development and tests in a folder.
var assetOptions = builder.Configuration.GetSection(AssetStorageOptions.Section).Get<AssetStorageOptions>() ?? new AssetStorageOptions();
builder.Services.AddSingleton(assetOptions);
if (string.Equals(assetOptions.Provider, "S3", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddHttpClient<IAssetStorage, S3AssetStorage>(client => client.Timeout = TimeSpan.FromMinutes(5));
else
    builder.Services.AddSingleton<IAssetStorage, FileAssetStorage>();
builder.Services.AddScoped<IContentAssets, ContentAssets>();
builder.Services.AddScoped<IMediaJobs, MediaJobs>();
// ADR-002 F4: HTML5/H5P packages play from the sandbox origin with signed addresses.
var sandboxOptions = builder.Configuration.GetSection(SandboxOptions.Section).Get<SandboxOptions>() ?? new SandboxOptions();
builder.Services.AddSingleton(sandboxOptions);
builder.Services.AddSingleton<SandboxTokens>();
builder.Services.AddSingleton<MediaTokens>();
if (workerOnly)
{
    builder.Services.AddSingleton<IMediaTranscoder, Content.API.Media.FfmpegTranscoder>();
    builder.Services.AddHostedService<Content.API.Media.MediaWorker>();
    builder.Services.AddHealthChecks().AddDbContextCheck<ContentDbContext>("content-db", tags: ["ready"]);
    var worker = builder.Build();
    worker.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
    worker.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
    await worker.RunAsync();
    return;
}
builder.Services.AddScoped<IQuestionImports, QuestionImports>();
builder.Services.AddScoped<IAssessmentTemplates, AssessmentTemplates>();
builder.Services.AddScoped<IAssessmentAssembly, AssessmentAssembly>();
builder.Services.AddScoped<IContentDelivery, ContentDelivery>();
builder.Services.AddScoped<IQtiTransfer, QtiTransfer>();
builder.Services.AddScoped<IReadingTextTransfer, ReadingTextTransfer>();
// ADR-002 F5 + ADR-005: AI question drafts come from ai-service through the shared client (off unless Services:AiService is set).
builder.Services.AddAiClient(builder.Configuration, "content");
builder.Services.AddScoped<IQuestionDrafter, AiQuestionDrafter>();
// ADR-005 A3: published lesson pages are kept in ai-service's search index (off unless Content:SearchIndex:Enabled).
builder.Services.AddScoped<SearchIndexSync>();
if (builder.Configuration.GetValue("Content:SearchIndex:Enabled", false)) builder.Services.AddHostedService<SearchIndexWorker>();
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options => options.MultipartBodyLengthLimit = ContentEndpoints.MaxUploadBytes);
// The curriculum lives in curriculum-service only; this service asks it (ADR-003 amendment, 07.12.2026).
InternalServiceAuthentication.ValidateConfiguration(builder.Configuration);
// ADR-003 C: only through the shared client (timeout, retry, circuit breaker, cache; Services:CurriculumService).
builder.Services.AddMemoryCache(options => options.SizeLimit = 20_000);
builder.Services.AddCurriculumClient(builder.Configuration);
builder.Services.AddScoped<ICurriculumDirectory, CurriculumDirectory>();
builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.Content");

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddCustomAuthentication(builder.Configuration);
builder.Services.AddAuthorization(options =>
{
    // ADR-002 F1: the system admin manages libraries; authors, reviewers and publishers work in the studio.
    options.AddPolicy(ContentPolicies.Admin, policy => policy.RequireAuthenticatedUser()
        .RequireRole("SystemAdmin")
        .RequireAssertion(context => ContentAccess.HasUser(context.User)));
    options.AddPolicy(ContentPolicies.Studio, policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => ContentAccess.HasUser(context.User) && ContentAccess.InStudio(context.User)));
    options.AddPolicy(ContentPolicies.Teacher, policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => ContentAccess.HasUser(context.User) && ContentAccess.Has(context.User, TeacherContentEndpoints.TeachPermission)));
});
builder.Services.AddSingleton(new ContentReviewOptions(builder.Configuration.GetValue("Content:Review:AllowSelfApproval", false)));
builder.Services.AddGlobalExceptionHandler();
builder.Services.AddHealthChecks().AddDbContextCheck<ContentDbContext>("content-db", tags: ["ready"]);

var app = builder.Build();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapContentEndpoints();
app.MapTeacherContentEndpoints();
app.MapSandboxEndpoints();
app.MapMediaEndpoints();
app.MapLearningEndpoints();
app.Run();

public partial class Program { }
