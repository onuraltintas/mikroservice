using System.Security.Claims;
using EduPlatform.Shared.Infrastructure.Extensions;
using EduPlatform.Shared.Infrastructure.Observability;
using EduPlatform.Shared.Security.Extensions;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using SiteManagement.API;
using SiteManagement.Application;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Charges;

var builder = WebApplication.CreateBuilder(args);

var migrationOnly = args.Any(argument =>
    string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));

var connectionString = builder.Configuration["SITE_MANAGEMENT_CONNECTION_STRING"]
    ?? builder.Configuration.GetConnectionString("SiteManagement")
    ?? throw new InvalidOperationException("Site management database connection is not configured.");

builder.Services.AddDbContext<SiteManagementDbContext>(options => options.UseNpgsql(connectionString));

if (migrationOnly)
{
    await using var migrationApp = builder.Build();
    await using var migrationScope = migrationApp.Services.CreateAsyncScope();
    var migrationDb = migrationScope.ServiceProvider.GetRequiredService<SiteManagementDbContext>();
    var hasMigrations = migrationDb.Database.GetMigrations().Any();
    if (hasMigrations)
        await migrationDb.Database.MigrateAsync();
    else
        await migrationDb.Database.EnsureCreatedAsync();
    return;
}

builder.Services.AddScoped<ISiteManagementStore, SiteManagementStore>();
builder.Services.AddScoped<ISiteManagementOperations, SiteManagementOperations>();
builder.Services.AddScoped<ISiteManagementFinanceOperations, SiteManagementFinanceOperations>();
builder.Services.AddScoped<ISiteManagementPhase3Operations, SiteManagementPhase3Operations>();
builder.Services.AddScoped<ISiteManagementPhase5Operations, SiteManagementPhase5Operations>();
builder.Services.AddScoped<ISiteManagementProfileAndRoleOperations, SiteManagementProfileAndRoleOperations>();
builder.Services.AddScoped<ISitePdfReportService, QuestPdfReportService>();
builder.Services.AddScoped<ChargeOperations>();
// 16.12.2026: the site's own bills (Ödenecekler).
builder.Services.AddScoped<SiteManagement.Infrastructure.Payables.PayableOperations>();
// Bills are read by local tools in the image (pdftoppm, zbarimg, tesseract); no AI service.
builder.Services.AddSingleton<SiteManagement.Infrastructure.Payables.IInvoiceTools, SiteManagement.Infrastructure.Payables.CliInvoiceTools>();
builder.Services.AddSingleton<SiteManagement.Infrastructure.Payables.InvoiceReader>();
// 15.12.2026: receipts on payments, bills shown to residents and how long files are kept (SiteManagement:Retention).
builder.Services.AddSingleton(SiteManagement.Infrastructure.Files.SiteFileRetention.From(builder.Configuration));
builder.Services.AddScoped<SiteManagement.Infrastructure.Files.SiteFileOperations>();
builder.Services.AddScoped<SiteManagement.Infrastructure.Imports.LegacyImport>();
builder.Services.AddSingleton(new SiteManagement.Infrastructure.Payments.SiteFileStorageOptions(
    builder.Configuration["SiteManagement:Attachments:RootPath"] ?? Path.Combine(Path.GetTempPath(), "site-management-attachments")));
