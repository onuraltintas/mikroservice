using EduPlatform.Shared.Infrastructure.Extensions;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using EduPlatform.Shared.Infrastructure.Logging;
using EduPlatform.Shared.Infrastructure.Middleware;
using EduPlatform.Shared.Infrastructure.Networking;
using Microsoft.AspNetCore.HttpOverrides;
using EduPlatform.Shared.Infrastructure.Observability;
using EduPlatform.Shared.Security.Extensions;
using Identity.Infrastructure;
using Identity.Application;
using Identity.Application.DataSubjectRequests;
using Identity.Application.Interfaces;
using Identity.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Serilog;
using MassTransit;
using DotNetEnv;
using EduPlatform.Shared.Security.Services;
using EduPlatform.Shared.Security.Authorization;
using Identity.Infrastructure.Services;
using Identity.API.Security;
using Microsoft.Extensions.DependencyInjection.Extensions;

// `dotnet run` convenience only: containers receive configuration from the environment
// and must never pick up (or be overridden by) a stray .env file.
var startupEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
    ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
var envPath = Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", ".env");
if (string.Equals(startupEnvironment, "Development", StringComparison.OrdinalIgnoreCase) && File.Exists(envPath))
{
    Env.NoClobber().Load(envPath);
}

var builder = WebApplication.CreateBuilder(args);
// Where the billing service runs, an account erasure also waits for its answer.
Identity.Application.DataSubjectRequests.DataErasureAssessmentScopePolicy.BillingEnabled = builder.Configuration.GetValue("Billing:Enabled", false);
// An account erasure waits for Kurs Yönetimi only where that product is installed.
Identity.Application.DataSubjectRequests.DataErasureAssessmentScopePolicy.CourseManagementEnabled = builder.Configuration.GetValue("CourseManagement:Enabled", false);
Identity.Application.DataSubjectRequests.DataErasureAssessmentScopePolicy.LearningEnabled = builder.Configuration.GetValue("Learning:Enabled", false);
Identity.Application.DataSubjectRequests.DataErasureAssessmentScopePolicy.AiEnabled = builder.Configuration.GetValue("Ai:Enabled", false);
var migrationOnly = args.Any(argument =>
    string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));

// Production deployments run migrations in a dedicated one-shot container.
if (migrationOnly)
{
    var migrationConnectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrEmpty(migrationConnectionString))
    {
        var host = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "localhost";
        var port = Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";
        var database = Environment.GetEnvironmentVariable("POSTGRES_DB_IDENTITY") ?? "identity_db";
        var username = Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "eduplatform";
        var password = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD")
            ?? builder.Configuration["POSTGRES_PASSWORD"]
            ?? throw new InvalidOperationException("POSTGRES_PASSWORD is not configured.");
        migrationConnectionString = $"Host={host};Port={port};Database={database};Username={username};Password={password}";
    }

    builder.Services.AddDbContext<IdentityDbContext>(options =>
        options.UseNpgsql(migrationConnectionString, npgsqlOptions =>
            npgsqlOptions.MigrationsHistoryTable("__EFMigrationsHistory", "identity")));

    await using var migrationApp = builder.Build();
    await using var migrationScope = migrationApp.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<IdentityDbContext>();
    await migrationDb.Database.MigrateAsync();
    return;
}

var authRecaptchaOptions = builder.Configuration.GetSection(AuthRecaptchaOptions.SectionName)
    .Get<AuthRecaptchaOptions>()
    ?? new();
authRecaptchaOptions = authRecaptchaOptions.Validate(builder.Environment.IsProduction());
builder.Services.AddSingleton(authRecaptchaOptions);
builder.Services.AddHttpClient<IAuthRecaptchaVerifier, GoogleAuthRecaptchaVerifier>(client =>
{
    client.BaseAddress = new Uri("https://www.google.com/recaptcha/api/");
    client.Timeout = TimeSpan.FromSeconds(5);
});
// maxkoç mobile app: Firebase App Check in place of the web CAPTCHA (off until AppCheck:Enabled).
builder.Services.AddSingleton((builder.Configuration.GetSection(AppCheckOptions.SectionName).Get<AppCheckOptions>() ?? new()).Validate());
builder.Services.AddHttpClient<IAppCheckVerifier, FirebaseAppCheckVerifier>(client =>
{
    client.BaseAddress = new Uri("https://firebaseappcheck.googleapis.com/");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// ============================================
// Serilog Configuration (Centralized)
// ============================================
builder.Host.UseCustomSerilog();
builder.Services.AddPersistentDataProtection(builder.Configuration, "EduPlatform.Identity", builder.Environment.IsProduction());
builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.Identity");

// ============================================
// Services
// ============================================

// Add Infrastructure (DbContext, Repositories)
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<Identity.API.Security.GoogleRegistrationPendingStore>();
builder.Services.AddHttpClient<ISiteManagementInviteVerifier, Identity.API.Services.HttpSiteManagementInviteVerifier>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
});

// Add Shared Infrastructure (Validators, Redis, RabbitMQ)
builder.Services.AddSharedInfrastructure(
    builder.Configuration, 
    typeof(Identity.Application.DependencyInjection).Assembly); // Pass Application assembly for Validators

