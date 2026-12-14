using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace SiteManagement.IntegrationTests;

/// <summary>15.12.2026: a user asks from the app for their account to be deleted; recorded once a month at most.</summary>
[Collection(SiteManagementCollection.Name)]
public sealed class AccountDeletionRequestTests(SiteManagementHost host)
{
    [Fact]
    public async Task A_deletion_request_is_recorded_once_and_answered_with_what_happens_next()
    {
        var user = Guid.NewGuid();
        var client = host.Client(user);
        var first = await client.PostAsJsonAsync("/api/site-management/v1/me/deletion-request", new { reason = "Taşındım" });
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Contains("30 gün", await first.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync("/api/site-management/v1/me/deletion-request", new { reason = "" })).StatusCode);
        await using var db = host.NewDb();
        Assert.Equal(1, await db.AuditLogEntries.CountAsync(a => a.ActorUserId == user && a.Action == "AccountDeletionRequested"));
    }
}
