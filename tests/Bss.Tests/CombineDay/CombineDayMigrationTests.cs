using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Bss.Tests.CombineDay;

/// <summary>
/// The core migrations of Combine Day on their own database on db-test. AddCombineDay (G5-C5) only creates the two
/// Combine Day tables and their indexes (the ticket's athlete FK sets null, the one-open-ticket index is partial), and
/// Down removes exactly those. AddCombineDayStaffTimes (G5-C6, after G6-C5's AddAthleteShareLinks) only adds two nullable timestamps to the
/// tickets (when staff first confirmed, when they last moved), for the staff page's history. AddCombineDayResultsMeasuredOn
/// (G5-C7, the last one) only adds the nullable date the coach measured a ticket's results on.
/// </summary>
public class CombineDayMigrationTests
{
    private const string AddNotifications = "20261206095949_AddNotifications";
    private const string AddCombineDay = "20261206102408_AddCombineDay";
    private const string AddAthleteShareLinks = "20261206103911_AddAthleteShareLinks";
    private const string AddCombineDayStaffTimes = "20261206110539_AddCombineDayStaffTimes";
    private const string AddCombineDayResultsMeasuredOn = "20261207155100_AddCombineDayResultsMeasuredOn";
    private const string ReleaseRedesignDataFlags = "20261207181335_ReleaseRedesignDataFlags";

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
        (await context.Database.GetAppliedMigrationsAsync()).ShouldContain(AddCombineDay);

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

    [Fact]
    public async Task AddCombineDayStaffTimes_only_adds_two_nullable_ticket_timestamps()
    {
        var database = new TestDatabase("combine_day_staff_migration");
        await database.ResetAsync();
        await using var context = new Bss.Dal.CoreDbContext(new DbContextOptionsBuilder<Bss.Dal.CoreDbContext>()
            .UseNpgsql(database.CoreConnectionString, x => x.MigrationsAssembly("Bss.Dal.Migrations"))
            .Options);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync();
        (await context.Database.GetAppliedMigrationsAsync()).ShouldContain(AddCombineDayStaffTimes);

        var statements = Statements(migrator.GenerateScript(AddAthleteShareLinks, AddCombineDayStaffTimes));
        statements.Count.ShouldBe(3, string.Join("\n", statements));
        statements[0].ShouldBe("""ALTER TABLE "CombineDayTickets" ADD "ConfirmedAt" timestamp with time zone""");
        statements[1].ShouldBe("""ALTER TABLE "CombineDayTickets" ADD "MovedAt" timestamp with time zone""");
        statements[2].ShouldStartWith("""INSERT INTO "__EFMigrationsHistory" """);

        var down = Statements(migrator.GenerateScript(AddCombineDayStaffTimes, AddAthleteShareLinks));
        down.Where(x => !x.StartsWith("DELETE FROM", StringComparison.Ordinal)).ShouldBe([
            "ALTER TABLE \"CombineDayTickets\" DROP COLUMN \"ConfirmedAt\"",
            "ALTER TABLE \"CombineDayTickets\" DROP COLUMN \"MovedAt\"",
        ]);

        await database.ResetAsync();
    }

    [Fact]
    public async Task AddCombineDayResultsMeasuredOn_only_adds_the_nullable_results_day()
    {
        var database = new TestDatabase("combine_day_results_migration");
        await database.ResetAsync();
        await using var context = new Bss.Dal.CoreDbContext(new DbContextOptionsBuilder<Bss.Dal.CoreDbContext>()
            .UseNpgsql(database.CoreConnectionString, x => x.MigrationsAssembly("Bss.Dal.Migrations"))
            .Options);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync();
        (await context.Database.GetAppliedMigrationsAsync()).ShouldContain(AddCombineDayResultsMeasuredOn);

        var statements = Statements(migrator.GenerateScript(AddCombineDayStaffTimes, AddCombineDayResultsMeasuredOn));
        statements.Count.ShouldBe(2, string.Join("\n", statements));
        statements[0].ShouldBe("""ALTER TABLE "CombineDayTickets" ADD "ResultsMeasuredOn" date""");
        statements[1].ShouldStartWith("""INSERT INTO "__EFMigrationsHistory" """);

        var down = Statements(migrator.GenerateScript(AddCombineDayResultsMeasuredOn, AddCombineDayStaffTimes));
        down.Where(x => !x.StartsWith("DELETE FROM", StringComparison.Ordinal)).ShouldBe([
            "ALTER TABLE \"CombineDayTickets\" DROP COLUMN \"ResultsMeasuredOn\"",
        ]);

        await database.ResetAsync();
    }

    [Fact]
    public async Task ReleaseRedesignDataFlags_is_the_last_and_only_flips_the_guarded_release_data()
    {
        var database = new TestDatabase("release_data_flags_migration");
        await database.ResetAsync();
        await using var context = new Bss.Dal.CoreDbContext(new DbContextOptionsBuilder<Bss.Dal.CoreDbContext>()
            .UseNpgsql(database.CoreConnectionString, x => x.MigrationsAssembly("Bss.Dal.Migrations"))
            .Options);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync();
        (await context.Database.GetAppliedMigrationsAsync()).Last().ShouldBe(ReleaseRedesignDataFlags);

        var up = Statements(migrator.GenerateScript(AddCombineDayResultsMeasuredOn, ReleaseRedesignDataFlags))
            .Where(x => !x.StartsWith("INSERT INTO", StringComparison.Ordinal)).ToList();
        up.ShouldBe([
            "UPDATE \"Measures\" SET \"Availability\" = 8 WHERE \"Name\" IN ('shuttle_run', 'throw', 'kick') AND \"Availability\" = 1",
            "UPDATE \"Computations\" SET \"Availability\" = 1 WHERE \"Name\" = 'height_at_18' AND \"Availability\" = 2",
        ]);

        var down = Statements(migrator.GenerateScript(ReleaseRedesignDataFlags, AddCombineDayResultsMeasuredOn))
            .Where(x => !x.StartsWith("DELETE FROM", StringComparison.Ordinal)).ToList();
        down.ShouldBe([
            "UPDATE \"Computations\" SET \"Availability\" = 2 WHERE \"Name\" = 'height_at_18' AND \"Availability\" = 1",
            "UPDATE \"Measures\" SET \"Availability\" = 1 WHERE \"Name\" IN ('shuttle_run', 'throw', 'kick') AND \"Availability\" = 8",
        ]);

        await database.ResetAsync();
    }

    private static List<string> Statements(string script)
        => script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("START TRANSACTION", StringComparison.Ordinal) && x != "COMMIT")
            .ToList();
}
