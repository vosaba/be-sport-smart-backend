using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.Core.Bl.Data;
using Bss.Dal;
using Bss.Dal.Migrations.Migrations.Core;
using Bss.Tests.Infrastructure;
using Bss.UserValues.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace Bss.Tests.Athletes;

/// <summary>The athlete tables, their migration, and the one unit of work every module shares.</summary>
[Collection(AthletesCollection.Name)]
public class AthleteDataModelTests(AthletesAppFactory factory)
{
    [Fact]
    public void Every_module_interface_is_the_same_scoped_CoreDbContext()
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;

        var core = services.GetRequiredService<ICoreDbContext>();
        core.ShouldBeOfType<CoreDbContext>();
        services.GetRequiredService<IAthletesDbContext>().ShouldBeSameAs(core);
        services.GetRequiredService<IUserValuesDbContext>().ShouldBeSameAs(core);
        services.GetRequiredService<CoreDbContext>().ShouldBeSameAs(core);

        using var other = factory.Services.CreateScope();
        other.ServiceProvider.GetRequiredService<IAthletesDbContext>().ShouldNotBeSameAs(core);
    }

    [Fact]
    public void The_migration_only_creates_the_two_new_tables_their_indexes_and_keys()
    {
        var operations = new AddAthletes().UpOperations;
        string[] newTables = ["Athletes", "AthleteMeasureValues"];

        operations.ShouldNotBeEmpty();
        foreach (var operation in operations)
        {
            switch (operation)
            {
                case CreateTableOperation table:
                    newTables.ShouldContain(table.Name);
                    table.ForeignKeys.ShouldAllBe(fk => newTables.Contains(fk.PrincipalTable));
                    break;
                case CreateIndexOperation index:
                    newTables.ShouldContain(index.Table);
                    break;
                default:
                    throw new ShouldAssertException($"Unexpected migration operation {operation.GetType().Name}.");
            }
        }

        operations.OfType<CreateTableOperation>().Select(x => x.Name).ShouldBe(newTables, ignoreOrder: true);
    }

    [Fact]
    public async Task The_migration_applied_to_the_fresh_test_database()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();

        (await db.Database.GetPendingMigrationsAsync()).ShouldBeEmpty();
        (await db.Database.GetAppliedMigrationsAsync()).ShouldContain(x => x.EndsWith("_AddAthletes"));
    }

    [Fact]
    public async Task Plays_round_trip_and_values_go_with_the_athlete()
    {
        var athleteId = await AddAthleteWithValueAsync();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var athlete = await db.Athletes.SingleAsync(x => x.Id == athleteId);
            athlete.Plays.ShouldBe([new AthletePlay("volleyball", "volleyball_setter"), new AthletePlay("swimming", null)]);
            (await db.AthleteMeasureValues.CountAsync(x => x.AthleteId == athleteId)).ShouldBe(1);

            db.Athletes.Remove(athlete);
            await db.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            (await db.AthleteMeasureValues.CountAsync(x => x.AthleteId == athleteId)).ShouldBe(0);
        }
    }

    [Fact]
    public async Task One_row_per_athlete_measure_and_day()
    {
        var athleteId = await AddAthleteWithValueAsync();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var existing = await db.AthleteMeasureValues.SingleAsync(x => x.AthleteId == athleteId);

        db.AthleteMeasureValues.Add(new AthleteMeasureValue(
            athleteId, existing.MeasureName, existing.MeasuredOn, "151", null, ValueSource.Home, DateTime.UtcNow));

        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private async Task<Guid> AddAthleteWithValueAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var now = DateTime.UtcNow;

        var athlete = new Athlete(
            Guid.NewGuid(),
            new AthleteProfile("Robin", now.Year - 12, 3, "Female", "blue",
                [new AthletePlay("volleyball", "volleyball_setter"), new AthletePlay("swimming", null)]),
            "test",
            now);
        db.Athletes.Add(athlete);
        db.AthleteMeasureValues.Add(new AthleteMeasureValue(
            athlete.Id, AthletesTestCatalogue.Height, DateOnly.FromDateTime(now), "150", null, ValueSource.Home, now));
        await db.SaveChangesAsync();

        return athlete.Id;
    }
}
