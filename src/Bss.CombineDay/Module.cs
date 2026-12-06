using Bss.Athletes.Abstractions;
using Bss.CombineDay.Emails;
using Bss.CombineDay.Services;
using Bss.Infrastructure.Commands;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bss.CombineDay;

/// <summary>
/// Combine Day (G5). G5-C5, the parent side: requests and tickets, the commands under /api/v1/combineDay/
/// (create, list, ask to move, cancel), the emails "request received" (parent) and the two staff emails, the athlete
/// deletion guard (<c>CombineDayOpen</c>), GetAthletes' open-request date, the "combineDayRequests" section of the
/// account data, and Mia's seed request. The tables live in CoreDbContext (Bss.Dal registers ICombineDayDbContext as the
/// same scoped instance). G5-C6 adds the staff side here.
/// </summary>
public class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddScoped<CombineDayRequestService>();
        services.AddScoped<CombineDayParentChanges>();
        services.AddScoped<IAthleteDeletionGuard, CombineDayDeletionGuard>();
        services.AddScoped<IAccountDataContributor, CombineDayAccountDataContributor>();
        services.AddScoped<IDevSeedContributor, CombineDaySeedContributor>();

        // Replaces B2's default (which knows no requests), whichever module registers first.
        services.Replace(ServiceDescriptor.Scoped<IOpenCombineDayLookup, OpenCombineDayLookup>());

        services.AddCombineDayRequestedEmail();
        services.AddStaffCombineDayNewEmail();
        services.AddStaffCombineDayChangedEmail();

        services.AddCommands<Module>(nameof(CombineDay));
    }

    public void Configure(IApplicationBuilder app)
    {
    }
}
