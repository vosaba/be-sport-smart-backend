using Bss.Athletes.Abstractions;
using Bss.Athletes.Services;

namespace Bss.DevSeed.Services;

/// <summary>
/// Leo's read-only link (G6-C5), dated the seed day, so the Family page shows "Read-only link is on · Manage".
/// Only the code's hash is stored and the seed keeps no copy of the code (it is never written or logged anywhere):
/// a working address for local checks comes from "a new link" (CreateAthleteShareLink with replace) as Dana.
/// Find-or-create: when Leo's link is on, nothing happens (a restart adds nothing). Reads and writes only the seed
/// athlete's links; a reseed removes the old link with the old Leo (cascade) and this creates a new one.
/// </summary>
internal sealed class SeedShareLinkContributor(AthleteShareLinks links) : IDevSeedContributor
{
    public const string AthleteName = "Leo";

    public int Order => 20;

    public async Task SeedAsync(DevSeedContext context, CancellationToken ct)
    {
        if (!context.Athletes.TryGetValue(AthleteName, out var leo)
            || await links.GetActiveAsync(leo.Id, ct) is not null)
        {
            return;
        }

        await links.CreateAsync(leo, replace: false, ct);
    }
}
