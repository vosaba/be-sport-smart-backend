using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Bss.Tests.CombineDay;

/// <summary>
/// The core migration AddCombineDay (G5-C5) on its own database on db-test: it is the last one, it only creates the two
/// Combine Day tables and their indexes (the ticket's athlete FK sets null, the one-open-ticket index is partial), and
/// Down removes exactly those.
/// </summary>
public class CombineDayMigrationTests
{
    private const string AddNotifications = "20261206095949_AddNotifications";
    private const string AddCombineDay = "20261206102408_AddCombineDay";

    [Fact]
    public async Task AddCombineDay_only_creates_the_combine_day_tables_and_their_indexes()
    {
        var database = new TestDatabase("combine_day_migration");
        await database.ResetAsync();
        await using var context = new Bss.Dal.CoreDbContext(new DbContextOptionsBuilder<Bss.Dal.CoreDbContext>()
            .UseNpgsql(database.CoreConnectionString, x => x.MigrationsAssembly("Bss.Dal.Migrations"))
            .Options);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync();
        (await context.Database.GetAppliedMigrationsAsync()).Last().ShouldBe(AddCombineDay);

        var statements = Statements(migrator.GenerateScript(AddNotifications, AddCombineDay));
        statements.Count.ShouldBe(7, string.Join("\n", statements));
        statements[0].ShouldStartWith("""CREATE TABLE "CombineDayRequests" (""");
        statements[0].ShouldContain("\"PreferredDays\" jsonb NOT NULL");
        statements[1].ShouldStartWith("""CREATE TABLE "CombineDayTickets" (""");
        statements[1].ShouldContain("""CONSTRAINT "FK_CombineDayTickets_Athletes_AthleteId" FOREIGN KEY ("AthleteId") REFERENCES "Athletes" ("Id") ON DELETE SET NULL""");
        statements[1].ShouldContain("""CONSTRAINT "FK_CombineDayTickets_CombineDayRequests_RequestId" FOREIGN KEY ("RequestId") REFERENCES "CombineDayRequests" ("Id") ON DELETE CASCADE""");
        statements[2].ShouldBe("""CREATE INDEX "IX_CombineDayRequests_ParentUserId" ON "CombineDayRequests" ("ParentUserId")""");
        statements[3].ShouldBe("""CREATE INDEX "IX_CombineDayTickets_AthleteId" ON "CombineDayTickets" ("AthleteId")""");
        statements[4].ShouldBe("""CREATE UNIQUE INDEX "IX_CombineDayTickets_AthleteId_Open" ON "CombineDayTickets" ("AthleteId") WHERE "AthleteId" IS NOT NULL AND "Status" IN ('Requested', 'RescheduleRequested', 'Confirmed')""");
        statements[5].ShouldBe("""CREATE INDEX "IX_CombineDayTickets_RequestId" ON "CombineDayTickets" ("RequestId")""");
        statements[6].ShouldStartWith("""INSERT INTO "__EFMigrationsHistory" """);

        var down = Statements(migrator.GenerateScript(AddCombineDay, AddNotifications));
        down.Where(x => x.StartsWith("DROP", StringComparison.Ordinal)).ShouldBe(
            ["""DROP TABLE "CombineDayTickets" """.Trim(), """DROP TABLE "CombineDayRequests" """.Trim()]);

        await database.ResetAsync();
    }

    private static List<string> Statements(string script)
        => script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("START TRANSACTION", StringComparison.Ordinal) && x != "COMMIT")
            .ToList();
}
