using Bss.DevSeed.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Bss.DevSeed.Services;

/// <summary>When the seed may run: <c>DevSeed:Enabled</c> and the Development (or Testing) environment.</summary>
public sealed class DevSeedGate(IOptions<DevSeedConfiguration> options, IHostEnvironment environment)
{
    public const string TestingEnvironment = "Testing";

    public bool IsOpen => IsAllowed(options.Value.Enabled, environment.EnvironmentName);

    public static bool IsAllowed(bool enabled, string environmentName)
        => enabled && IsSeedEnvironment(environmentName);

    /// <summary>The environments the seed's code is registered in at all (the reseed command, the start-up run).</summary>
    public static bool IsSeedEnvironment(string environmentName)
        => string.Equals(environmentName, Environments.Development, StringComparison.OrdinalIgnoreCase)
            || string.Equals(environmentName, TestingEnvironment, StringComparison.OrdinalIgnoreCase);
}
