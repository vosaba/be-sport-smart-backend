using Bss.Athletes.Abstractions;
using Bss.Infrastructure.Commands;
using Bss.UserValues.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.UserValues;

public class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        // The legacy UserMeasureValue rows in "download my data" and account deletion (G4-C2).
        services.AddScoped<IAccountDataContributor, UserValuesAccountDataContributor>();

        services.AddCommands<Module>(nameof(UserValues));
    }

    public void Configure(IApplicationBuilder app)
    {
    }
}