builder.Services.AddScoped<SiteManagement.Infrastructure.Payments.PaymentChannelOperations>();
// Card payments and statement reading: the shared payment service (28.11.2026).
builder.Services.AddHttpClient<SiteManagement.Infrastructure.Payments.IPaymentService, SiteManagement.Infrastructure.Payments.PaymentServiceClient>(c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<SiteManagement.Infrastructure.Payments.CardPaymentOperations>();
builder.Services.AddScoped<SiteManagement.Infrastructure.Payments.PayLinkOperations>();
builder.Services.AddScoped<SiteManagement.Infrastructure.Notifications.NotificationOperations>();
builder.Services.AddScoped<SiteManagement.Infrastructure.GeneralMeetings.GeneralMeetingOperations>();
builder.Services.AddHttpClient<SiteManagement.Infrastructure.Notifications.IInboxReadCounts, SiteManagement.Infrastructure.Notifications.NotificationInboxReadCounts>(c => c.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddScoped<SiteManagement.Infrastructure.Reports.ReportOperations>();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<SiteManagement.Infrastructure.Billing.SiteBillingPlans>(c => c.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddHttpClient<SiteManagement.API.ContactCaptcha>(c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<SiteManagement.Infrastructure.Billing.PropertyPlans>();
if (builder.Configuration.GetValue("SiteManagement:RunJobs", !builder.Environment.IsEnvironment("Testing")))
{
    builder.Services.AddHostedService<FinanceScheduler>();
    builder.Services.AddHostedService<SiteManagement.Infrastructure.Notifications.NotificationDispatcher>();
}
builder.Services.AddScoped<ISiteManagementAccountErasureService, SiteManagementAccountErasureService>();
// Review K6: the shared, persistent (and in production certificate-protected) key ring. Card keys moved to the payment
// service and push to notification-service (28.11.2026).
builder.Services.AddPersistentDataProtection(builder.Configuration, "EduPlatform.SiteManagement", builder.Environment.IsProduction());
// Review K6: the pass-through scanner only in Development/Testing; elsewhere uploads stay closed until ClamAV is wired.
// 15.12.2026: SiteManagement:Attachments:Scanner:Provider=ClamAv sends every file to the shared clamd first.
var scanner = builder.Configuration.GetSection("SiteManagement:Attachments:Scanner");
if (string.Equals(scanner["Provider"], "ClamAv", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<ISiteAttachmentScanner>(new ClamAvSiteAttachmentScanner(scanner["Host"] ?? "clamav",
        int.TryParse(scanner["Port"], out var clamPort) ? clamPort : 3310, TimeSpan.FromSeconds(int.TryParse(scanner["TimeoutSeconds"], out var clamWait) ? clamWait : 20)));
else if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
    builder.Services.AddSingleton<ISiteAttachmentScanner, DevelopmentSiteAttachmentScanner>();
else
    builder.Services.AddSingleton<ISiteAttachmentScanner, UnavailableSiteAttachmentScanner>();
builder.Services.AddScoped<ISiteAttachmentService>(sp => new LocalSiteAttachmentService(
    sp.GetRequiredService<SiteManagementDbContext>(),
    sp.GetRequiredService<ISiteAttachmentScanner>(),
    sp.GetRequiredService<TimeProvider>(),
    builder.Configuration["SiteManagement:Attachments:RootPath"] ?? Path.Combine(Path.GetTempPath(), "site-management-attachments")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();

builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.SiteManagement");

var rabbitHost = Environment.GetEnvironmentVariable("RABBITMQ_HOST") ?? builder.Configuration["RabbitMQ:Host"];
var rabbitUser = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_USER") ?? builder.Configuration["RabbitMQ:Username"];
var rabbitPassword = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_PASS") ?? builder.Configuration["RabbitMQ:Password"];
var useRabbitMq = !string.IsNullOrWhiteSpace(rabbitHost)
    && !string.IsNullOrWhiteSpace(rabbitUser)
    && !string.IsNullOrWhiteSpace(rabbitPassword);

if (builder.Environment.IsProduction() && !useRabbitMq)
    throw new InvalidOperationException("Production Site Management event delivery requires RabbitMQ host and credentials.");

builder.Services.AddMassTransit(x =>
{
    x.AddConsumer<SiteManagement.Infrastructure.Payments.PaymentCheckoutCompletedConsumer>()
        .Endpoint(e => e.Name = SiteManagement.Infrastructure.Payments.PaymentCheckoutCompletedConsumer.Queue);
    x.AddEntityFrameworkOutbox<SiteManagementDbContext>(options =>
    {
        options.UsePostgres();
        // Tests read what would have been sent from the outbox, so they switch delivery off.
        if (builder.Configuration.GetValue("SiteManagement:OutboxDelivery", true)) options.UseBusOutbox();
        else options.UseBusOutbox(bus => bus.DisableDeliveryService());
        options.QueryDelay = TimeSpan.FromSeconds(builder.Configuration.GetValue("SiteManagement:OutboxQueryDelaySeconds", 1));
    });

    if (useRabbitMq)
    {
        x.UsingRabbitMq((context, bus) =>
        {
            bus.Host(rabbitHost!, "/", host =>
            {
                host.Username(rabbitUser!);
                host.Password(rabbitPassword!);
            });
            bus.ConfigureEndpoints(context);
        });
    }
    else
    {
        x.UsingInMemory((context, bus) => bus.ConfigureEndpoints(context));
    }
});

builder.Services.AddCustomAuthentication(builder.Configuration);
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SiteManagement", policy => policy.RequireAuthenticatedUser()
        .RequireClaim("platform_product", "site-management")
        .RequireAssertion(context => Guid.TryParse(context.User.FindFirstValue("sub"), out var id) && id != Guid.Empty));

    options.AddPolicy("SiteManagementAdmin", policy => policy.RequireAuthenticatedUser()
        .RequireRole("SystemAdmin")
        .RequireAssertion(context => Guid.TryParse(context.User.FindFirstValue("sub"), out var id) && id != Guid.Empty));
});

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<SiteManagementDbContext>("site-management-db", tags: ["ready"]);

var app = builder.Build();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

// Public CMS & foundation endpoints (anonymous)
var publicApi = app.MapGroup("/api/site-management/v1").AllowAnonymous();
publicApi.MapGet("/foundation", () => Results.Ok(new
{
    product = "site-management",
    phase = "phase-0-foundation",
    paymentProvider = "manual",
    bankFeedProvider = "statement-file",
    capabilities = new[]
    {
        "multi-tenant-property-hierarchy",
        "immutable-ledger-schema",
        "bidirectional-bank-statement-ready",
        "v2-payment-gateway-ready",
        "public-cms"
    }
}));

publicApi.MapGet("/cms/public", async (ISiteManagementStore store, CancellationToken cancellationToken) =>
{
    var sections = await store.GetPublishedCmsSectionsAsync(cancellationToken);
    return Results.Ok(new { sections });
});

// SystemAdmin endpoints (consumed by clients/admin-panel)
var adminApi = app.MapGroup("/api/site-management/v1/admin").RequireAuthorization("SiteManagementAdmin");
adminApi.MapGet("/overview", async (ISiteManagementStore store, CancellationToken cancellationToken) =>
{
    var overview = await store.GetAdminOverviewAsync(cancellationToken);
    return Results.Ok(overview);
});

// Authenticated product endpoints (PropertyManager, Auditor, Resident)
var productApi = app.MapGroup("/api/site-management/v1").RequireAuthorization("SiteManagement");
productApi.MapGet("/me/context", (ClaimsPrincipal user) =>
{
    var userId = user.FindFirstValue("sub");
    var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");
    var impersonatedBy = user.FindFirstValue("impersonated_by");
    return Results.Ok(new
    {
        userId,
        email,
        product = "site-management",
        impersonatedBy
    });
});

app.MapPhase1Endpoints();
app.MapPhase2FinanceEndpoints();
app.MapChargeEndpoints();
app.MapPaymentChannelEndpoints();
app.MapPayableEndpoints();
app.MapCardPaymentEndpoints();
app.MapPayLinkEndpoints();
app.MapNotificationEndpoints();
app.MapReportEndpoints();
app.MapPlanAndCompanyEndpoints();
app.MapPublicContentEndpoints();
app.MapContactInquiryEndpoints();
app.MapPhase3Endpoints();
app.MapPhase5Endpoints();
app.MapProfileAndRoleEndpoints();
app.MapPhase6Endpoints();
app.MapFileEndpoints();
app.MapGeneralMeetingEndpoints();
app.MapLegislationEndpoints();

app.Run();

public partial class Program;
