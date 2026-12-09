using System.Text.Json;
using System.Text.Json.Serialization;
using Ai.Application;
using Ai.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ai.Infrastructure;

public sealed class AiBootstrapOptions
{
    public const string Section = "Ai:Bootstrap";
    /// <summary>
    /// When set and no Claude provider exists yet, the migration step registers Anthropic with this key (the key that
    /// content-service used before ADR-005). Afterwards providers are managed in the panel only.
    /// </summary>
    public string? AnthropicApiKey { get; set; }
    public string AnthropicModel { get; set; } = "claude-sonnet-5-5";
    public string AnthropicBaseUrl { get; set; } = "https://api.anthropic.com/v1";
}

/// <summary>
/// The first load, run by the migration step (ADR-005 decision 8): the uses and prompts that existed in code before
/// ai-service, so nothing has to be typed in by hand on day one. It only adds what is missing and never changes a use,
/// prompt, provider or model that is already there: after the first load the panel is the only source.
/// </summary>
public static class AiBootstrap
{
    private sealed record SeedUse(string Key, string Name, string OwnerService, DataClass DataClass, RouteMode DefaultRoute, int MaxOutputTokens,
        double Temperature, bool ThinkingOff, string[] OwnerPaths, string SystemText, string UserTemplate, string? Note);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static async Task SeedAsync(AiDbContext db, IApiKeyProtector keys, AiBootstrapOptions options, DateTimeOffset now, CancellationToken cancellationToken)
    {
        AiModel? claude = null;
        if (!string.IsNullOrWhiteSpace(options.AnthropicApiKey) && !await db.Providers.AnyAsync(item => item.Kind == ProviderKind.Anthropic, cancellationToken))
        {
            var provider = AiProvider.Create("Anthropic", ProviderKind.Anthropic, options.AnthropicBaseUrl, keys.Protect(options.AnthropicApiKey.Trim()), now);
            // Prices are not known here; the admin enters them in the panel (until then the ledger shows 0 TL for this model).
            claude = AiModel.Create(provider.Id, "Claude", options.AnthropicModel, new ModelCapabilities(JsonSupport.Limited, false, true, true),
                ModelPrices.Free, [DataClass.D0], 8000, now);
            db.Providers.Add(provider);
            db.Models.Add(claude);
        }

        var existing = await db.Uses.Select(item => item.Key).ToListAsync(cancellationToken);
        foreach (var seed in ReadSeed().Where(seed => !existing.Contains(seed.Key)))
        {
            var use = AiUse.Create(seed.Key, seed.Name, seed.OwnerService, seed.DataClass, now);
            use.Configure(seed.DefaultRoute, claude is null ? [] : [claude.Id], seed.MaxOutputTokens, seed.Temperature, seed.ThinkingOff,
                seed.OwnerPaths.Length > 0, seed.OwnerPaths, true, now);
            use.DeclareContract(seed.OwnerPaths, now);
            var prompt = AiPromptVersion.Draft(use.Id, 1, seed.SystemText, seed.UserTemplate, seed.Note, null, now);
            prompt.Publish(null, now);
            db.Uses.Add(use);
            db.Prompts.Add(prompt);
        }
        await db.SaveChangesAsync(cancellationToken);
    }

    private static IReadOnlyList<SeedUse> ReadSeed()
    {
        using var stream = typeof(AiBootstrap).Assembly.GetManifestResourceStream("Ai.Infrastructure.Seed.uses.json")
            ?? throw new InvalidOperationException("The seed file Seed/uses.json is not embedded.");
        return JsonSerializer.Deserialize<List<SeedUse>>(stream, Json) ?? [];
    }
}
