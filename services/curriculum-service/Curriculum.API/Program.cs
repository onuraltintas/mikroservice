using System.Security.Claims;
using System.Text.Json.Serialization;
using Curriculum.API;
using Curriculum.Application;
using Curriculum.Infrastructure;
using EduPlatform.Shared.Infrastructure.Extensions;
using EduPlatform.Shared.Infrastructure.Observability;
using EduPlatform.Shared.Security.Extensions;
using EduPlatform.Shared.Security.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;

// Müfredat servisi (ADR-003): the single writer of the outcome tree; Koçluk and the content service keep read copies.
var builder = WebApplication.CreateBuilder(args);
var migrationOnly = args.Any(argument =>
    string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));
var connectionString = builder.Configuration["CURRICULUM_CONNECTION_STRING"]
    ?? builder.Configuration.GetConnectionString("Curriculum")
    ?? throw new InvalidOperationException("Curriculum database connection is not configured.");
builder.Services.AddDbContext<CurriculumDbContext>(options => options.UseCurriculumDatabase(connectionString));

if (migrationOnly)
{
    await using var migrationApp = builder.Build();
    await using var migrationScope = migrationApp.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<CurriculumDbContext>();
    await migrationDb.Database.MigrateAsync();
    return;
}

builder.Services.AddScoped<ICurriculumReader, CurriculumReader>();
builder.Services.AddScoped<ITargetReader, TargetReader>();
builder.Services.AddScoped<ITargetLists, TargetListReader>();
builder.Services.AddScoped<ITargetManagement, TargetManagementService>();
builder.Services.AddHttpClient<ILocationDirectory, IdentityLocationDirectory>(client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddScoped<CurriculumChangeRecorder>();
builder.Services.AddScoped<ICurriculumManagement, CurriculumManagementService>();
builder.Services.AddScoped<ICurriculumTools, CurriculumToolsService>();
builder.Services.AddScoped<ICurriculumImports, CurriculumImportService>();
builder.Services.AddScoped<ICurriculumHistory, CurriculumHistoryService>();
builder.Services.AddSingleton(TimeProvider.System);
// Read copies ask for missed change sets with the shared service key; there is no fallback value.
InternalServiceAuthentication.ValidateConfiguration(builder.Configuration);
builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.Curriculum");

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddCustomAuthentication(builder.Configuration);
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(CurriculumPolicies.Admin, policy => policy.RequireAuthenticatedUser()
        .RequireRole("SystemAdmin")
        .RequireAssertion(context => Guid.TryParse(context.User.FindFirstValue("sub"), out var id) && id != Guid.Empty));
});
builder.Services.AddGlobalExceptionHandler();
builder.Services.AddHealthChecks().AddDbContextCheck<CurriculumDbContext>("curriculum-db", tags: ["ready"]);

var app = builder.Build();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapCurriculumEndpoints();
app.Run();

public partial class Program { }
