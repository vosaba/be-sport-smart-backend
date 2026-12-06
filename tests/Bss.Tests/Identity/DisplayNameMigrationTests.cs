using Bss.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Bss.Tests.Identity;

/// <summary>
/// The Identity migration AddDisplayName (G4-C1) on its own database on db-test: it applies over an existing user row,
/// leaves that row's name null, and does nothing but add the one nullable column.
/// </summary>
public class DisplayNameMigrationTests
{
    private const string Initial = "20240619163535_Initial";
    private const string AddDisplayName = "20261206035211_AddDisplayName";

    private static Bss.Dal.IdentityDbContext NewContext(TestDatabase database)
        => new(new DbContextOptionsBuilder<Bss.Dal.IdentityDbContext>()
            .UseNpgsql(database.IdentityConnectionString, x => x.MigrationsAssembly("Bss.Dal.Migrations"))
            .Options);

    [Fact]
    public async Task AddDisplayName_only_adds_one_nullable_column_and_keeps_existing_rows()
    {
        var database = new TestDatabase("display_name_migration");
        await database.ResetAsync();
        await using var context = NewContext(database);
        var migrator = context.GetService<IMigrator>();

        // The database as production has it today: the initial schema with a user in it.
        await migrator.MigrateAsync(Initial);
        var userId = Guid.NewGuid();
        await using (var connection = new NpgsqlConnection(database.IdentityConnectionString))
        {
            await connection.OpenAsync();
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO "AspNetUsers" ("Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
                    "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES (@id, 'old@parents.test', 'OLD@PARENTS.TEST', 'old@parents.test', 'OLD@PARENTS.TEST',
                    false, false, false, true, 0)
                """, connection);
            insert.Parameters.AddWithValue("id", userId);
            await insert.ExecuteNonQueryAsync();
        }

        await migrator.MigrateAsync();

        (await context.Database.GetAppliedMigrationsAsync()).Last().ShouldBe(AddDisplayName);
        var user = await context.Users.SingleAsync(x => x.Id == userId);
        user.DisplayName.ShouldBeNull();
        user.Email.ShouldBe("old@parents.test");

        // The migration's SQL: one ADD COLUMN of a nullable varchar(60), and the history row.
        var script = migrator.GenerateScript(Initial, AddDisplayName);
        var statements = script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("START TRANSACTION", StringComparison.Ordinal) && x != "COMMIT")
            .ToList();
        statements.Count.ShouldBe(2, script);
        statements[0].ShouldBe("""ALTER TABLE "AspNetUsers" ADD "DisplayName" character varying(60)""", script);
        statements[1].ShouldStartWith("""INSERT INTO "__EFMigrationsHistory" """);

        await database.ResetAsync();
    }
}
