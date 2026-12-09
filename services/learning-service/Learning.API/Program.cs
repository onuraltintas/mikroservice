using System.Text.Json.Serialization;
using EduPlatform.Shared.Curriculum;
using Learning.API;
using Learning.Application;
using Learning.Domain;
using Learning.Infrastructure;
using EduPlatform.Shared.Infrastructure.Extensions;
using EduPlatform.Shared.Infrastructure.Observability;
using EduPlatform.Shared.Security.Extensions;
using EduPlatform.Shared.Security.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;

// maxöğren (ADR-004): topic study, tests, progress and assignments. Content and the curriculum stay in their services.
var builder = WebApplication.CreateBuilder(args);
var migrationOnly = args.Any(argument =>
    string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));
var connectionString = builder.Configuration["LEARNING_CONNECTION_STRING"]
    ?? builder.Configuration.GetConnectionString("Learning")
    ?? throw new InvalidOperationException("Learning database connection is not configured.");
builder.Services.AddDbContext<LearningDbContext>(options => options.UseLearningDatabase(connectionString));

if (migrationOnly)
{
    await using var migrationApp = builder.Build();
    await using var migrationScope = migrationApp.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<LearningDbContext>();
    await migrationDb.Database.MigrateAsync();
    return;
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
// ADR-003 C: the curriculum only through the shared client (Services:CurriculumService).
builder.Services.AddCurriculumClient(builder.Configuration, builder.Configuration.GetValue("Curriculum:Client:RefreshCache", false));
builder.Services.AddScoped<ICurriculumTree, CurriculumTreeAdapter>();
builder.Services.AddHttpClient<IContentCatalog, ContentCatalogClient>(client => client.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddHttpClient<ILearningAccess, BillingLearningAccess>(client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddScoped<ITopicPackages, TopicPackageService>();
builder.Services.AddScoped<IStudentCatalog, StudentCatalogService>();
builder.Services.AddScoped<PackageItemAccess>();
builder.Services.AddScoped<StudyService>();
builder.Services.AddScoped<IStudy>(services => services.GetRequiredService<StudyService>());
builder.Services.AddScoped<ITests, TestService>();
builder.Services.AddScoped<ITracking, TrackingService>();
// The content and curriculum services are called with the shared service key; there is no fallback value.
InternalServiceAuthentication.ValidateConfiguration(builder.Configuration);
builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.Learning");

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddCustomAuthentication(builder.Configuration);
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(LearningPolicies.Student, policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => LearningAccess.HasUser(context.User) && LearningAccess.IsStudent(context.User)));
    options.AddPolicy(LearningPolicies.Manager, policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => LearningAccess.HasUser(context.User) && LearningAccess.Has(context.User, LearningProduct.ManagePermission)));
    options.AddPolicy(LearningPolicies.Teacher, policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => LearningAccess.HasUser(context.User) && LearningAccess.Has(context.User, LearningProduct.TeachPermission)));
});
builder.Services.AddCurriculumExceptionHandler();
builder.Services.AddGlobalExceptionHandler();
builder.Services.AddHealthChecks().AddDbContextCheck<LearningDbContext>("learning-db", tags: ["ready"]);

var app = builder.Build();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapLearningEndpoints();
app.Run();

public partial class Program { }
