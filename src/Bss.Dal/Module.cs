using Bss.Athletes.Data;
using Bss.CombineDay.Data;
using Bss.Identity.Data;
using Bss.Notifications.Data;
using Bss.UserValues.Data;
using Bss.Core.Bl.Data;
using Bss.Dal.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bss.Dal;

public class Module
{
    private const string DbMigrationAssembly = "Bss.Dal.Migrations";

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddDbContext<ICoreDbContext, CoreDbContext>((serviceProvider, options) =>
        {
            var configuration = serviceProvider
                .GetRequiredService<IOptions<BssDalConfiguration>>()
                .Value;

            options.UseNpgsql(
                configuration.ConnectionStrings.BssCore, 
                builder => builder
                    .SetPostgresVersion(new Version(configuration.PostgresVersion))
                    .MigrationsAssembly(DbMigrationAssembly));
        });

        // Every module's interface to the core database is the same scoped CoreDbContext instance, so what several
        // modules stage in one request (a change, the guards' changes, outbox rows) is saved in one SaveChanges.
        // (AddDbContext<IModuleDbContext, CoreDbContext> would create a second instance per request.)
        services.AddScoped<IAthletesDbContext>(sp => (CoreDbContext)sp.GetRequiredService<ICoreDbContext>());
        services.AddScoped<IUserValuesDbContext>(sp => (CoreDbContext)sp.GetRequiredService<ICoreDbContext>());
        services.AddScoped<INotificationsDbContext>(sp => (CoreDbContext)sp.GetRequiredService<ICoreDbContext>());
        services.AddScoped<ICombineDayDbContext>(sp => (CoreDbContext)sp.GetRequiredService<ICoreDbContext>());

        services.AddDbContext<IIdentityDbContext, IdentityDbContext>((serviceProvider, options) =>
        {
            var configuration = serviceProvider
                .GetRequiredService<IOptions<BssDalConfiguration>>()
                .Value;

            options.UseNpgsql(
                configuration.ConnectionStrings.BssIdentity, 
                builder => builder
                    .SetPostgresVersion(new Version(configuration.PostgresVersion))
                    .MigrationsAssembly(DbMigrationAssembly));
        });
    }

    public void Configure(IApplicationBuilder app)
    {
    }
}
