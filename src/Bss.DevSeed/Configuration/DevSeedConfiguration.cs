using Bss.Infrastructure.Configuration.Abstractions;

namespace Bss.DevSeed.Configuration;

/// <summary>
/// Section <c>DevSeed</c>. Off unless <see cref="Enabled"/> is set (the run folder's <c>local.env</c>:
/// <c>DevSeed__Enabled=true</c>), and even then only in the Development environment (Testing for the tests):
/// never in Production, and never just because the environment is Development, since the local database is a copy
/// of production.
/// </summary>
[Configuration]
public class DevSeedConfiguration
{
    public bool Enabled { get; set; }

    /// <summary>
    /// Where the seed writes the seed accounts' emails and generated passwords (KEY=VALUE lines, mode 0600). Locally
    /// the run folder's <c>.seed-credentials</c>, mounted into the api container; never inside a repo.
    /// </summary>
    public string? CredentialsFile { get; set; }

    /// <summary>
    /// Measures the local step marks as Facility (coach-only results). Local database only: production keeps
    /// them NoRestriction until the release, when they are changed with the admin UpdateMeasure command.
    /// </summary>
    public string[] FacilityMeasures { get; set; } = ["shuttle_run", "throw", "kick"];
}