// Add Mediator Behaviors (Validation, Logging)
builder.Services.AddMediatorWithBehaviors(typeof(Identity.Application.DependencyInjection).Assembly);

// Add MassTransit (for Publishing Events)
builder.Services.AddMassTransit(x =>
{
    x.AddConsumers(typeof(Identity.Application.DependencyInjection).Assembly);

    // Outbox Pattern Configuration
    x.AddEntityFrameworkOutbox<IdentityDbContext>(o =>
    {
        o.UsePostgres();
        o.UseBusOutbox();
    });

    x.AddConfigureEndpointsCallback((context, _, endpointConfigurator) =>
    {
        endpointConfigurator.UseMessageRetry(retry =>
            retry.Exponential(5, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5)));
        endpointConfigurator.UseEntityFrameworkOutbox<IdentityDbContext>(context);
    });

    x.UsingRabbitMq((context, cfg) =>
    {
        var rabbitHost = Environment.GetEnvironmentVariable("RABBITMQ_HOST") 
                         ?? builder.Configuration["RabbitMQ:Host"] ?? "localhost";
        var rabbitUser = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_USER")
                         ?? builder.Configuration["RabbitMQ:Username"]
                         ?? throw new InvalidOperationException("RabbitMQ username is not configured.");
        var rabbitPass = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_PASS")
                         ?? builder.Configuration["RabbitMQ:Password"]
                         ?? throw new InvalidOperationException("RabbitMQ password is not configured.");
        
        cfg.Host(rabbitHost, "/", h =>
        {
            h.Username(rabbitUser);
            h.Password(rabbitPass);
        });

        cfg.ConfigureEndpoints(context);
    });
});

// Add Global Exception Handler
builder.Services.AddGlobalExceptionHandler();

// Add Application (MediatR)
builder.Services.AddApplication();

// Add Controllers
// Add Controllers
builder.Services.AddControllers(options => options.Filters.Add<Identity.API.CoachingOwnershipFilter>())
    .AddEduPlatformApiConventions()
    .AddJsonOptions(options => Identity.API.IdentityApiJson.Configure(options.JsonSerializerOptions));
builder.Services.AddEduPlatformApiVersioning();

// Add Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "EduPlatform Identity API",
        Version = "v1",
        Description = "Identity and User Management Service"
    });

    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = Microsoft.OpenApi.Models.ParameterLocation.Header,
        Description = "JWT Authorization header using the Bearer scheme."
    });

    options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference
                {
                    Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] {}
        }
    });
});

// Authentication & Authorization (Centralized)
builder.Services.AddCustomAuthentication(builder.Configuration);
builder.Services.AddCustomAuthorization();
builder.Services.Replace(ServiceDescriptor.Scoped<IMfaPolicyStore, DatabaseMfaPolicyStore>());
InternalServiceAuthentication.ValidateConfiguration(builder.Configuration);

// Add Health Checks
builder.Services.AddHealthChecks()
    .AddDbContextCheck<IdentityDbContext>("database", tags: ["ready"])
    .AddCheck<RedisReadinessCheck>("redis", tags: ["ready"]);

// Add CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

// Behind the gateway, take the caller address from its X-Forwarded-For when the request
// comes from a configured internal network (ForwardedHeaders:KnownNetworks). The scheme
// is left untouched. With no trusted network configured this is a no-op.
app.UseTrustedForwardedHeaders(ForwardedHeaders.XForwardedFor);

// ============================================
// Middleware Pipeline
// ============================================

// Request Logging
app.UseRequestLogging();

// Global Exception Handler
app.UseExceptionHandler();

// Development only
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Identity API v1");
        options.RoutePrefix = string.Empty; // Swagger at root
    });
}

// Routing
app.UseRouting();

// CORS
app.UseCors("AllowAll");

app.UseMiddleware<AuthRecaptchaMiddleware>();
app.UseAuthentication();
app.UseMiddleware<IdentityProductScopeMiddleware>();
app.UseMiddleware<AdminAuditMiddleware>();
app.UseAuthorization();

// Health Checks
app.MapHealthChecks("/health").AllowAnonymous();
// Ready: database, Redis and the message bus (MassTransit registers its own check).
app.MapHealthChecks("/health/ready").AllowAnonymous();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();

// Controllers
app.MapControllers();

// ============================================
// Database Migration and Idempotent Seed
// ============================================
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

    if (app.Environment.IsDevelopment())
    {
        try
        {
            Log.Information("Applying database migrations...");
            await dbContext.Database.MigrateAsync();
            Log.Information("Database migrations applied successfully");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Database migration skipped or failed - checking if seeding is possible");
        }
    }

    // Production migrations run in the dedicated --migrate-only container. The
    // idempotent seed still runs in the service so a configured bootstrap admin
    // can be created after that migration job completes.
    try
    {
        await Identity.Infrastructure.Seed.IdentitySeeder.SeedAsync(scope.ServiceProvider);
    }
    catch (Exception ex)
    {
        Log.Error(ex, "Seeding failed");
        if (app.Environment.IsProduction())
        {
            throw;
        }
    }
}

Log.Information("Identity API starting on {Urls}", builder.Configuration["ASPNETCORE_URLS"] ?? "http://localhost:5000");

app.Run();

// Make the implicit Program class public for integration tests
public partial class Program { }
