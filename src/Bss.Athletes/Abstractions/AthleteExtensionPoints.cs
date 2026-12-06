using Bss.Athletes.Models;
using Bss.Core.Engine.Dto;

namespace Bss.Athletes.Abstractions;

// Extension points for later groups (01-base B2 "Extension points"). Every implementation runs on the one scoped
// CoreDbContext (see IAthletesDbContext), so what it stages is saved with the change that caused it.

/// <summary>Why a deletion guard stops an athlete's deletion: an error code and machine-readable data (errorData).</summary>
public sealed record AthleteDeletionRefusal(string Code, IReadOnlyDictionary<string, string> Data);

/// <summary>
/// Runs before DeleteAthlete, inside the same unit of work. Returns null to go ahead (changes it stages are saved
/// with the delete), or a refusal: DeleteAthlete then answers 400 with the refusal's code and data and deletes
/// nothing. Account deletion does not run the guards (each <see cref="IAccountDataContributor"/> cleans its own rows).
/// </summary>
public interface IAthleteDeletionGuard
{
    Task<AthleteDeletionRefusal?> BeforeDeleteAsync(Athlete athlete, bool cancelOpenCombineDay, CancellationToken ct);
}

/// <summary>
/// A module that stores parent or athlete data adds its rows to "download my data" and removes them on account
/// deletion. Register with <c>services.AddScoped&lt;IAccountDataContributor, ...&gt;()</c> in the module's Module.cs.
/// <see cref="IAccountData"/> runs every contributor (G4-C2 ExportMyData and DeleteAccount; the dev seed's reseed).
/// <para>
/// <b>Export</b>: only this user's rows, as plain objects with camelCase names (the JSON file the parent downloads).
/// Never another user's ids or data, staff notes, share codes, tokens, password hashes or security stamps. Return an
/// empty list (not null) when the user has no rows, so the file still shows the section.
/// </para>
/// <para>
/// <b>Delete</b>: runs inside one transaction on the shared core database with every other contributor, in
/// <see cref="Order"/>. Stage changes on the module's DbContext interface (one <c>CoreDbContext</c>): the runner saves
/// them all at the end. Calling SaveChanges or ExecuteDelete yourself is fine too; it joins the same transaction. If
/// any contributor throws, nothing of any contributor is kept. Staged emails (e.g. G5's staff email when open Combine
/// Day tickets are cancelled) are saved with the deletion, and only then. Account deletion does not run the
/// <see cref="IAthleteDeletionGuard"/>s: cancel or remove your own rows here. Must be idempotent: a retry after a
/// failure calls it again, and a second call finds nothing and does nothing. Never log names, emails or codes.
/// </para>
/// </summary>
public interface IAccountDataContributor
{
    /// <summary>The order the "athletes" section runs in: after the default 0.</summary>
    public const int AthletesOrder = 1000;

    /// <summary>The section name in the export, e.g. "athletes", "combineDayRequests". Unique.</summary>
    string Section { get; }

    /// <summary>
    /// Lower runs first, both in the export file and on delete (ties: by <see cref="Section"/>). Default 0, so modules
    /// whose rows point at athletes (Combine Day tickets, share links, notifications) run before the athletes section
    /// (<see cref="AthletesOrder"/>) and still see the athletes while they clean up.
    /// </summary>
    int Order => 0;

    Task<object?> ExportAsync(Guid userId, CancellationToken ct);

    /// <summary>Removes the user's rows. Idempotent: a second call does nothing.</summary>
    Task DeleteAsync(Guid userId, CancellationToken ct);
}

/// <summary>
/// Runs every <see cref="IAccountDataContributor"/> (G4-C2). Core database only: the Identity account itself is
/// deleted by the caller (DeleteAccount, the dev seed's reseed).
/// </summary>
public interface IAccountData
{
    /// <summary>Every contributor's section, in <see cref="IAccountDataContributor.Order"/>: section name → rows.</summary>
    Task<IReadOnlyDictionary<string, object?>> ExportAsync(Guid userId, CancellationToken ct);

    /// <summary>
    /// Every contributor's delete, in order, in one core-database transaction ending in one SaveChanges: all or
    /// nothing. Idempotent (every contributor is), so a retry after a failure finishes the job.
    /// </summary>
    Task DeleteAsync(Guid userId, CancellationToken ct);
}

