using EduPlatform.Shared.Ai;
using System.Text.Json.Serialization;
using EduPlatform.Shared.Curriculum;
using Learning.API;
using MassTransit;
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
builder.Services.AddHttpClient<ILearningParentAccess, IdentityLearningParentAccess>(client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddHttpClient<ILearningSeatPools, BillingLearningSeatPools>(client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddScoped<TeacherSeatService>();
builder.Services.AddScoped<ITeacherSeats>(services => services.GetRequiredService<TeacherSeatService>());
builder.Services.AddScoped<ITeacherContent, TeacherContentService>();
builder.Services.AddScoped<IMastery, MasteryService>();
// ADR-005 A4: the study helper through ai-service (use learning.tutor). Without Services:AiService (or Ai:Client:BaseAddress)
// the client reports itself off and the app shows no helper.
builder.Services.AddAiClient(builder.Configuration, "learning");
builder.Services.AddHttpClient("identity", client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddScoped<ITutor, TutorService>();
builder.Services.AddScoped<InstitutionAiSettings>();
builder.Services.AddScoped<ITopicPackages, TopicPackageService>();
builder.Services.AddScoped<IStudentCatalog, StudentCatalogService>();
builder.Services.AddScoped<PackageItemAccess>();
builder.Services.AddScoped<StudyService>();
builder.Services.AddScoped<IStudy>(services => services.GetRequiredService<StudyService>());
builder.Services.AddScoped<TestService>();
builder.Services.AddScoped<ITests>(services => services.GetRequiredService<TestService>());
builder.Services.AddScoped<AssignmentService>();
builder.Services.AddScoped<ITeacherAssignments>(services => services.GetRequiredService<AssignmentService>());
builder.Services.AddScoped<IStudentAssignments>(services => services.GetRequiredService<AssignmentService>());
builder.Services.AddScoped<ITracking, TrackingService>();
builder.Services.AddScoped<LearningPrivacy>();
builder.Services.AddScoped<ILearningNotifier, InboxLearningNotifier>();
if (builder.Configuration.GetValue("Learning:Reminders", true)) builder.Services.AddHostedService<AssignmentReminderWorker>();
builder.Services.AddScoped<TeacherLibrarySync>();
if (builder.Configuration.GetValue("Learning:LibrarySync", true)) builder.Services.AddHostedService<TeacherLibrarySyncWorker>();

// ADR-004 L1.9: the account-erasure chain runs over RabbitMQ like the other services; without a broker (tests, a bare
// development host) the consumers run in memory.
var rabbitHost = Environment.GetEnvironmentVariable("RABBITMQ_HOST") ?? builder.Configuration["RabbitMQ:Host"];
var rabbitUser = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_USER") ?? builder.Configuration["RabbitMQ:Username"];
var rabbitPassword = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_PASS") ?? builder.Configuration["RabbitMQ:Password"];
var useRabbitMq = !string.IsNullOrWhiteSpace(rabbitHost) && !string.IsNullOrWhiteSpace(rabbitUser) && !string.IsNullOrWhiteSpace(rabbitPassword);
if (builder.Environment.IsProduction() && !useRabbitMq)
    throw new InvalidOperationException("Production maxöğren needs RabbitMQ for the account-erasure chain.");
builder.Services.AddMassTransit(bus =>
{
    bus.AddConsumer<LearningErasureAssessmentConsumer>();
    bus.AddConsumer<LearningErasureExecutionConsumer>();
    bus.AddConfigureEndpointsCallback((_, _, endpoint) =>
        endpoint.UseMessageRetry(retry => retry.Exponential(5, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5))));
    if (useRabbitMq)
        bus.UsingRabbitMq((context, rabbit) =>
        {
            rabbit.Host(rabbitHost!, "/", host => { host.Username(rabbitUser!); host.Password(rabbitPassword!); });
            rabbit.ConfigureEndpoints(context);
        });
    else
        bus.UsingInMemory((context, memory) => memory.ConfigureEndpoints(context));
});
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
    // ADR-004 L2.4: parents sign in to the Coaching portal; every read is still authorized by Identity.
    options.AddPolicy(LearningPolicies.Parent, policy => policy.RequireAuthenticatedUser()
        .RequireAssertion(context => LearningAccess.HasUser(context.User) && context.User.IsInRole("Parent")));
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
