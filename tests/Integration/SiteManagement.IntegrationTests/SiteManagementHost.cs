using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Shared.IntegrationTests.Fixtures;
using SiteManagement.Domain;
using SiteManagement.Infrastructure;
using SiteManagement.Infrastructure.Notifications;

namespace SiteManagement.IntegrationTests;

/// <summary>The real service host on PostgreSQL, with one property and a member in every role.</summary>
public sealed class SiteManagementHost : IAsyncLifetime
{
    public const string Secret = "site-management-tests-secret-0123456789-abcdefghijklmnop";
    public const string WebhookSecret = "site-management-webhook-secret-0123456789";
    private const string Issuer = "eduplatform.identity";
    private const string Audience = "eduplatform.api";
    private readonly PostgresFixture _postgres = new();

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;
    /// <summary>Stands in for the notification service's broadcast read counts.</summary>
    public FakeInboxReadCounts InboxReads { get; } = new();
    /// <summary>Stands in for the shared payment service (card accounts, checkouts, statement reading).</summary>
    public FakePaymentService Payments { get; } = new();
    public Guid PropertyId { get; private set; }
    public Guid OtherPropertyId { get; private set; }
    public Guid UnitA1 { get; private set; }
    public Guid UnitA2 { get; private set; }
    public Guid AccountId { get; private set; }

    public Guid Manager { get; } = Guid.NewGuid();
    public Guid Board { get; } = Guid.NewGuid();
    public Guid Auditor { get; } = Guid.NewGuid();
    public Guid Owner { get; } = Guid.NewGuid();
    public Guid Tenant { get; } = Guid.NewGuid();
    public Guid Staff { get; } = Guid.NewGuid();
    public Guid Outsider { get; } = Guid.NewGuid();
    public Guid OtherManager { get; } = Guid.NewGuid();
    public Guid SystemAdmin { get; } = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _postgres.InitializeAsync();
        await using (var db = NewDb())
            await db.Database.MigrateAsync();

        Factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("SITE_MANAGEMENT_CONNECTION_STRING", _postgres.ConnectionString);
            builder.UseSetting("JWT_SECRET", Secret);
            builder.UseSetting("JWT_ISSUER", Issuer);
            builder.UseSetting("JWT_AUDIENCE", Audience);
            builder.UseSetting("JWT_KEY_ID", "tests");
            builder.UseSetting("AllowedHosts", "*");
            builder.UseSetting("SiteManagement:Payments:iyzico:WebhookSecret", WebhookSecret);
            // Messages stay in the bus outbox, so tests can read what would have been sent.
            builder.UseSetting("SiteManagement:OutboxQueryDelaySeconds", "3600");
            builder.UseSetting("SiteManagement:OutboxDelivery", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IInboxReadCounts>();
                services.AddSingleton<IInboxReadCounts>(InboxReads);
                services.RemoveAll<SiteManagement.Infrastructure.Payments.IPaymentService>();
                services.AddSingleton<SiteManagement.Infrastructure.Payments.IPaymentService>(Payments);
            });
        });

        PropertyId = await SetupAsync(Manager, "Çınar Park");
        OtherPropertyId = await SetupAsync(OtherManager, "Lale Apartmanı");

        await using var seed = NewDb();
        var units = await seed.Units.Where(u => u.PropertyId == PropertyId).OrderBy(u => u.UnitNumber).ToListAsync();
        UnitA1 = units[0].Id;
        UnitA2 = units[1].Id;
        AccountId = (await seed.FinancialAccounts.FirstAsync(a => a.PropertyId == PropertyId)).Id;
        var now = DateTimeOffset.UtcNow;
        foreach (var (user, role) in new[]
                 {
                     (Board, PropertyRole.BoardMember), (Auditor, PropertyRole.Auditor), (Owner, PropertyRole.ResidentOwner),
                     (Tenant, PropertyRole.ResidentTenant), (Staff, PropertyRole.Staff)
                 })
        {
            seed.PropertyMemberships.Add(new PropertyMembership
            {
                Id = Guid.NewGuid(), PropertyId = PropertyId, IdentityUserId = user, Role = role, IsActive = true, CreatedAtUtc = now
            });
        }

        seed.UnitOccupancies.Add(new UnitOccupancy
        {
            Id = Guid.NewGuid(), PropertyId = PropertyId, UnitId = UnitA1, IdentityUserId = Owner, Role = OccupancyRole.Owner,
            FullName = "Malik Kişi", StartDate = new DateOnly(2025, 1, 1), IsActive = true, CreatedAtUtc = now
        });
        seed.UnitOccupancies.Add(new UnitOccupancy
        {
            Id = Guid.NewGuid(), PropertyId = PropertyId, UnitId = UnitA1, IdentityUserId = Tenant, Role = OccupancyRole.Tenant,
            FullName = "Kiracı Kişi", StartDate = new DateOnly(2026, 10, 1), IsActive = true, CreatedAtUtc = now
        });
        await seed.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    public SiteManagementDbContext NewDb() =>
        new(new DbContextOptionsBuilder<SiteManagementDbContext>().UseNpgsql(_postgres.ConnectionString).Options);

    public HttpClient Client(Guid? userId, bool systemAdmin = false, string? email = null)
    {
        var client = Factory.CreateClient();
        if (userId is null) return client;
        var claims = new List<Claim>
        {
            new("sub", userId.Value.ToString()),
            new("email", email ?? $"{userId:N}@example.invalid"),
            new("platform_product", "site-management"),
            new(ClaimTypes.Role, systemAdmin ? "SystemAdmin" : "SiteMember")
        };
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)) { KeyId = "tests" };
        var token = new JwtSecurityToken(Issuer, Audience, claims, expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        return client;
    }

    public async Task<Guid> SetupAsync(Guid manager, string name, int units = 2)
    {
        var response = await Client(manager).PostAsJsonAsync("/api/site-management/v1/properties/setup", new
        {
            name,
            propertyType = 1,
            city = "Yozgat",
            monthlyLateFeePercent = 5m,
            openingAccountName = "Banka",
            openingAccountType = 2,
            bankName = "Banka",
            iban = "TR000000000000000000000000",
            openingBalanceMinorUnits = 0,
            blocks = new[] { new { name = "A Blok", floorCount = 1, unitsPerFloor = units, unitPrefix = "A" } }
        });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<SetupResponse>();
        return body!.PropertyId;
    }

    private sealed record SetupResponse(Guid PropertyId);
}

[CollectionDefinition(Name)]
public sealed class SiteManagementCollection : ICollectionFixture<SiteManagementHost>
{
    public const string Name = "site-management-host";
}

public sealed class FakeInboxReadCounts : IInboxReadCounts
{
    public System.Collections.Concurrent.ConcurrentDictionary<Guid, int> Reads { get; } = new();

    public Task<IReadOnlyDictionary<Guid, BroadcastReads>?> GetAsync(IReadOnlyCollection<Guid> broadcastIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, BroadcastReads>?>(broadcastIds.ToDictionary(id => id, id => new BroadcastReads(id, 0, Reads.GetValueOrDefault(id))));
}
