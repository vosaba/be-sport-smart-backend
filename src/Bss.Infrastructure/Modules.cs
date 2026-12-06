namespace Bss.Infrastructure;

public static class Modules
{
    public static Type[] InfrastructureModules =
    [
        typeof(Configuration.Module),
        typeof(Components.Module),
        typeof(Identity.Module),
        typeof(Errors.Module),
        typeof(Email.Module),
        typeof(Jobs.Module),
        typeof(RateLimiting.Module),
        typeof(Shared.Module),
        typeof(WebHost.Module),
    ];
}
