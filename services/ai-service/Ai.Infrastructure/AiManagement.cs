using System.Diagnostics;
using Ai.Application;
using Ai.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ai.Infrastructure;

/// <summary>ADR-005 decision 8: everything the panel manages: providers, models, uses, prompts, and the usage report.</summary>
public sealed class AiManagement(AiDbContext db, IApiKeyProtector keys, IEnumerable<IChatModel> chatModels, TimeProvider clock, AiOptions options, LocalLoad load) : IAiManagement
{
    // ----- Providers -----

    public async Task<IReadOnlyList<ProviderResponse>> ListProvidersAsync(CancellationToken cancellationToken) =>
        (await db.Providers.AsNoTracking().OrderBy(item => item.Name).ToListAsync(cancellationToken)).Select(ToResponse).ToList();

    public async Task<ProviderResponse> CreateProviderAsync(ProviderRequest request, CancellationToken cancellationToken)
    {
        var cipher = string.IsNullOrWhiteSpace(request.ApiKey) ? null : keys.Protect(request.ApiKey.Trim());
        var provider = AiProvider.Create(request.Name, request.Kind, request.BaseUrl, cipher, clock.GetUtcNow());
        if (!request.IsActive) provider.Change(provider.Name, provider.BaseUrl, false, null, false, clock.GetUtcNow());
        db.Providers.Add(provider);
        await SaveAsync("Ai.ProviderNameTaken", "Bu adla bir sağlayıcı zaten var.", cancellationToken);
        return ToResponse(provider);
    }

    public async Task<ProviderResponse> UpdateProviderAsync(Guid id, ProviderRequest request, CancellationToken cancellationToken)
    {
        var provider = await db.Providers.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw AiProblem.NotFound("Ai.ProviderUnknown", "Sağlayıcı bulunamadı.");
        if (provider.Kind != request.Kind) throw AiProblem.Invalid("Ai.ProviderKind", "Sağlayıcının türü değiştirilemez; yeni bir sağlayıcı ekleyin.");
        var cipher = string.IsNullOrWhiteSpace(request.ApiKey) ? null : keys.Protect(request.ApiKey.Trim());
        provider.Change(request.Name, request.BaseUrl, request.IsActive, cipher, request.RemoveApiKey, clock.GetUtcNow());
        await SaveAsync("Ai.ProviderNameTaken", "Bu adla bir sağlayıcı zaten var.", cancellationToken);
        return ToResponse(provider);
    }

