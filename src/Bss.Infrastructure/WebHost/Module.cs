using Bss.Infrastructure.Commands;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Infrastructure.WebHost;

internal class Module
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddLogging();
        services.AddEndpointsApiExplorer();
    }

    public void Configure(IApplicationBuilder app)
    {
        // CORS is set up in Infrastructure.Identity.Module, before authentication.
        app.UseHttpsRedirection();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapCommands();
            endpoints.MapControllers();
        });
    }
}
