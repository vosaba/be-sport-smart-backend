using Bss.Athletes.Abstractions;
using Bss.CombineDay.Data;
using Bss.CombineDay.Models;
using Bss.DevSeed.Services;
using Bss.Notifications.Data;
using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.CombineDay;

/// <summary>The dev seed's Combine Day part (G5-C5) on its own database: Mia's open request, find-or-create, reseed.</summary>
[Collection(CombineDaySeedCollection.Name)]
public class CombineDaySeedTests(CombineDaySeedAppFactory factory)
{
    private static readonly DateOnly SeedDay = new(2026, 12, 5);

    private async Task<DevSeedContext> RunSeedAsync(bool reseed, DateOnly day)
    {
        using var clock = factory.Clock.Set(day);
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<DevSeedRunner>().RunAsync(reseed, CancellationToken.None);
    }

    private async Task<List<CombineDayRequest>> RequestsAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICombineDayDbContext>().CombineDayRequests
            .AsNoTracking().Include(x => x.Tickets).ToListAsync();
    }

    private async Task<int> OutboxCountAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationsDbContext>().EmailOutboxItems.CountAsync();
    }

    [Fact]
    public async Task The_seed_gives_Mia_one_open_request_keeps_it_on_restarts_and_recreates_it_on_reseed()
    {
        // Another parent's request is never touched.
        var other = await factory.CreateHttpsClient().SignInAsNewParentAsync();
        var otherId = (Guid)(await other.Client.CallForJsonAsync("identity/getUserInfo"))!["userId"]!;
        var otherAthlete = await other.Client.CreateAthleteIdAsync(AthleteApi.NewAthlete(name: "Mia"));
        await other.Client.CallForJsonAsync(CombineDayAppFactory.Create, CombineDayAppFactory.NewRequest([otherAthlete]));
        var outboxBefore = await OutboxCountAsync();

        // First run: Mia (only Mia) has an open request dated the seed day.
        var first = await RunSeedAsync(reseed: false, SeedDay);
        var seeded = (await RequestsAsync()).Where(x => x.ParentUserId == first.ParentUserId).ToList();
        var request = seeded.ShouldHaveSingleItem();
        request.RequestedOn.ShouldBe(SeedDay);
        request.Zip.ShouldBe("12345");
        request.Phone.ShouldBe("+15550100");
        request.PreferredDays.ShouldBe(["Sat", "Sun"]);
        var ticket = request.Tickets.ShouldHaveSingleItem();
        ticket.AthleteId.ShouldBe(first.Athletes["Mia"].Id);
        ticket.Status.ShouldBe(CombineDayTicketStatus.Requested);
        (await OutboxCountAsync()).ShouldBe(outboxBefore); // no email while seeding

        // A restart adds nothing; a cancelled request survives it too.
        await RunSeedAsync(reseed: false, SeedDay.AddDays(3));
        (await RequestsAsync()).Count(x => x.ParentUserId == first.ParentUserId).ShouldBe(1);
        await factory.ExecuteSqlAsync($"""UPDATE "CombineDayTickets" SET "Status" = 'Cancelled', "CancelReason" = 'ParentCancelled' WHERE "Id" = '{ticket.Id}'""");
        await RunSeedAsync(reseed: false, SeedDay.AddDays(4));
        (await RequestsAsync()).Count(x => x.ParentUserId == first.ParentUserId).ShouldBe(1);

        // Reseed with the request open again: the old accounts go with their requests (no staff email while seeding),
        // Mia's request comes back on the new day.
        await factory.ExecuteSqlAsync($"""UPDATE "CombineDayTickets" SET "Status" = 'Requested', "CancelReason" = NULL WHERE "Id" = '{ticket.Id}'""");
        var later = SeedDay.AddDays(40);
        var reseeded = await RunSeedAsync(reseed: true, later);
        var all = await RequestsAsync();
        all.ShouldNotContain(x => x.ParentUserId == first.ParentUserId);
        var again = all.Where(x => x.ParentUserId == reseeded.ParentUserId).ShouldHaveSingleItem();
        again.RequestedOn.ShouldBe(later);
        again.Tickets.ShouldHaveSingleItem().AthleteId.ShouldBe(reseeded.Athletes["Mia"].Id);
        (await OutboxCountAsync()).ShouldBe(outboxBefore);

        // The other parent's request is as it was.
        var theirs = all.Where(x => x.ParentUserId == otherId).ShouldHaveSingleItem();
        theirs.Tickets.ShouldHaveSingleItem().Status.ShouldBe(CombineDayTicketStatus.Requested);
    }
}
