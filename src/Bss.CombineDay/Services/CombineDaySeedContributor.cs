using Bss.Athletes.Abstractions;
using Bss.CombineDay.Data;
using Microsoft.EntityFrameworkCore;

namespace Bss.CombineDay.Services;

/// <summary>
/// Dev seed (01-base B2 "Dev seed"; runs only when the seed runs): Mia's open request from the designs, "requested 5 Dec"
/// (the seed day), ZIP 12345, phone +1 555 0100 (a fictional number), Sat and Sun, made through the same service as
/// CreateCombineDayRequest, so Mia also gets her "request received" item. While the seed runs no email is queued.
/// <para>
/// Find-or-create: it creates the request only when Mia has no Combine Day ticket at all, so a restart adds nothing and a
/// request cancelled or changed while checking the app survives the next start (dotnet watch restarts often), as the
/// seed's display name does. A reseed deletes the seed accounts with every row (no staff email) and this creates Mia's
/// request again, dated from the new seed day. It reads and writes only the seed parent's rows.
/// </para>
/// </summary>
internal sealed class CombineDaySeedContributor(ICombineDayDbContext db, CombineDayRequestService requests) : IDevSeedContributor
{
    public const string SeedAthlete = "Mia";
    public const string Zip = "12345";
    public const string Phone = "+1 555 0100";
    public static readonly string[] PreferredDays = ["Sat", "Sun"];

    public int Order => 100;

    public async Task SeedAsync(DevSeedContext context, CancellationToken ct)
    {
        if (!context.Athletes.TryGetValue(SeedAthlete, out var mia))
        {
            return;
        }

        var exists = await db.CombineDayRequests
            .Where(x => x.ParentUserId == context.ParentUserId)
            .SelectMany(x => x.Tickets)
            .AnyAsync(x => x.AthleteId == mia.Id, ct);
        if (exists)
        {
            return;
        }

        await requests.CreateAsync(context.ParentUserId, [mia.Id], Zip, PreferredDays, Phone, ct);
    }
}
