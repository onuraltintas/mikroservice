using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Payment.Infrastructure;
using Shared.IntegrationTests.Fixtures;

namespace Payment.IntegrationTests;

/// <summary>The real payment service on PostgreSQL; iyzico and PayTR answer from <see cref="Providers"/>.</summary>
public sealed class PaymentHost : IAsyncLifetime
{
    public const string InternalKey = "payment-tests-internal-key-0123456789-abcdefghij";
    private readonly PostgresFixture _postgres = new();

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    public FakeProviders Providers { get; } = new();

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("PAYMENT_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("INTERNAL_SERVICE_API_KEY", InternalKey);
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("Payments:OutboxDelivery", "false");
            builder.UseSetting("Payments:OutboxQueryDelaySeconds", "3600");
            builder.UseSetting("Payments:PublicBaseUrls:site-takip", "https://onalsitetakip.com");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<IyzicoCardGateway>().ConfigurePrimaryHttpMessageHandler(() => Providers);
                services.AddHttpClient<PaytrCardGateway>().ConfigurePrimaryHttpMessageHandler(() => Providers);
            });
        });
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PaymentDbContext>().Database.MigrateAsync();
    }

    public HttpClient Internal()
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Internal-Service-Key", InternalKey);
        return client;
    }

    public HttpClient Public() => Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    public PaymentDbContext NewDb() => new(new DbContextOptionsBuilder<PaymentDbContext>().UseNpgsql(_postgres.ConnectionString).Options);

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

/// <summary>iyzico and PayTR: answers per path; the iyzico retrieve answer can be set per token.</summary>
public sealed class FakeProviders : HttpMessageHandler
{
    public Dictionary<string, string> IyzicoDetails { get; } = new();
    public List<string> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Calls) Calls.Add(request.RequestUri.Host + path);
        string json;
        if (path == "/odeme/api/get-token") json = """{"status":"success","token":"paytr-token"}""";
        else if (path.EndsWith("/checkoutform/initialize/auth/ecom", StringComparison.Ordinal)) json = """{"status":"success","token":"iyz-token","paymentPageUrl":"https://sandbox-cpp.iyzipay.com?token=iyz-token"}""";
        else if (path.EndsWith("/checkoutform/auth/ecom/detail", StringComparison.Ordinal))
        {
            var token = JsonDocument.Parse(body).RootElement.GetProperty("token").GetString()!;
            json = IyzicoDetails.TryGetValue(token, out var answer) ? answer : """{"status":"failure","errorMessage":"unknown token"}""";
        }
        else return new HttpResponseMessage(HttpStatusCode.NotFound);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

[CollectionDefinition(Name)]
public sealed class PaymentCollection : ICollectionFixture<PaymentHost>
{
    public const string Name = "payment";
}
