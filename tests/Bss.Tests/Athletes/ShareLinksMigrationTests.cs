using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Bss.Tests.Athletes;

/// <summary>
/// The core migration AddAthleteShareLinks (G6-C5) on its own database on db-test: it creates only the share-link table
/// (FK to Athletes, cascade) and its two indexes, and Down removes exactly that table.
/// </summary>
public class ShareLinksMigrationTests
{
    private const string AddCombineDay = "20261206102408_AddCombineDay";
    private const string AddAthleteShareLinks = "20261206103911_AddAthleteShareLinks";

    [Fact]
    public async Task AddAthleteShareLinks_only_creates_the_share_link_table_and_its_indexes()
    {
        var database = new TestDatabase("sharelinks_migration");
        await database.ResetAsync();
        await using var context = new Bss.Dal.CoreDbContext(new DbContextOptionsBuilder<Bss.Dal.CoreDbContext>()
            .UseNpgsql(database.CoreConnectionString, x => x.MigrationsAssembly("Bss.Dal.Migrations"))
            .Options);
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync();
        (await context.Database.GetAppliedMigrationsAsync()).ShouldContain(AddAthleteShareLinks);

        var statements = Statements(migrator.GenerateScript(AddCombineDay, AddAthleteShareLinks));
        statements.Count.ShouldBe(4, string.Join("\n", statements));
        statements[0].ShouldStartWith("""CREATE TABLE "AthleteShareLinks" (""");
        statements[0].ShouldContain("\"CodeHash\" bytea NOT NULL");
        statements[0].ShouldNotContain("\"Code\" ");
        statements[0].ShouldContain("""CONSTRAINT "FK_AthleteShareLinks_Athletes_AthleteId" FOREIGN KEY ("AthleteId") REFERENCES "Athletes" ("Id") ON DELETE CASCADE""");
        statements[1].ShouldBe("""CREATE UNIQUE INDEX "IX_AthleteShareLinks_AthleteId_Active" ON "AthleteShareLinks" ("AthleteId") WHERE "RevokedAt" IS NULL""");
        statements[2].ShouldBe("""CREATE UNIQUE INDEX "IX_AthleteShareLinks_CodeHash" ON "AthleteShareLinks" ("CodeHash")""");
        statements[3].ShouldStartWith("""INSERT INTO "__EFMigrationsHistory" """);

        var down = Statements(migrator.GenerateScript(AddAthleteShareLinks, AddCombineDay));
        down.Where(x => x.StartsWith("DROP", StringComparison.Ordinal)).ShouldBe(["""DROP TABLE "AthleteShareLinks" """.Trim()]);

        await database.ResetAsync();
    }

    private static List<string> Statements(string script)
        => script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("START TRANSACTION", StringComparison.Ordinal) && x != "COMMIT")
            .ToList();
}
