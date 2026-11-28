using EduPlatform.Shared.Infrastructure.Extensions;
using EduPlatform.Shared.Infrastructure.Observability;
using MassTransit;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Payment.API;
using Payment.Infrastructure;

// 28.11.2026: the shared payment service (card on the owner's own iyzico/PayTR account; bank-statement reading).
// Products call it with the internal service key; only the providers' callbacks are public.
var builder = WebApplication.CreateBuilder(args);

var migrationOnly = args.Any(argument => string.Equals(argument, "--migrate-only", StringComparison.OrdinalIgnoreCase));

var connectionString = builder.Configuration["PAYMENT_CONNECTION_STRING"]
    ?? builder.Configuration.GetConnectionString("Payment")
    ?? throw new InvalidOperationException("Payment database connection is not configured.");

builder.Services.AddDbContext<PaymentDbContext>(options => options.UseNpgsql(connectionString));

if (migrationOnly)
{
    await using var migrationApp = builder.Build();
    await using var scope = migrationApp.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.MigrateAsync();
    return;
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient<IyzicoCardGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddHttpClient<PaytrCardGateway>(c => c.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddTransient<ICardGateway>(sp => sp.GetRequiredService<IyzicoCardGateway>());
builder.Services.AddTransient<ICardGateway>(sp => sp.GetRequiredService<PaytrCardGateway>());
builder.Services.AddScoped<PaymentOperations>();
// Merchant keys are encrypted with the persistent (in production certificate-protected) key ring.
builder.Services.AddPersistentDataProtection(builder.Configuration, "EduPlatform.Payment", builder.Environment.IsProduction());
builder.Services.AddEduPlatformOpenTelemetry(builder.Configuration, builder.Environment, "EduPlatform.Payment");

var rabbitHost = Environment.GetEnvironmentVariable("RABBITMQ_HOST") ?? builder.Configuration["RabbitMQ:Host"];
var rabbitUser = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_USER") ?? builder.Configuration["RabbitMQ:Username"];
var rabbitPassword = Environment.GetEnvironmentVariable("RABBITMQ_DEFAULT_PASS") ?? builder.Configuration["RabbitMQ:Password"];
var useRabbitMq = !string.IsNullOrWhiteSpace(rabbitHost) && !string.IsNullOrWhiteSpace(rabbitUser) && !string.IsNullOrWhiteSpace(rabbitPassword);
if (builder.Environment.IsProduction() && !useRabbitMq)
    throw new InvalidOperationException("Production payment events require RabbitMQ host and credentials.");

builder.Services.AddMassTransit(x =>
{
    x.AddEntityFrameworkOutbox<PaymentDbContext>(options =>
    {
        options.UsePostgres();
        // Tests read the published results from the outbox, so they switch delivery off.
        if (builder.Configuration.GetValue("Payments:OutboxDelivery", true)) options.UseBusOutbox();
        else options.UseBusOutbox(bus => bus.DisableDeliveryService());
        options.QueryDelay = TimeSpan.FromSeconds(builder.Configuration.GetValue("Payments:OutboxQueryDelaySeconds", 1));
    });
    if (useRabbitMq)
        x.UsingRabbitMq((context, bus) =>
        {
            bus.Host(rabbitHost!, "/", host => { host.Username(rabbitUser!); host.Password(rabbitPassword!); });
            bus.ConfigureEndpoints(context);
        });
    else
        x.UsingInMemory((context, bus) => bus.ConfigureEndpoints(context));
});

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddDbContextCheck<PaymentDbContext>("payment-db", tags: ["ready"]);

var app = builder.Build();
app.UseExceptionHandler();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapPaymentEndpoints();
app.Run();

public partial class Program;
