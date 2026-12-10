using EduPlatform.Shared.Curriculum;
using Coaching.Application;
using Coaching.API.Security;
using Coaching.Infrastructure;
using System.Net;
using System.Threading.RateLimiting;
using EduPlatform.Shared.Infrastructure.Extensions;
using EduPlatform.Shared.Infrastructure.Logging;
using EduPlatform.Shared.Infrastructure.Middleware;
using EduPlatform.Shared.Infrastructure.Observability;
using EduPlatform.Shared.Security.Extensions;
using EduPlatform.Shared.Security.Middleware;
using EduPlatform.Shared.Security.Services;
using Serilog;
using MassTransit;
using Coaching.Infrastructure.Data;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using DotNetEnv;

// Load .env file from solution root
var envPath = Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", ".env");
if (File.Exists(envPath))
{
    Env.Load(envPath);
}

var builder = WebApplication.CreateBuilder(args);
var migrationOnly = args.Any(argument =>
    string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));
// ADR-003 A5 (09.12.2026): a release can be rolled back to a named migration with the new image, before the previous image
// is started. Since 10.12.2026 the coaching_curriculum_backup schema is dropped: migrations below
// 20261208110000_StudentDataWithoutCatalogLinks cannot be undone this way any more (restore from a database backup).
var migrateToIndex = Array.FindIndex(args, argument => string.Equals(argument, "--migrate-to", StringComparison.OrdinalIgnoreCase));
var migrateTo = migrateToIndex >= 0
    ? (migrateToIndex + 1 < args.Length && !args[migrateToIndex + 1].StartsWith("--", StringComparison.Ordinal)
        ? args[migrateToIndex + 1] : throw new ArgumentException("--migrate-to needs a migration name, e.g. 20261208100000_GoalTargetsWithoutCatalogLinks."))
    : null;
migrationOnly |= migrateTo is not null;
var profileImportOnly = args.Any(argument => string.Equals(argument, "--import-identity-profiles", StringComparison.OrdinalIgnoreCase));

// Production deployments run migrations in a dedicated one-shot container.
// Keeping this mode separate from the web host avoids every replica racing to
// migrate the database during a rolling deployment.
if (migrationOnly || profileImportOnly)
{
    var migrationConnectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrEmpty(migrationConnectionString))
    {
        var host = Environment.GetEnvironmentVariable("POSTGRES_HOST") ?? "localhost";
        var port = Environment.GetEnvironmentVariable("POSTGRES_PORT") ?? "5432";
        var database = Environment.GetEnvironmentVariable("POSTGRES_DB_COACHING") ?? "coaching_db";
        var username = Environment.GetEnvironmentVariable("POSTGRES_USER") ?? "eduplatform";
        var password = Environment.GetEnvironmentVariable("POSTGRES_PASSWORD")
            ?? builder.Configuration["POSTGRES_PASSWORD"]
            ?? throw new InvalidOperationException("POSTGRES_PASSWORD is not configured.");
        migrationConnectionString = $"Host={host};Port={port};Database={database};Username={username};Password={password}";
    }

    builder.Services.AddDbContext<CoachingDbContext>(options =>
        options.UseNpgsql(migrationConnectionString, npgsqlOptions =>
            npgsqlOptions.MigrationsHistoryTable("__ef_migrations_history", "coaching")));

    builder.Services.AddHttpClient<Coaching.Application.Interfaces.ICoachingAgreementRepresentativeAuthorizationClient,
        Coaching.Infrastructure.ExternalServices.IdentityAuthorizationClient>(client => client.Timeout = TimeSpan.FromSeconds(30));
    builder.Services.AddHttpClient<Coaching.Infrastructure.ExternalServices.CoachingAccountDirectoryClient>(client => client.Timeout = TimeSpan.FromSeconds(30));
    builder.Services.AddScoped<Coaching.Application.Profiles.ICoachingAccountDirectory>(sp =>
        sp.GetRequiredService<Coaching.Infrastructure.ExternalServices.CoachingAccountDirectoryClient>());
    builder.Services.AddScoped<Coaching.Infrastructure.Profiles.CoachingProfileImporter>();
    await using var migrationApp = builder.Build();
    await using var migrationScope = migrationApp.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<CoachingDbContext>();
    if (migrateTo is not null)
    {
        var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(migrationDb);
        if (!migrationDb.Database.GetMigrations().Contains(migrateTo, StringComparer.Ordinal))
            throw new ArgumentException($"Unknown migration {migrateTo}.");
        await migrator.MigrateAsync(migrateTo);
        Console.WriteLine($"Koçluk database migrated to {migrateTo}.");
    }
    else if (migrationOnly) await migrationDb.Database.MigrateAsync();
    else
    {
        var snapshot = await migrationScope.ServiceProvider.GetRequiredService<Coaching.Infrastructure.ExternalServices.CoachingAccountDirectoryClient>()
            .GetLegacySnapshotAsync(CancellationToken.None);
        var report = await migrationScope.ServiceProvider.GetRequiredService<Coaching.Infrastructure.Profiles.CoachingProfileImporter>()
            .ImportAsync(snapshot, args.Contains("--apply", StringComparer.OrdinalIgnoreCase), CancellationToken.None);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report));
    }
    return;
}

// ============================================
// Serilog Configuration (Centralized)
// ============================================
builder.Host.UseCustomSerilog();
builder.Services.AddPersistentDataProtection(builder.Configuration, "EduPlatform.Coaching", builder.Environment.IsProduction());
builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.Coaching");

// ============================================
// Services
// ============================================

