using Bss.Athletes.Abstractions;
using Bss.Athletes.Data;
using Bss.Athletes.Models;
using Bss.DevSeed.Configuration;
using Bss.Identity.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.DevSeed.Services;

/// <summary>
/// Creates the seed accounts and the Parker family (<see cref="SeedFamily"/>), then runs every
/// <see cref="IDevSeedContributor"/>.
/// - Find-or-create by the seed's .test emails: a second run adds nothing; it never reads, changes or deletes a row
///   of any other account (the local database is a copy of production with real users).
/// - Reseed: deletes the seed accounts (through every <see cref="IAccountDataContributor"/>, with notifications
///   suppressed) and creates them again, dated from today.
/// - Passwords: generated on the first run and kept in the credentials file; reseed reuses them.
/// Logs carry counts only: no names, no passwords.
/// </summary>
public sealed class DevSeedRunner(
    DevSeedGate gate,
    IOptions<DevSeedConfiguration> options,
    LocalFacilityMeasuresStep facilityStep,
    UserManager<ApplicationUser> users,
    IAthletesDbContext athletesDb,
    IAthleteValueWriter valueWriter,
    IEnumerable<IAccountDataContributor> accountDataContributors,
    IEnumerable<IDevSeedContributor> seedContributors,
    NotificationSuppression notifications,
    TimeProvider timeProvider,
    ILogger<DevSeedRunner> logger)
{
    public async Task<DevSeedContext> RunAsync(bool reseed, CancellationToken ct)
    {
        if (!gate.IsOpen)
        {
            throw new InvalidOperationException("The dev seed is off (DevSeed:Enabled, Development environment only).");
        }

        var credentialsFile = options.Value.CredentialsFile;
        if (string.IsNullOrWhiteSpace(credentialsFile))
        {
            throw new InvalidOperationException("DevSeed:CredentialsFile is not set: the seed has nowhere to keep its passwords.");
        }

        notifications.Suppressed = true;
        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var today = DateOnly.FromDateTime(now);

            await facilityStep.RunAsync(ct);

            var credentials = SeedCredentials.Load(credentialsFile);
            if (reseed)
            {
                await DeleteAccountsAsync(ct);
            }

            var ids = new Dictionary<SeedAccount, Guid>();
            foreach (var account in SeedFamily.Accounts)
            {
                ids[account] = await FindOrCreateAccountAsync(account, credentials);
            }

            credentials.Save();

            var athletes = await FindOrCreateFamilyAsync(ids[SeedFamily.Parent], today, now, ct);

            var context = new DevSeedContext
            {
                Today = today,
                IsReseed = reseed,
                ParentUserId = ids[SeedFamily.Parent],
                SecondParentUserId = ids[SeedFamily.SecondParent],
                StaffUserId = ids[SeedFamily.Staff],
                Athletes = athletes,
            };

            foreach (var contributor in seedContributors.OrderBy(x => x.Order))
            {
                await contributor.SeedAsync(context, ct);
            }

            logger.LogInformation("Dev seed done ({Mode}): {Accounts} accounts, {Athletes} athletes.",
                reseed ? "reseed" : "find-or-create", ids.Count, athletes.Count);
            return context;
        }
        finally
        {
            notifications.Suppressed = false;
        }
    }

    private async Task DeleteAccountsAsync(CancellationToken ct)
    {
        foreach (var account in SeedFamily.Accounts)
        {
            var user = await users.FindByEmailAsync(account.Email);
            if (user is null || !IsSeedEmail(user.Email))
            {
                continue;
            }

            foreach (var contributor in accountDataContributors)
            {
                await contributor.DeleteAsync(user.Id, ct);
            }

            Check(await users.DeleteAsync(user), "delete a seed account");
        }
    }

    private async Task<Guid> FindOrCreateAccountAsync(SeedAccount account, SeedCredentials credentials)
    {
        var password = credentials.Get(account.PasswordKey);
        var user = await users.FindByEmailAsync(account.Email);

        if (user is null)
        {
            password ??= SeedCredentials.NewPassword();
            user = new ApplicationUser { UserName = account.Email, Email = account.Email, EmailConfirmed = true };
            Check(await users.CreateAsync(user, password), "create a seed account");
        }
        else if (password is null || !await users.CheckPasswordAsync(user, password))
        {
            // The file was lost or reset (e.g. after ./restore-local.sh kept the accounts): a new password for this
            // seed account only.
            password = SeedCredentials.NewPassword();
            Check(await users.RemovePasswordAsync(user), "reset a seed password");
            Check(await users.AddPasswordAsync(user, password), "reset a seed password");
        }

        if (!await users.IsInRoleAsync(user, account.Role))
        {
            Check(await users.AddToRoleAsync(user, account.Role), "give a seed account its role");
        }

        credentials.Set(account.EmailKey, account.Email);
        credentials.Set(account.PasswordKey, password);
        return user.Id;
    }

    private async Task<Dictionary<string, Athlete>> FindOrCreateFamilyAsync(Guid parentUserId, DateOnly today, DateTime now, CancellationToken ct)
    {
        var existing = await athletesDb.Athletes.Where(x => x.ParentUserId == parentUserId).ToListAsync(ct);
        var athletes = new Dictionary<string, Athlete>(StringComparer.Ordinal);

        foreach (var seed in SeedFamily.Athletes)
        {
            var athlete = existing.FirstOrDefault(x => x.Name == seed.Name);
            if (athlete is null)
            {
                athlete = new Athlete(parentUserId,
                    new AthleteProfile(seed.Name, seed.BirthYear, seed.BirthMonth, seed.Gender, seed.Colour, seed.Plays),
                    SeedFamily.ConsentVersion, now);
                athletesDb.Push(athlete);
                await athletesDb.SaveChangesAsync(ct);

                var values = seed.Values.Select(v =>
                    new AthleteValueInput(v.Measure, v.Value, v.Notation, today.AddDays(v.DaysFromSeedDay)));
                await valueWriter.WriteAsync(athlete, values, ValueSource.Home, ct);
            }

            athletes[seed.Name] = athlete;
        }

        return athletes;
    }

    private static bool IsSeedEmail(string? email)
        => email is not null && email.EndsWith("@" + SeedFamily.Domain, StringComparison.OrdinalIgnoreCase);

    private static void Check(IdentityResult result, string what)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Dev seed could not {what}: {string.Join(", ", result.Errors.Select(x => x.Code))}");
        }
    }
}
