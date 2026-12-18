using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EduPlatform.Gateway.UnitTests.Infrastructure;
using Microsoft.Extensions.Caching.Distributed;

namespace EduPlatform.Gateway.UnitTests;

/// <summary>
/// Freezes the gateway behaviour that other services and the Angular clients depend on.
/// These tests must stay green through every hardening phase.
/// </summary>
[Collection(GatewayCollection.Name)]
public sealed class GatewayContractTests
{
    private readonly BackendFixture _fixture;

    public GatewayContractTests(BackendFixture fixture) => _fixture = fixture;

    [Theory]
    [InlineData("/api/auth/login", "identity")]
    [InlineData("/api/users", "identity")]
    [InlineData("/api/users/me", "identity")]
    [InlineData("/api/institutions/abc", "identity")]
    [InlineData("/api/configurations/public/maintenance", "identity")]
    [InlineData("/api/assignments/42", "coaching")]
    [InlineData("/api/coaching/cms/home", "coaching")]
    [InlineData("/api/coaching-admin/cms/home", "coaching")]
    [InlineData("/api/data-privacy/export", "coaching")]
    [InlineData("/api/speed-reading", "speed-reading")]
    [InlineData("/api/speed-reading/capabilities", "speed-reading")]
    [InlineData("/api/speed-reading/reading-texts/export/pdf", "speed-reading")]
    [InlineData("/api/support/submit", "notification")]
    [InlineData("/api/notifications", "notification")]
    [InlineData("/api/course-management/notifications", "notification")]
    [InlineData("/api/course-management/v1/me/profile", "course-management")]
    public async Task Routes_forward_to_the_owning_cluster_with_the_original_path(string path, string expectedCluster)
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString()));
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var echo = await EchoResponse.ReadAsync(response);
        echo.Cluster.Should().Be(expectedCluster);
        echo.Path.Should().Be($"/{expectedCluster}{path}");
    }

    [Fact]
    public async Task Protected_route_without_token_is_rejected_at_the_gateway()
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var response = await client.GetAsync("/api/users/me");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Anonymous_route_is_forwarded_without_token()
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var response = await client.GetAsync("/api/speed-reading/capabilities");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // An invitation link is opened before signing in: the page reads who invited whom (18.12.2026).
    [Theory]
    [InlineData("/api/course-management/public/teacher-invitations/abc")]
    [InlineData("/api/course-management/public/guardian-invitations/abc")]
    public async Task Course_management_invitation_links_are_read_without_a_token(string path)
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var echo = await EchoResponse.ReadAsync(response);
        echo.Cluster.Should().Be("course-management");
    }

    [Theory]
    [InlineData("/api/coaching/cms/newsletter/subscriptions")]
    [InlineData("/api/speed-reading/cms/newsletter/subscribe")]
    [InlineData("/api/speed-reading/cms/contact")]
    [InlineData("/api/speed-reading/bank-transfer/requests")]
    public async Task Public_write_routes_receive_the_gateway_resolved_client_ip_not_the_caller_copy(string path)
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = JsonContent.Create(new { email = "student@example.com" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString()));
        var clientIp = GatewayFactory.RandomClientIp();
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, clientIp);
        request.Headers.Add("X-EduPlatform-Client-IP", "198.18.0.66");

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var echo = await EchoResponse.ReadAsync(response);
        echo.Headers["X-EduPlatform-Client-IP"].Should().Be(clientIp);
    }

    [Fact]
    public async Task Gateway_service_list_is_available_to_system_admins_for_the_maintenance_screen()
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/gateway/services");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var services = await response.Content.ReadFromJsonAsync<string[]>();
        services.Should().Contain(["identity", "coaching", "notification", "speed-reading"]);
    }

    [Theory]
    [InlineData("/api/course-management/v1/me/profile")]
    [InlineData("/api/course-management/notifications")]
    [InlineData("/api/course-management/notifications/unread-count")]
    public async Task Course_management_paths_are_not_routed_when_the_product_is_disabled(string path)
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?> { ["CourseManagement:Enabled"] = "false" });
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString()));
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/api/billing/v1/catalog/coaching")]
    [InlineData("/api/billing/v1/admin/products")]
    public async Task Billing_paths_are_not_routed_when_billing_is_disabled(string path)
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?> { ["Billing:Enabled"] = "false" });
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>The mobile app asks before sign-in whether it must be updated; the rest of the push addresses stay closed.</summary>
    [Theory]
    [InlineData("GET", "/api/notifications/push/apps/maxkoc/version?platform=Android&version=0.1.0", HttpStatusCode.OK)]
    [InlineData("PUT", "/api/notifications/push/apps/maxkoc", HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/api/notifications/push/apps", HttpStatusCode.Unauthorized)]
    [InlineData("POST", "/api/notifications/push/devices", HttpStatusCode.Unauthorized)]
    public async Task Only_the_app_version_is_open_to_guests(string method, string path, HttpStatusCode expected)
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
        if (expected == HttpStatusCode.OK) (await EchoResponse.ReadAsync(response)).Cluster.Should().Be("notification");
    }

    [Fact]
    public async Task Billing_catalog_is_public_and_the_rest_of_billing_needs_a_signed_in_user()
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var catalog = new HttpRequestMessage(HttpMethod.Get, "/api/billing/v1/catalog/coaching");
        catalog.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var catalogResponse = await client.SendAsync(catalog);
        catalogResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(catalogResponse)).Cluster.Should().Be("billing");

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/api/billing/v1/admin/products");
        anonymous.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var anonymousResponse = await client.SendAsync(anonymous);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/api/billing/v1/admin/products");
        signedIn.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        signedIn.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var signedInResponse = await client.SendAsync(signedIn);
        signedInResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(signedInResponse)).Cluster.Should().Be("billing");
    }

    // İçerik servisi (ADR-002, 07.12.2026) is built in stages and goes live in one release at the end; until its
    // overlay sets Content:Enabled, the gateway does not route to it.
    [Theory]
    [InlineData("/api/content/v1/capabilities")]
    [InlineData("/api/content/v1/libraries")]
    public async Task Content_paths_are_not_routed_when_content_is_disabled(string path)
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?> { ["Content:Enabled"] = "false" });
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Content_needs_a_signed_in_user_when_its_overlay_enables_it()
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Content:Enabled"] = "true",
            ["ReverseProxy:Clusters:content-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/content"
        });
        using var client = gateway.CreateClient();

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/api/content/v1/libraries");
        anonymous.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var anonymousResponse = await client.SendAsync(anonymous);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/api/content/v1/libraries");
        signedIn.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        signedIn.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var signedInResponse = await client.SendAsync(signedIn);
        signedInResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var echo = await EchoResponse.ReadAsync(signedInResponse);
        echo.Cluster.Should().Be("content");
        echo.Path.Should().Be("/content/api/content/v1/libraries");
    }

    // ADR-002 F4 and ADR-004 L1.1: a package in the sandbox and a student's media file open without a session (the signed
    // token in the address is the key, checked by the content service); the rest of /api/content still needs one.
    [Theory]
    [InlineData("/api/content/sandbox/token/index.html")]
    [InlineData("/api/content/media/token/hls/master.m3u8")]
    public async Task Sandbox_and_media_addresses_open_without_a_session(string path)
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Content:Enabled"] = "true",
            ["ReverseProxy:Clusters:content-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/content"
        });
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var response = await client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(response)).Path.Should().Be("/content" + path);

        using var studio = new HttpRequestMessage(HttpMethod.Get, "/api/content/v1/libraries");
        studio.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var studioResponse = await client.SendAsync(studio);
        studioResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // Müfredat servisi (ADR-003, 07.12.2026): off until its overlay sets Curriculum:Enabled; its internal change-set
    // feed is never routed, only /api/curriculum.
    [Theory]
    [InlineData("/api/curriculum/v1/exams", "false", HttpStatusCode.NotFound)]
    [InlineData("/internal/curriculum/v1/change-sets", "true", HttpStatusCode.NotFound)]
    public async Task Curriculum_is_not_routed_when_disabled_and_its_internal_feed_never_is(string path, string enabled, HttpStatusCode expected)
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Curriculum:Enabled"] = enabled,
            ["ReverseProxy:Clusters:curriculum-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/curriculum"
        });
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Curriculum_needs_a_signed_in_user_when_its_overlay_enables_it()
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Curriculum:Enabled"] = "true",
            ["ReverseProxy:Clusters:curriculum-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/curriculum"
        });
        using var client = gateway.CreateClient();

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/api/curriculum/v1/exams");
        anonymous.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var anonymousResponse = await client.SendAsync(anonymous);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/api/curriculum/v1/exams");
        signedIn.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        signedIn.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var signedInResponse = await client.SendAsync(signedIn);
        signedInResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(signedInResponse)).Path.Should().Be("/curriculum/api/curriculum/v1/exams");
    }

    // Yapay zekâ servisi (ADR-005, 09.12.2026): off until its overlay sets Ai:Enabled; the internal API that services
    // call with the shared key is never routed, only /api/ai (the panel).
    [Theory]
    [InlineData("/api/ai/v1/uses", "false", HttpStatusCode.NotFound)]
    [InlineData("/internal/ai/v1/uses/content.question-draft/complete", "true", HttpStatusCode.NotFound)]
    public async Task Ai_is_not_routed_when_disabled_and_its_internal_api_never_is(string path, string enabled, HttpStatusCode expected)
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Ai:Enabled"] = enabled,
            ["ReverseProxy:Clusters:ai-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/ai"
        });
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Ai_needs_a_signed_in_user_when_its_overlay_enables_it()
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Ai:Enabled"] = "true",
            ["ReverseProxy:Clusters:ai-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/ai"
        });
        using var client = gateway.CreateClient();

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/api/ai/v1/uses");
        anonymous.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var anonymousResponse = await client.SendAsync(anonymous);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/api/ai/v1/uses");
        signedIn.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        signedIn.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var signedInResponse = await client.SendAsync(signedIn);
        signedInResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(signedInResponse)).Path.Should().Be("/ai/api/ai/v1/uses");
    }

    // maxöğren (ADR-004, 09.12.2026): off until its overlay sets Learning:Enabled; then it needs a signed-in user and
    // its internal endpoints are never routed.
    [Theory]
    [InlineData("/api/learning/v1/catalog", "false", HttpStatusCode.NotFound)]
    [InlineData("/internal/learning/v1/anything", "true", HttpStatusCode.NotFound)]
    public async Task Learning_is_not_routed_when_disabled_and_its_internal_endpoints_never_are(string path, string enabled, HttpStatusCode expected)
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Learning:Enabled"] = enabled,
            ["ReverseProxy:Clusters:learning-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/learning"
        });
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["Student"]));
        request.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());

        using var response = await client.SendAsync(request);

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Learning_needs_a_signed_in_user_when_its_overlay_enables_it()
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?>
        {
            ["Learning:Enabled"] = "true",
            ["ReverseProxy:Clusters:learning-cluster:Destinations:destination1:Address"] = $"{_fixture.Backend.BaseAddress}/learning"
        });
        using var client = gateway.CreateClient();

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/api/learning/v1/catalog");
        anonymous.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var anonymousResponse = await client.SendAsync(anonymous);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/api/learning/v1/catalog");
        signedIn.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["Student"]));
        signedIn.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var signedInResponse = await client.SendAsync(signedIn);
        signedInResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(signedInResponse)).Path.Should().Be("/learning/api/learning/v1/catalog");
    }

    // eduivme.com (19.11.2026): visitors read the site without signing in; editing it needs a signed-in user (the
    // service itself admits only the system admin).
    [Fact]
    public async Task The_eduivme_site_is_public_and_its_admin_needs_a_signed_in_user()
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var home = new HttpRequestMessage(HttpMethod.Get, "/api/site/home");
        home.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var homeResponse = await client.SendAsync(home);
        homeResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(homeResponse)).Cluster.Should().Be("site");

        using var anonymous = new HttpRequestMessage(HttpMethod.Get, "/api/site-admin/entries");
        anonymous.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var anonymousResponse = await client.SendAsync(anonymous);
        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/api/site-admin/entries");
        signedIn.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));
        signedIn.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var signedInResponse = await client.SendAsync(signedIn);
        signedInResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(signedInResponse)).Cluster.Should().Be("site");
    }

    [Fact]
    public async Task Other_routes_and_the_service_list_are_unchanged_when_course_management_is_disabled()
    {
        await using var gateway = _fixture.CreateGateway(new Dictionary<string, string?> { ["CourseManagement:Enabled"] = "false" });
        using var client = gateway.CreateClient();
        var token = GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]);

        using var routed = new HttpRequestMessage(HttpMethod.Get, "/api/notifications");
        routed.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        routed.Headers.Add(GatewayFactory.TestRemoteIpHeader, GatewayFactory.RandomClientIp());
        using var routedResponse = await client.SendAsync(routed);
        routedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        (await EchoResponse.ReadAsync(routedResponse)).Cluster.Should().Be("notification");

        using var list = new HttpRequestMessage(HttpMethod.Get, "/api/gateway/services");
        list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var listResponse = await client.SendAsync(list);
        listResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var services = await listResponse.Content.ReadFromJsonAsync<string[]>();
        services.Should().BeEquivalentTo(["identity", "coaching", "notification", "speed-reading", "billing", "site"]);
    }

    [Fact]
    public async Task Gateway_service_list_requires_authentication()
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var response = await client.GetAsync("/api/gateway/services");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Gateway_health_endpoints_stay_anonymous()
    {
        await using var gateway = _fixture.CreateGateway();
        using var client = gateway.CreateClient();

        using var health = await client.GetAsync("/health");
        using var live = await client.GetAsync("/health/live");

        health.StatusCode.Should().Be(HttpStatusCode.OK);
        (await health.Content.ReadAsStringAsync()).Should().Contain("Healthy");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [RedisFact]
    public async Task Service_maintenance_returns_503_with_the_message_field_the_admin_login_reads()
    {
        var settings = RedisTestServer.GatewaySettings();
        await using var gateway = _fixture.CreateGateway(settings);
        using var client = gateway.CreateClient();
        using var cache = RedisTestServer.CreateSharedCache();
        await cache.SetStringAsync("config:maintenance.notification", "true");
        try
        {
            using var userRequest = new HttpRequestMessage(HttpMethod.Get, "/api/notifications");
            userRequest.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["Student"]));
            using var adminRequest = new HttpRequestMessage(HttpMethod.Get, "/api/notifications");
            adminRequest.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                GatewayFactory.CreateToken(Guid.NewGuid().ToString(), roles: ["SystemAdmin"]));

            using var blocked = await client.SendAsync(userRequest);
            using var bypassed = await client.SendAsync(adminRequest);

            blocked.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            using var body = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync());
            body.RootElement.GetProperty("message").GetString().Should().NotBeNullOrWhiteSpace();
            body.RootElement.GetProperty("service").GetString().Should().Be("notification");
            bypassed.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await cache.RemoveAsync("config:maintenance.notification");
        }
    }
}
