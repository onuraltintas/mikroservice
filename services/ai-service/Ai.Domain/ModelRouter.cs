namespace Ai.Domain;

/// <summary>A model the router may pick, with what it needs to know about its provider.</summary>
public sealed record RouteCandidate(Guid ModelId, ProviderHosting Hosting, bool Active, IReadOnlySet<DataClass> Allowed, ModelCapabilities Capabilities);

/// <param name="Mode">The use's default, or the caller's choice for this one request.</param>
/// <param name="ModelId">A single model the caller asked for ("bu işi Claude ile üret"); it must be in the use's list.</param>
/// <param name="DataClass">What the request carries.</param>
/// <param name="NeedsVision">The request has images.</param>
/// <param name="PersonalDataToCloud">
/// D1 and D2 may go to a cloud only when this is true: the legal package is done, the institution allows it and the
/// text is masked (ADR-005 decision 5). The caller of the router decides it; the router never assumes it.
/// </param>
/// <param name="ApiBudgetLeft">False when the monthly API budget is spent (ADR-005 decision 12).</param>
/// <param name="LocalBusy">Our own server's queue is long (ADR-005 decision 7): an "Auto" request goes to the cloud first; a "Local" one waits.</param>
/// <param name="Avoid">Verifiers (decision 9): prefer a model that does not run where the checked text was produced.</param>
public sealed record RouteRequest(RouteMode Mode, Guid? ModelId, DataClass DataClass, bool NeedsVision, bool PersonalDataToCloud, bool ApiBudgetLeft,
    bool LocalBusy = false, ProviderHosting? Avoid = null);

/// <summary>
/// ADR-005 decisions 5–7 as one pure function: which models, in which order, may serve a request. The first is tried
/// first; the rest are fallbacks that keep the same data rule (a D2 request never slips to a cloud because the GPU is
/// down). Nothing here touches a database or the network.
/// </summary>
public static class ModelRouter
{
    public static IReadOnlyList<Guid> Plan(AiUse use, RouteRequest request, IReadOnlyList<RouteCandidate> candidates)
    {
        if (!use.IsActive) throw new AiProblem("Ai.UseInactive", "Bu kullanım alanı kapalı.", 503);
        if (request.DataClass == DataClass.D3)
            throw AiProblem.Forbidden("Ai.DataClassD3", "Özel nitelikli veri (D3) hiçbir modele gönderilmez.");
        if (request.DataClass > use.DataClass)
            throw AiProblem.Forbidden("Ai.DataClassMismatch", $"Bu kullanım alanı en çok {use.DataClass} verisi taşır; istek {request.DataClass} bildirdi.");

        var byId = candidates.ToDictionary(candidate => candidate.ModelId);
        var ordered = use.Models.Where(byId.ContainsKey).Select(id => byId[id]).Where(candidate => candidate.Active).ToList();
        if (request.ModelId is { } wanted)
        {
            if (!use.Models.Contains(wanted))
                throw AiProblem.Invalid("Ai.RouteModel", "İstenen model bu kullanım alanının model listesinde yok.");
            ordered = ordered.Where(candidate => candidate.ModelId == wanted).ToList();
        }

        var cloudAllowedForData = request.DataClass == DataClass.D0 || request.PersonalDataToCloud;
        bool Fits(RouteCandidate candidate) =>
            candidate.Allowed.Contains(request.DataClass)
            && (!request.NeedsVision || candidate.Capabilities.Vision)
            && (!use.JsonOutput || candidate.Capabilities.Json != JsonSupport.None)
            && (candidate.Hosting == ProviderHosting.SelfHosted || cloudAllowedForData)
            // ADR-005: a student's image never leaves our server, whatever the institution chose.
            && !(request.NeedsVision && request.DataClass == DataClass.D2 && candidate.Hosting == ProviderHosting.Cloud);

        var fitting = ordered.Where(Fits).ToList();
        var local = fitting.Where(candidate => candidate.Hosting == ProviderHosting.SelfHosted).ToList();
        var cloud = fitting.Where(candidate => candidate.Hosting == ProviderHosting.Cloud).ToList();

        var plan = (request.ModelId is not null ? RouteMode.Auto : request.Mode) switch
        {
            RouteMode.Local => local,
            RouteMode.Api => request.ApiBudgetLeft ? cloud
                : throw new AiProblem("Ai.BudgetSpent", "Aylık API bütçesi doldu; yönetici onayı ya da yerel model gerekir.", 429),
            // Auto: our own server first, unless its queue is long; the cloud only while the budget lasts.
            _ => !request.ApiBudgetLeft ? local : request.LocalBusy ? cloud.Concat(local).ToList() : local.Concat(cloud).ToList()
        };
        // The other world first, when there is one; the same world still serves as a fallback.
        if (request.Avoid is { } avoid) plan = [.. plan.Where(candidate => candidate.Hosting != avoid), .. plan.Where(candidate => candidate.Hosting == avoid)];
        if (plan.Count == 0)
        {
            if (request.ModelId is not null && !request.ApiBudgetLeft && cloud.Count > 0)
                throw new AiProblem("Ai.BudgetSpent", "Aylık API bütçesi doldu; yönetici onayı ya da yerel model gerekir.", 429);
            var cloudHeldBack = !cloudAllowedForData && ordered.Any(candidate => candidate.Hosting == ProviderHosting.Cloud);
            if (cloudHeldBack && (local.Count > 0 || request.ModelId is not null))
                throw AiProblem.Forbidden("Ai.CloudNotAllowed", "Bu veri bulut sağlayıcısına gönderilemez; yerel model seçin.");
            if (cloudHeldBack)
                throw new AiProblem("Ai.NoLocalModel", "Bu veri yalnız kendi sunucumuzdaki modele gidebilir; uygun ve açık bir yerel model yok.", 503);
            throw new AiProblem("Ai.NoModel", "Bu iş için uygun ve açık bir model yok.", 503);
        }
        return plan.Select(candidate => candidate.ModelId).ToList();
    }
}
