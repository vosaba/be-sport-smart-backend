using Bss.Athletes.Abstractions;
using Bss.Athletes.Services;
using Bss.Infrastructure.Commands;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bss.Athletes;

/// <summary>
/// Athletes, their values and the scorecard API (01-base B2). Commands under /api/v1/athletes/. The tables live in
/// CoreDbContext (Bss.Dal registers IAthletesDbContext as the same scoped instance).
/// </summary>
public class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<ProfileMeasures>();
        services.AddScoped<AthleteProfileRules>();
        services.AddScoped<AthleteAccess>();
        services.AddScoped<AthleteValuesReader>();
        services.AddScoped<IAthleteValueWriter, AthleteValueWriter>();
        services.AddScoped<IAthleteEvaluationService, AthleteEvaluationService>();
        services.AddScoped<IAccountDataContributor, AthletesAccountDataContributor>();
        services.AddScoped<IAccountData, AccountData>();
        services.AddScoped<NotificationSuppression>();

        // Read-only links (G6-C5).
        services.AddSingleton<IShareCodeRandom, CryptoShareCodeRandom>();
        services.AddSingleton<ShareCodes>();
        services.AddScoped<AthleteShareLinks>();
        services.AddHttpContextAccessor();
        services.AddScoped<SharedLinkHeaders>();
        services.AddScoped<IAccountDataContributor, ShareLinksAccountDataContributor>();

        // G5 replaces the default (its AddScoped wins whether its module comes before or after this one).
        services.TryAddScoped<IOpenCombineDayLookup, NullOpenCombineDayLookup>();

        services.AddCommands<Module>(nameof(Athletes));
    }

    public void Configure(IApplicationBuilder app)
    {
    }
}
