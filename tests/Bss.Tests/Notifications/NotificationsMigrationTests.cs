using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Bss.Tests.Notifications;

/// <summary>
/// The core migration AddNotifications (G5-C3) on its own database on db-test: it is the last one, it only creates the
/// two new tables and their indexes (no other table is touched), and Down removes exactly those.
/// </summary>
public class NotificationsMigrationTests
{
    private const string AddEmailOutbox = "20261206033030_AddEmailOutbox";
    private const string AddNotifications = "20261206095949_AddNotifications";

    [Fact]
    public async Task AddNotifications_only_creates_the_notification_tables_and_their_indexes()
    {
        var database = new TestDatabase("notifications_migration");
        await database.ResetAsync();
        await using var context = new Bss.Dal.CoreDbContext(new DbContextOptionsBuilder<Bss.Dal.CoreDbContext>()
            .UseNpgsql(database.CoreConnectionString, x => x.MigrationsAssembly("Bss.Dal.Migrations"))
            .Options);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync();
        (await context.Database.GetAppliedMigrationsAsync()).Last().ShouldBe(AddNotifications);

        var statements = Statements(migrator.GenerateScript(AddEmailOutbox, AddNotifications));
        statements.Count.ShouldBe(6, string.Join("\n", statements));
        statements[0].ShouldStartWith("""CREATE TABLE "NotificationPreferences" (""");
        statements[1].ShouldStartWith("""CREATE TABLE "Notifications" (""");
        statements[1].ShouldContain("""CONSTRAINT "FK_Notifications_Athletes_AthleteId" FOREIGN KEY ("AthleteId") REFERENCES "Athletes" ("Id") ON DELETE CASCADE""");
        statements[2].ShouldBe("""CREATE INDEX "IX_Notifications_AthleteId" ON "Notifications" ("AthleteId")""");
        statements[3].ShouldBe("""CREATE UNIQUE INDEX "IX_Notifications_DedupKey" ON "Notifications" ("DedupKey")""");
        statements[4].ShouldBe("""CREATE INDEX "IX_Notifications_ParentUserId_CreatedAt" ON "Notifications" ("ParentUserId", "CreatedAt" DESC)""");
        statements[5].ShouldStartWith("""INSERT INTO "__EFMigrationsHistory" """);

        var down = Statements(migrator.GenerateScript(AddNotifications, AddEmailOutbox));
        down.Where(x => x.StartsWith("DROP", StringComparison.Ordinal)).ShouldBe(
            ["""DROP TABLE "NotificationPreferences" """.Trim(), """DROP TABLE "Notifications" """.Trim()]);

        await database.ResetAsync();
    }

    private static List<string> Statements(string script)
        => script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("START TRANSACTION", StringComparison.Ordinal) && x != "COMMIT")
            .ToList();
}
