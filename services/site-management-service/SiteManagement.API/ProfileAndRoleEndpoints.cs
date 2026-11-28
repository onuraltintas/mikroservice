using System.Security.Claims;
using SiteManagement.Application;
using SiteManagement.API.Security;
using SiteManagement.Infrastructure;

namespace SiteManagement.API;

public static class ProfileAndRoleEndpoints
{
    public static void MapProfileAndRoleEndpoints(this WebApplication app)
    {
        // ---- Herkese Açık Davet Önizleme & Server-to-Server E-posta Doğrulama ----
        var pub = app.MapGroup("/api/site-management/v1/public").AllowAnonymous();

        pub.MapGet("/invitations/{token}/preview", async (
            string token,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.GetPublicInvitationPreviewAsync(token, ct)));

        pub.MapPost("/invitations/verify-email", async (
            VerifyInviteEmailRequest request,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var isValid = await ops.VerifyInvitationEmailAsync(request.Token, request.Email, ct);
            return Results.Ok(new VerifyInviteEmailResponse(isValid));
        });

        var api = app.MapGroup("/api/site-management/v1").RequireAuthorization("SiteManagement");

        // ---- İlk Giriş Profil Okuma & Tamamlama & Onboarding Durumu ----
        api.MapGet("/me/onboarding-state", async (
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.GetMyOnboardingStateAsync(GetUserId(user), GetEmail(user), ct)));

        // ---- Site Arama (Site Kodu / Ad / Şehir) & Katılım Talebi Gönderme ----
        api.MapGet("/properties/directory", async (
            string? q,
            string? joinCode,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.SearchPropertiesDirectoryAsync(q, joinCode, ct)));

        api.MapPost("/join-requests", async (
            CreateJoinRequestDto request,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var (ok, error, created) = await ops.CreateJoinRequestAsync(GetUserId(user), GetEmail(user), request, ct);
            return ok ? Results.Created("/api/site-management/v1/me/onboarding-state", created) : Results.BadRequest(new { message = error });
        });
        api.MapGet("/me/profile", async (
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var profile = await ops.GetMyProfileAsync(GetUserId(user), GetEmail(user), ct);
            return Results.Ok(profile);
        });

        api.MapPut("/me/profile", async (
            CompleteUserProfileRequest request,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.FullName))
                return Results.BadRequest(new { code = "Profile.FullNameRequired", message = "Ad soyad zorunludur." });
            if (!request.AcceptKvkk)
                return Results.BadRequest(new { code = "Profile.KvkkRequired", message = "Devam etmek için KVKK Aydınlatma Metni onayı gereklidir." });

            var saved = await ops.CompleteMyProfileAsync(GetUserId(user), GetEmail(user), request, ct);
            return Results.Ok(saved);
        });

        // ---- Davet Linki Kabul ----
        api.MapPost("/invitations/{token}/accept", async (
            string token,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var (ok, error, propertyId, role) = await ops.AcceptInvitationByTokenAsync(token, GetUserId(user), GetEmail(user), ct);
            return ok ? Results.Ok(new { propertyId, role }) : Results.BadRequest(new { message = error });
        });

        // ---- Site Yöneticisi -> Denetmen / Üye Yetki Yönetimi ----
        var propApi = api.MapGroup("/properties/{propertyId:guid}").RequirePropertyRoles(PropertyRoleSets.Manager);

        propApi.MapGet("/members", async (
            Guid propertyId,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
            Results.Ok(await ops.GetMembersAndInvitationsAsync(propertyId, ct)));

        propApi.MapPost("/members/assign-role", async (
            Guid propertyId,
            AssignPropertyRoleRequest request,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var (ok, error, member) = await ops.AssignRoleAsync(propertyId, request, GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return ok ? Results.Ok(member) : Results.BadRequest(new { message = error });
        });

        propApi.MapDelete("/members/{membershipId:guid}", async (
            Guid propertyId,
            Guid membershipId,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var (ok, error) = await ops.RevokeMembershipAsync(propertyId, membershipId, GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return ok ? Results.NoContent() : Results.BadRequest(new { message = error });
        });

        propApi.MapPost("/invitations", async (
            Guid propertyId,
            CreatePropertyInvitationRequest request,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email))
                return Results.BadRequest(new { code = "Invitation.EmailRequired", message = "E-posta adresi zorunludur." });

            var (ok, error, inv) = await ops.CreateInvitationAsync(propertyId, request, GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return ok ? Results.Created($"/api/site-management/v1/properties/{propertyId}/members", inv) : Results.BadRequest(new { message = error });
        });

        // ---- Site Yöneticisi -> Bekleyen Katılım Taleplerini Görüntüleme & Onay/Red ----
        propApi.MapGet("/join-requests", async (
            Guid propertyId,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var (ok, error, items) = await ops.GetPropertyJoinRequestsAsync(propertyId, GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return ok ? Results.Ok(items) : Results.BadRequest(new { message = error });
        });

        propApi.MapPost("/join-requests/{requestId:guid}/review", async (
            Guid propertyId,
            Guid requestId,
            ReviewJoinRequestDto request,
            ClaimsPrincipal user,
            ISiteManagementProfileAndRoleOperations ops,
            CancellationToken ct) =>
        {
            var (ok, error, updated) = await ops.ReviewJoinRequestAsync(propertyId, requestId, request, GetUserId(user), user.IsInRole("SystemAdmin"), ct);
            return ok ? Results.Ok(updated) : Results.BadRequest(new { message = error });
        });
    }

    private static Guid GetUserId(ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    private static string? GetEmail(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");
}
