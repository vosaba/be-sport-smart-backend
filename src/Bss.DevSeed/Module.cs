using Bss.DevSeed.Services;
using Bss.Infrastructure.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bss.DevSeed;

/// <summary>
/// The dev seed (01-base B2 "Dev seed"): made-up .test accounts and the Parker family for local checks, plus the
/// local-only Facility marking (<see cref="LocalFacilityMeasuresStep"/>). Nothing of it is registered outside
/// Development and Testing, and nothing runs unless DevSeed:Enabled (see <see cref="DevSeedGate"/>).
/// </summary>
public class Module(IHostEnvironment environment)
{
    public void ConfigureServices(IServiceCollection services)
    {
        if (!DevSeedGate.IsSeedEnvironment(environment.EnvironmentName))
        {
            return;
        }

        services.AddScoped<DevSeedGate>();
        services.AddScoped<LocalFacilityMeasuresStep>();
        services.AddScoped<DevSeedRunner>();
        services.AddScoped<Bss.Athletes.Abstractions.IDevSeedContributor, SeedDisplayNameContributor>();
        services.AddScoped<Bss.Athletes.Abstractions.IDevSeedContributor, SeedShareLinkContributor>();
        services.AddCommands<Module>(nameof(DevSeed));

        // Tests run the seed themselves (after their own start-up jobs).
        if (environment.IsDevelopment())
        {
            services.AddHostedService<DevSeedHostedService>();
        }
    }
}
