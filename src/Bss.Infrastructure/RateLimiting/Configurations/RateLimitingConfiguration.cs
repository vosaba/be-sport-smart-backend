using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.Infrastructure.RateLimiting.Configurations;

/// <summary>Section <c>RateLimiting</c>. Production uses the defaults; tests turn limits off or change them.</summary>
[Configuration]
public class RateLimitingConfiguration
{
    /// <summary>False: every policy lets every request through (the test harness default).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Overrides per policy name, e.g. <c>RateLimiting:Policies:sign-in:PermitLimit</c>.</summary>
    public Dictionary<string, PolicyOverride> Policies { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public class PolicyOverride
    {
        public int? PermitLimit { get; set; }

        public int? WindowSeconds { get; set; }
    }
}
