using Content.Application;

namespace Content.API;

public static class ContentPolicies
{
    /// <summary>
    /// F0: the system admin. Author and reviewer permissions come with F1, when the editors arrive (ADR-002).
    /// </summary>
    public const string Admin = "ContentAdmin";
}

/// <summary>The admin section "İçerik" (content studio): what the service knows, and the libraries.</summary>
public static class ContentEndpoints
{
    public const string Prefix = "/api/content/v1";

    public static void MapContentEndpoints(this WebApplication app)
    {
        var admin = app.MapGroup(Prefix).RequireAuthorization(ContentPolicies.Admin);

        admin.MapGet("/capabilities", () => Results.Ok(CapabilitiesResponse.Current));

        admin.MapGet("/libraries", (IContentLibraries libraries, CancellationToken cancellationToken) =>
            libraries.ListAsync(cancellationToken));
        admin.MapGet("/libraries/{id:guid}", async (Guid id, IContentLibraries libraries, CancellationToken cancellationToken) =>
            await libraries.GetAsync(id, cancellationToken) is { } library ? Results.Ok(library) : Results.NotFound());
        admin.MapPost("/libraries", async (CreateLibraryRequest request, IContentLibraries libraries, CancellationToken cancellationToken) =>
        {
            var library = await libraries.CreatePlatformAsync(request, cancellationToken);
            return Results.Created($"{Prefix}/libraries/{library.Id}", library);
        });
    }
}
