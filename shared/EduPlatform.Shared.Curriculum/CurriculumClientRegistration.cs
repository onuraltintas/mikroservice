using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EduPlatform.Shared.Curriculum;

public static class CurriculumClientRegistration
{
    /// <summary>
    /// Registers <see cref="ICurriculumClient"/> for a service that reads the curriculum. Needs
    /// <c>Services:CurriculumService</c> (or <c>Curriculum:Client:BaseAddress</c>) and <c>INTERNAL_SERVICE_API_KEY</c>.
    /// </summary>
    public static IServiceCollection AddCurriculumClient(this IServiceCollection services, IConfiguration configuration, bool refreshCache = true)
    {
        services.AddOptions<CurriculumClientOptions>().Bind(configuration.GetSection(CurriculumClientOptions.Section));
        services.AddMemoryCache();
        services.AddHttpClient<ICurriculumClient, CurriculumClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        // A service may already have its own clock (tests replace it); keep it.
        services.TryAddSingleton(TimeProvider.System);
        if (refreshCache) services.AddHostedService<CurriculumCacheRefresher>();
        return services;
    }
}