/// <summary>
/// Fills GetAthletes' <c>latest.openCombineDayRequestOn</c> without this module knowing Combine Day.
/// B2 registers a default that knows no requests (every athlete: none); G5 replaces it.
/// </summary>
public interface IOpenCombineDayLookup
{
    Task<IReadOnlyDictionary<Guid, DateOnly>> GetOpenRequestDatesAsync(IReadOnlyCollection<Guid> athleteIds, CancellationToken ct);
}

/// <summary>
/// Later groups add their seed rows (Combine Day requests, share links) without editing the seed. Runs only when
/// the dev seed runs (DevSeed:Enabled, Development), after the seed accounts and the Parker family exist, in
/// <see cref="Order"/>. Find-or-create by the context's ids, so a restart adds nothing; touch only seed rows.
/// </summary>
public interface IDevSeedContributor
{
    int Order { get; }

    Task SeedAsync(DevSeedContext context, CancellationToken ct);
}

/// <summary>What a seed contributor gets: the seed day and the seed accounts' and athletes' ids.</summary>
public sealed class DevSeedContext
{
    /// <summary>The day the seed runs (UTC). Seed dates are relative to it.</summary>
    public required DateOnly Today { get; init; }

    /// <summary>True when the seed accounts were just deleted and created again (reseed).</summary>
    public required bool IsReseed { get; init; }

    /// <summary>Dana Parker, the parent with Leo, Mia and Ava.</summary>
    public required Guid ParentUserId { get; init; }

    /// <summary>A parent with no athletes ("Name your first athlete").</summary>
    public required Guid SecondParentUserId { get; init; }

    /// <summary>A staff account with the Admin role only (Combine Day admin, G5).</summary>
    public required Guid StaffUserId { get; init; }

    /// <summary>The seed parent's athletes by first name: "Leo", "Mia", "Ava".</summary>
    public required IReadOnlyDictionary<string, Athlete> Athletes { get; init; }
}

/// <summary>
/// Set for the duration of a dev seed run (scoped): code that would send notifications or staff emails while the
/// seed deletes and recreates its accounts checks <see cref="Suppressed"/> and stays quiet.
/// </summary>
public sealed class NotificationSuppression
{
    public bool Suppressed { get; set; }
}

/// <summary>
/// Profile plus latest stored values (home and coach) → sports, metrics, sharpness and profile warnings.
/// No ownership check: commands check ownership first; the shared link (G6) and coach results (G5) use it directly.
/// </summary>
public interface IAthleteEvaluationService
{
    Task<AthleteEvaluation> EvaluateAsync(Athlete athlete, CancellationToken ct);
}

/// <summary>
/// One evaluation: raw sport results (all sport entries, not grouped; <c>result</c> is NaN when the sport can't be
/// placed), metrics, sharpness (0 to 100) and profile warnings (e.g. <see cref="ProfileWarnings.AgeOutOfRange"/>).
/// </summary>
public sealed record AthleteEvaluation(
    IReadOnlyList<ComputationResultDto> Sports,
    IReadOnlyList<ComputationResultDto> Metrics,
    int Sharpness,
    IReadOnlyList<string> ProfileWarnings);

public static class ProfileWarnings
{
    /// <summary>The age from the profile is not one of the age measure's options: evaluated without age.</summary>
    public const string AgeOutOfRange = "ageOutOfRange";
}

/// <summary>
/// The one writer of AthleteMeasureValue rows. Checks every value (measure, value rules, notation, date), replaces
/// same-day rows and saves (with whatever else is staged on the shared context). <see cref="ValueSource.Coach"/> is
/// for G5's staff commands only.
/// </summary>
public interface IAthleteValueWriter
{
    Task WriteAsync(Athlete athlete, IEnumerable<AthleteValueInput> values, ValueSource source, CancellationToken ct);
}

/// <summary>
/// One value to write: a value or a notation (<see cref="Notations"/>), never both. A blank value without a notation
/// is ignored (never stored).
/// </summary>
public sealed record AthleteValueInput(string Measure, string? Value, string? Notation, DateOnly MeasuredOn);