var coachingNewsletterRecaptchaOptions = builder.Configuration
    .GetSection(CoachingNewsletterRecaptchaOptions.SectionName)
    .Get<CoachingNewsletterRecaptchaOptions>()
    ?? new CoachingNewsletterRecaptchaOptions();
coachingNewsletterRecaptchaOptions.ApplyEnvironmentOverrides(builder.Configuration);
coachingNewsletterRecaptchaOptions.Validate();
builder.Services.AddSingleton(coachingNewsletterRecaptchaOptions);
builder.Services.AddHttpClient<ICoachingNewsletterRecaptchaValidator, CoachingNewsletterRecaptchaValidator>(client =>
{
    client.BaseAddress = new Uri("https://www.google.com/recaptcha/api/");
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("target-catalog-search", context =>
    {
        var userId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.User.FindFirst("sub")?.Value;
        return RateLimitPartition.GetFixedWindowLimiter(userId ?? "anonymous", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
    options.AddPolicy("study-planning-write", context =>
    {
        var userId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.User.FindFirst("sub")?.Value;
        return RateLimitPartition.GetFixedWindowLimiter(userId ?? "anonymous", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
    options.AddPolicy("public-newsletter-write", context =>
    {
        var gatewayAddress = context.Request.Headers["X-EduPlatform-Client-IP"].FirstOrDefault();
        var partitionKey = IPAddress.TryParse(gatewayAddress, out _)
            ? gatewayAddress!
            : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 8,
            Window = TimeSpan.FromMinutes(10),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });

    options.AddPolicy("payment-request", context =>
    {
        var userId = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
            ?? context.User.FindFirst("sub")?.Value;
        var partitionKey = !string.IsNullOrWhiteSpace(userId)
            ? $"user:{userId}"
            : $"address:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(10),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});

// Add Infrastructure (DbContext, Repositories)
builder.Services.AddInfrastructure(builder.Configuration);
// Roadmap D3: links in e-mails must point at the live site; production and staging refuse to start without it.
Coaching.Infrastructure.CoachingPublicUrl.Require(builder.Configuration,
    builder.Environment.IsProduction() || builder.Environment.IsStaging());
// Roadmap D1: short-lived memory of allowed subscription access (CoachingSubscriptionAccessMiddleware).
builder.Services.AddMemoryCache();

// Add Shared Infrastructure (Validators, Redis, RabbitMQ)
builder.Services.AddSharedInfrastructure(
    builder.Configuration, 
    typeof(Coaching.Application.DependencyInjection).Assembly);

// Authentication & authorization
builder.Services.AddCustomAuthentication(builder.Configuration);
builder.Services.AddCustomAuthorization();
InternalServiceAuthentication.ValidateConfiguration(builder.Configuration);

// Add Mediator Behaviors (Validation, Logging)
builder.Services.AddMediatorWithBehaviors(typeof(Coaching.Application.DependencyInjection).Assembly);

// Add MassTransit (for Publishing Events & Consuming)
builder.Services.AddMassTransit(x =>
{
    // Add all consumers from Application assembly
    x.AddConsumers(typeof(Coaching.Application.DependencyInjection).Assembly);

    x.AddEntityFrameworkOutbox<CoachingDbContext>(o =>
    {
        o.UsePostgres();
        o.UseBusOutbox();
    });

    x.AddConfigureEndpointsCallback((context, _, endpointConfigurator) =>
    {
        endpointConfigurator.UseMessageRetry(retry =>
            retry.Exponential(5, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5)));
        endpointConfigurator.UseEntityFrameworkOutbox<CoachingDbContext>(context);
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

        // Configure endpoints for added consumers
        cfg.ConfigureEndpoints(context);
    });
});

// ADR-003: the curriculum service away → 503, its refusals keep their status (before the global handler: order matters).
builder.Services.AddCurriculumExceptionHandler();
// Add Global Exception Handler
builder.Services.AddGlobalExceptionHandler();

// Add Application (MediatR)
builder.Services.AddApplication();

// Add Controllers
builder.Services.AddControllers()
    .AddEduPlatformApiConventions()
    .AddJsonOptions(options => Coaching.API.CoachingApiJson.Configure(options.JsonSerializerOptions));
builder.Services.AddEduPlatformApiVersioning();

// Add Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new()
    {
        Title = "EduPlatform Coaching API",
        Version = "v1",
        Description = "Coaching and Mentoring Service"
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

// Add Health Checks
builder.Services.AddHealthChecks()
    .AddDbContextCheck<CoachingDbContext>("database", tags: ["ready"]);

var app = builder.Build();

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
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Coaching API v1");
        options.RoutePrefix = string.Empty; // Swagger at root
    });
}

// Routing
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<ProductScopeMiddleware>("coaching");
app.UseRateLimiter();
app.UseMiddleware<Coaching.API.Security.CoachingSubscriptionAccessMiddleware>();
app.UseMiddleware<AdminAuditMiddleware>();
app.UseAuthorization();

// Health Checks
app.MapHealthChecks("/health").AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
}).AllowAnonymous();
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
}).AllowAnonymous();

// Controllers
app.MapControllers();

// ============================================
// Database Migration (Development only)
// ============================================
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<CoachingDbContext>();
    
    try
    {
        Log.Information("Applying database migrations...");
        await dbContext.Database.MigrateAsync();
        Log.Information("Database migrations applied successfully");
    }
    catch (Exception ex)
    {
        Log.Warning(ex, "Database migration failed - database might not be running");
    }
}

Log.Information("Coaching API starting on {Urls}", builder.Configuration["ASPNETCORE_URLS"] ?? "http://localhost:5000");

app.Run();

// Make the implicit Program class public for integration tests
public partial class Program { }