    public async Task<ProviderTestResponse> TestModelAsync(Guid modelId, CancellationToken cancellationToken)
    {
        var model = await db.Models.AsNoTracking().FirstOrDefaultAsync(item => item.Id == modelId, cancellationToken)
            ?? throw AiProblem.NotFound("Ai.ModelUnknown", "Model bulunamadı.");
        var provider = await db.Providers.AsNoTracking().FirstAsync(item => item.Id == model.ProviderId, cancellationToken);
        var adapter = chatModels.FirstOrDefault(candidate => candidate.Handles(provider.Kind));
        if (adapter is null) return new ProviderTestResponse(false, null, null, "Bu sağlayıcı türü için bağdaştırıcı yok.");
        var watch = Stopwatch.StartNew();
        try
        {
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limited.CancelAfter(TimeSpan.FromSeconds(60));
            // A fixed, harmless sentence: the test tells whether the address, the key and the model id work.
            var result = await adapter.CompleteAsync(new ProviderConnection(provider.Kind, provider.BaseUrl, keys.Unprotect(provider.ApiKeyCipher)),
                new ChatRequest(model.ModelId, "", "Yalnız şu kelimeyi yaz: tamam", 32, 0, model.CanDisableThinking, false, model.Capabilities), limited.Token);
            return new ProviderTestResponse(true, result.Text.Length > 200 ? result.Text[..200] : result.Text, (int)watch.ElapsedMilliseconds, null);
        }
        catch (ChatModelException exception)
        {
            return new ProviderTestResponse(false, null, (int)watch.ElapsedMilliseconds, exception.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ProviderTestResponse(false, null, (int)watch.ElapsedMilliseconds, "Sağlayıcı 60 saniyede yanıt vermedi.");
        }
    }

    // ----- Models -----

    public async Task<IReadOnlyList<ModelResponse>> ListModelsAsync(CancellationToken cancellationToken)
    {
        var providers = await db.Providers.AsNoTracking().ToDictionaryAsync(item => item.Id, cancellationToken);
        return (await db.Models.AsNoTracking().OrderBy(item => item.Name).ToListAsync(cancellationToken))
            .Where(item => providers.ContainsKey(item.ProviderId)).Select(item => ToResponse(item, providers[item.ProviderId])).ToList();
    }

    public async Task<ModelResponse> CreateModelAsync(ModelRequest request, CancellationToken cancellationToken)
    {
        var provider = await RequireProviderAsync(request.ProviderId, cancellationToken);
        var model = AiModel.Create(provider.Id, request.Name, request.ModelId, Capabilities(request), Prices(request), Classes(request, provider), request.MaxOutputTokens, clock.GetUtcNow());
        if (!request.IsActive)
            model.Update(model.Name, model.ModelId, model.Capabilities, model.Prices, model.Allowed, model.MaxOutputTokens, false, clock.GetUtcNow());
        db.Models.Add(model);
        await SaveAsync("Ai.ModelTaken", "Bu sağlayıcıda aynı model kimliği zaten kayıtlı.", cancellationToken);
        return ToResponse(model, provider);
    }

    public async Task<ModelResponse> UpdateModelAsync(Guid id, ModelRequest request, CancellationToken cancellationToken)
    {
        var model = await db.Models.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw AiProblem.NotFound("Ai.ModelUnknown", "Model bulunamadı.");
        if (model.ProviderId != request.ProviderId) throw AiProblem.Invalid("Ai.ModelProvider", "Modelin sağlayıcısı değiştirilemez; yeni bir model ekleyin.");
        var provider = await RequireProviderAsync(model.ProviderId, cancellationToken);
        model.Update(request.Name, request.ModelId, Capabilities(request), Prices(request), Classes(request, provider), request.MaxOutputTokens, request.IsActive, clock.GetUtcNow());
        await SaveAsync("Ai.ModelTaken", "Bu sağlayıcıda aynı model kimliği zaten kayıtlı.", cancellationToken);
        return ToResponse(model, provider);
    }

    // ----- Uses -----

    public async Task<IReadOnlyList<UseResponse>> ListUsesAsync(CancellationToken cancellationToken)
    {
        var published = await db.Prompts.AsNoTracking().Where(item => item.Status == PromptStatus.Published)
            .ToDictionaryAsync(item => item.UseId, item => item.Version, cancellationToken);
        return (await db.Uses.AsNoTracking().OrderBy(item => item.Key).ToListAsync(cancellationToken))
            .Select(item => ToResponse(item, published.TryGetValue(item.Id, out var version) ? version : null)).ToList();
    }

    public async Task<UseResponse> CreateUseAsync(CreateUseRequest request, CancellationToken cancellationToken)
    {
        var use = AiUse.Create(request.Key, request.Name, request.OwnerService, request.DataClass, clock.GetUtcNow());
        db.Uses.Add(use);
        await SaveAsync("Ai.UseKeyTaken", "Bu anahtarla bir kullanım alanı zaten var.", cancellationToken);
        return ToResponse(use, null);
    }

    public async Task<UseResponse> ConfigureUseAsync(Guid id, ConfigureUseRequest request, CancellationToken cancellationToken)
    {
        var use = await db.Uses.FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Kullanım alanı bulunamadı.");
        var models = request.Models ?? [];
        var known = await db.Models.AsNoTracking().Where(item => models.Contains(item.Id)).Select(item => item.Id).ToListAsync(cancellationToken);
        if (known.Count != models.Distinct().Count()) throw AiProblem.Invalid("Ai.UseModels", "Sıralanan modellerden biri kayıtlı değil.");
        var now = clock.GetUtcNow();
        use.Rename(request.Name, now);
        use.Configure(request.DefaultRoute, models, request.MaxOutputTokens, request.Temperature, request.ThinkingOff, request.JsonOutput,
            request.RequiredPaths ?? [], request.IsActive, now);
        use.SetQuota(request.MonthlyApiBudget, now);
        use.LockPrompt(request.PromptLocked, now);
        await db.SaveChangesAsync(cancellationToken);
        return ToResponse(use, await PublishedVersionAsync(use.Id, cancellationToken));
    }

    public async Task<UseResponse> DeclareContractAsync(string callerService, string useKey, IReadOnlyList<string> requiredPaths, CancellationToken cancellationToken)
    {
        var key = (useKey ?? "").Trim().ToLowerInvariant();
        var use = await db.Uses.FirstOrDefaultAsync(item => item.Key == key, cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Bu kullanım alanı kayıtlı değil.");
        if (!string.Equals(use.OwnerService, callerService, StringComparison.OrdinalIgnoreCase))
            throw AiProblem.Forbidden("Ai.UseOwner", "Bu kullanım alanı başka bir servise ait.");
        use.DeclareContract(requiredPaths, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return ToResponse(use, await PublishedVersionAsync(use.Id, cancellationToken));
    }

    // ----- Prompts -----

    public async Task<IReadOnlyList<PromptResponse>> ListPromptsAsync(Guid useId, CancellationToken cancellationToken) =>
        (await db.Prompts.AsNoTracking().Where(item => item.UseId == useId).OrderByDescending(item => item.Version).ToListAsync(cancellationToken))
        .Select(ToResponse).ToList();

    /// <summary>Edits the open draft, or opens the next version as a draft; a published version never changes.</summary>
    public async Task<PromptResponse> SaveDraftAsync(Guid useId, PromptRequest request, Guid? author, CancellationToken cancellationToken)
    {
        if (!await db.Uses.AnyAsync(item => item.Id == useId, cancellationToken)) throw AiProblem.NotFound("Ai.UseUnknown", "Kullanım alanı bulunamadı.");
        var draft = await db.Prompts.FirstOrDefaultAsync(item => item.UseId == useId && item.Status == PromptStatus.Draft, cancellationToken);
        if (draft is null)
        {
            var last = await db.Prompts.Where(item => item.UseId == useId).MaxAsync(item => (int?)item.Version, cancellationToken) ?? 0;
            draft = AiPromptVersion.Draft(useId, last + 1, request.SystemText ?? "", request.UserTemplate, request.Note, author, clock.GetUtcNow());
            db.Prompts.Add(draft);
        }
        else
        {
            draft.Edit(request.SystemText ?? "", request.UserTemplate, request.Note);
        }
        // Checked again against the main text even when left as they are: the main text may have lost a variable.
        draft.SetVariants(request.Variants ?? draft.Variants);
        await SaveAsync("Ai.PromptVersionTaken", "Bu sürüm az önce başka biri tarafından açıldı; sayfayı yenileyin.", cancellationToken);
        return ToResponse(draft);
    }

    /// <summary>Publishes a draft, or rolls back to a retired version; the version that was live is retired in the same save.</summary>
    public async Task<PromptResponse> PublishAsync(Guid useId, int version, Guid? by, CancellationToken cancellationToken)
    {
        var prompts = await db.Prompts.Where(item => item.UseId == useId && (item.Version == version || item.Status == PromptStatus.Published)).ToListAsync(cancellationToken);
        var target = prompts.FirstOrDefault(item => item.Version == version) ?? throw AiProblem.NotFound("Ai.PromptUnknown", "İstem sürümü bulunamadı.");
        if (target.Status == PromptStatus.Published) return ToResponse(target);
        var live = prompts.FirstOrDefault(item => item.Status == PromptStatus.Published);
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (live is not null)
        {
            // The filtered unique index allows one published row; retire first, then publish.
            live.Retire();
            await db.SaveChangesAsync(cancellationToken);
        }
        if (target.Status == PromptStatus.Draft) target.Publish(by, now);
        else target.Republish(by, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToResponse(target);
    }

    // ----- Usage -----

    public async Task<UsageSummary> UsageAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var rows = await db.Usage.AsNoTracking().Where(item => item.At >= from && item.At < to)
            .GroupBy(item => new { item.UseKey, item.CallerService, item.ProviderName, item.ModelName, item.Hosting, item.Outcome })
            .Select(group => new
            {
                group.Key.UseKey, group.Key.CallerService, group.Key.ProviderName, group.Key.ModelName, group.Key.Hosting, group.Key.Outcome,
                Calls = group.Count(), Input = group.Sum(item => (long)item.InputTokens), Output = group.Sum(item => (long)item.OutputTokens), Cost = group.Sum(item => item.Cost)
            }).ToListAsync(cancellationToken);
        var attempts = rows.Where(row => row.Outcome != UsageOutcome.Refused).ToList();
        var table = attempts.GroupBy(row => new { row.UseKey, row.CallerService, row.ProviderName, row.ModelName, row.Hosting })
            .Select(group => new UsageRow(group.Key.UseKey, group.Key.CallerService, group.Key.ProviderName, group.Key.ModelName, group.Key.Hosting,
                group.Sum(row => row.Calls), group.Where(row => row.Outcome == UsageOutcome.Failed).Sum(row => row.Calls),
                group.Sum(row => row.Input), group.Sum(row => row.Output), group.Sum(row => row.Cost)))
            .OrderByDescending(row => row.Cost).ThenByDescending(row => row.Calls).ToList();
        return new UsageSummary(from, to, attempts.Sum(row => row.Calls), attempts.Where(row => row.Outcome == UsageOutcome.Failed).Sum(row => row.Calls),
            rows.Where(row => row.Outcome == UsageOutcome.Refused).Sum(row => row.Calls), attempts.Sum(row => row.Input), attempts.Sum(row => row.Output),
            attempts.Sum(row => row.Cost), attempts.Where(row => row.Hosting == ProviderHosting.Cloud).Sum(row => row.Cost), table);
    }

    public async Task<IReadOnlyList<UseModel>> UseModelsAsync(Guid useId, CancellationToken cancellationToken)
    {
        var use = await db.Uses.AsNoTracking().FirstOrDefaultAsync(item => item.Id == useId, cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Kullanım alanı bulunamadı.");
        var ids = use.Models;
        var rows = await (from model in db.Models.AsNoTracking()
                          join provider in db.Providers.AsNoTracking() on model.ProviderId equals provider.Id
                          where ids.Contains(model.Id)
                          select new UseModel(model.Id, model.Name, provider.Hosting)).ToListAsync(cancellationToken);
        return [.. ids.Select(id => rows.FirstOrDefault(row => row.Id == id)).Where(row => row is not null).Select(row => row!)];
    }

    // ----- Settings -----

    public async Task<SettingsResponse> SettingsAsync(CancellationToken cancellationToken) =>
        await ToResponseAsync(await db.Settings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? AiSettings.Default(options.MonthlyApiBudget), cancellationToken);

    public async Task<SettingsResponse> UpdateSettingsAsync(SettingsRequest request, Guid? by, CancellationToken cancellationToken)
    {
        var settings = await db.Settings.FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            settings = AiSettings.Default(options.MonthlyApiBudget);
            db.Settings.Add(settings);
        }
        settings.Change(request.MonthlyApiBudget, request.LocalQueueLimit, request.JobConcurrency, by, clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return await ToResponseAsync(settings, cancellationToken);
    }

    private async Task<SettingsResponse> ToResponseAsync(AiSettings settings, CancellationToken cancellationToken)
    {
        var monthStart = CompletionEngine.MonthStart(clock.GetUtcNow());
        var spent = await db.Usage.AsNoTracking().Where(item => item.At >= monthStart && item.Hosting == ProviderHosting.Cloud).SumAsync(item => (decimal?)item.Cost, cancellationToken) ?? 0m;
        return new SettingsResponse(settings.MonthlyApiBudget, settings.LocalQueueLimit, settings.JobConcurrency, monthStart, spent, load.InFlight);
    }

    // ----- Export and import -----

    public async Task<UseExport> ExportAsync(Guid useId, CancellationToken cancellationToken)
    {
        var use = await db.Uses.AsNoTracking().FirstOrDefaultAsync(item => item.Id == useId, cancellationToken)
            ?? throw AiProblem.NotFound("Ai.UseUnknown", "Kullanım alanı bulunamadı.");
        var prompts = await db.Prompts.AsNoTracking().Where(item => item.UseId == useId).OrderBy(item => item.Version).ToListAsync(cancellationToken);
        return new UseExport(UseExport.CurrentFormat, use.Key, use.Name, use.OwnerService, use.DataClass, use.DefaultRoute, use.MaxOutputTokens, use.Temperature,
            use.ThinkingOff, use.JsonOutput, use.RequiredPaths, [.. prompts.Select(item => new PromptExport(item.Version, item.Status, item.SystemText, item.UserTemplate, item.Note))]);
    }

    public async Task<UseResponse> ImportAsync(UseExport file, Guid? by, CancellationToken cancellationToken)
    {
        if (file.Format != UseExport.CurrentFormat) throw AiProblem.Invalid("Ai.ImportFormat", "Bu dosya bir kullanım alanı dışa aktarımı değil.");
        var prompts = file.Prompts ?? [];
        var source = prompts.FirstOrDefault(item => item.Status == PromptStatus.Published) ?? prompts.OrderByDescending(item => item.Version).FirstOrDefault()
            ?? throw AiProblem.Invalid("Ai.ImportEmpty", "Dosyada istem yok.");
        var now = clock.GetUtcNow();
        var key = (file.Key ?? "").Trim().ToLowerInvariant();
        var use = await db.Uses.FirstOrDefaultAsync(item => item.Key == key, cancellationToken);
        if (use is null)
        {
            use = AiUse.Create(file.Key!, file.Name, file.OwnerService, file.DataClass, now);
            // Models are this environment's own: the admin picks them after the import.
            use.Configure(file.DefaultRoute, [], file.MaxOutputTokens, file.Temperature, file.ThinkingOff, file.JsonOutput, file.RequiredPaths ?? [], true, now);
            db.Uses.Add(use);
        }
        var note = $"İçe aktarıldı (kaynak sürüm {source.Version})";
        var draft = await db.Prompts.FirstOrDefaultAsync(item => item.UseId == use.Id && item.Status == PromptStatus.Draft, cancellationToken);
        if (draft is null)
        {
            var last = await db.Prompts.Where(item => item.UseId == use.Id).MaxAsync(item => (int?)item.Version, cancellationToken) ?? 0;
            db.Prompts.Add(AiPromptVersion.Draft(use.Id, last + 1, source.SystemText ?? "", source.UserTemplate, note, by, now));
        }
        else
        {
            draft.Edit(source.SystemText ?? "", source.UserTemplate, note);
        }
        await SaveAsync("Ai.UseKeyTaken", "Bu anahtarla bir kullanım alanı zaten var.", cancellationToken);
        return ToResponse(use, await PublishedVersionAsync(use.Id, cancellationToken));
    }

    // ----- Helpers -----

    private async Task<AiProvider> RequireProviderAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Providers.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id, cancellationToken)
        ?? throw AiProblem.Invalid("Ai.ProviderUnknown", "Sağlayıcı bulunamadı.");

    private async Task<int?> PublishedVersionAsync(Guid useId, CancellationToken cancellationToken) =>
        await db.Prompts.AsNoTracking().Where(item => item.UseId == useId && item.Status == PromptStatus.Published).Select(item => (int?)item.Version).FirstOrDefaultAsync(cancellationToken);

    private async Task SaveAsync(string code, string message, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw AiProblem.Conflict(code, message);
        }
    }

    private static ModelCapabilities Capabilities(ModelRequest request) => new(request.Json, request.CanDisableThinking, request.PromptCache, request.Vision);

    private static ModelPrices Prices(ModelRequest request) => new(request.InputPricePerMillion, request.OutputPricePerMillion, request.CachedInputPricePerMillion);

    /// <summary>Left empty, a model of our own server takes D0–D2 and a cloud model only D0: the safe default.</summary>
    private static IReadOnlyList<DataClass> Classes(ModelRequest request, AiProvider provider)
    {
        if (request.AllowedDataClasses is { Count: > 0 } classes) return classes;
        if (provider.Hosting == ProviderHosting.SelfHosted) return [DataClass.D0, DataClass.D1, DataClass.D2];
        return [DataClass.D0];
    }

    private static ProviderResponse ToResponse(AiProvider item) =>
        new(item.Id, item.Name, item.Kind, item.Hosting, item.BaseUrl, item.HasApiKey, item.IsActive, item.UpdatedAt);

    private static ModelResponse ToResponse(AiModel item, AiProvider provider) =>
        new(item.Id, item.ProviderId, provider.Name, provider.Hosting, item.Name, item.ModelId, item.Json, item.CanDisableThinking, item.PromptCache, item.Vision,
            item.InputPricePerMillion, item.OutputPricePerMillion, item.CachedInputPricePerMillion, [.. item.Allowed.OrderBy(value => value)], item.MaxOutputTokens, item.IsActive);

    private static UseResponse ToResponse(AiUse item, int? publishedVersion) =>
        new(item.Id, item.Key, item.Name, item.OwnerService, item.DataClass, item.DefaultRoute, item.Models, item.MaxOutputTokens, item.Temperature, item.ThinkingOff,
            item.JsonOutput, item.RequiredPaths, item.OwnerPaths, item.IsActive, publishedVersion, item.MonthlyApiBudget, item.PromptLocked);

    private static PromptResponse ToResponse(AiPromptVersion item) =>
        new(item.Id, item.Version, item.Status, item.SystemText, item.UserTemplate,
            [.. PromptTemplate.Variables(item.SystemText).Concat(PromptTemplate.Variables(item.UserTemplate)).Distinct()], item.Note, item.CreatedAt, item.PublishedAt, item.Variants);
}
