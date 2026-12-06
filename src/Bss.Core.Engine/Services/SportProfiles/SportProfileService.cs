using System.Diagnostics;
using Bss.Core.Bl.Configuration;
using Bss.Core.Bl.Enums;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Configuration;
using Bss.Core.Engine.Services.ComputationEngines;
using Bss.Core.Engine.Services.ComputationRequirements;
using Bss.Core.Engine.Services.MeasureValues;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Infrastructure.Shared.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bss.Core.Engine.Services.SportProfiles;

public enum SportProfilesRunOutcome
{
    /// <summary>Every sport profiled; published.</summary>
    Published,

    /// <summary>After the last retry: the sports that profiled are published, the failing ones have no profile.</summary>
    PublishedWithFailures,

    /// <summary>A sport failed every reference athlete: nothing published, a retry is queued.</summary>
    Retrying,

    /// <summary>The caches or the engine context aren't filled yet: nothing published (a retry is queued unless the retries ran out).</summary>
    NotReady,
}

/// <param name="Failed">Sports that failed every reference athlete (names only).</param>
/// <param name="RetryIn">The wait before the queued retry; null when none was queued.</param>
public sealed record SportProfilesRun(SportProfilesRunOutcome Outcome, IReadOnlyList<string> Failed, TimeSpan? RetryIn, TimeSpan Duration);

/// <summary>
/// What each sport uses (G2-C2): profiles of every Sport computation, worked out from the formulas by
/// <see cref="SportProfiler"/> in <see cref="Jobs.SportProfilesRefreshJob"/> and kept in memory until the next run.
/// </summary>
public interface ISportProfileService
{
    /// <summary>False until a run has published (the first seconds after a start).</summary>
    bool IsReady { get; }

    /// <summary>A computation's profile; null before the first run, or when the computation couldn't be profiled.</summary>
    SportProfile? Find(string computation);

    /// <summary>
    /// A catalogue row's profile: its own computation's, or for a group without one, the group of its positions'
    /// profiles (<see cref="SportProfiler.Group"/>). Null when not profiled.
    /// </summary>
    SportProfile? ForSport(CatalogSport sport);

    /// <summary>
    /// Profiles every sport and publishes the result in one step, or publishes nothing (see the implementation). Runs
    /// one at a time: a second call waits for the first.
    /// </summary>
    Task<SportProfilesRun> RefreshAsync(CancellationToken cancellationToken);
}

/// <summary>
/// - Publish-nothing is the protection: a run that finds the measure or computation cache empty, or an engine context
///   without every Sport computation of the cache, stops at once (never on <c>ContextInitialized</c> or
///   <c>ContextEmpty</c>, which can't tell a filled context). A sport that fails every reference athlete blocks the
///   run: nothing is published and a retry is queued (<see cref="SportProfileConfiguration.RetryDelaysInSeconds"/>,
///   30 s, 2 min, 10 min); after the last retry the run publishes the sports that profiled and logs the failing ones
///   (sport names only). An engine refresh triggers a run anyway.
/// - Results are built off to the side and swapped in with one assignment: readers never see half a run.
/// - Every evaluation goes through <see cref="IComputationEngine.Evaluate{TResult}"/> on its own, so user requests
///   interleave with a run.
/// </summary>
internal sealed class SportProfileService(
    ILocalCacheCollection<Measure> measureCache,
    ILocalCacheCollection<Computation> computationCache,
    IComputationRequirementService requirementService,
    IServiceFactory<IComputationEngine> engineFactory,
    IOptions<CoreEngineConfiguration> engineConfiguration,
    IOptions<CoreSportsConfiguration> sportsConfiguration,
    ISportProfilesRetryScheduler retryScheduler,
    ILogger<SportProfileService> logger)
    : ISportProfileService, IDisposable
{
    private readonly SemaphoreSlim _run = new(1, 1);
    private volatile Snapshot? _snapshot;

    /// <summary>Runs since the last publish that couldn't publish (guarded by <see cref="_run"/>).</summary>
    private int _unpublishedRuns;

    public bool IsReady => _snapshot is not null;

    public SportProfile? Find(string computation) => _snapshot?.Profiles.GetValueOrDefault(computation);

    public SportProfile? ForSport(CatalogSport sport)
    {
        var snapshot = _snapshot;
        if (snapshot is null)
        {
            return null;
        }

        if (sport.Computation is not null)
        {
            return snapshot.Profiles.GetValueOrDefault(sport.Computation);
        }

        var positions = sport.Positions
            .Select(x => snapshot.Profiles.GetValueOrDefault(x.Key))
            .OfType<SportProfile>()
            .ToList();

        return positions.Count == 0
            ? null
            : SportProfiler.Group(sport.Key, positions, snapshot.MeasureOrder, engineConfiguration.Value.SportProfile.EffectiveProfileMeasures);
    }

    public async Task<SportProfilesRun> RefreshAsync(CancellationToken cancellationToken)
    {
        await _run.WaitAsync(cancellationToken);
        try
        {
            var stopwatch = Stopwatch.StartNew();
            logger.LogInformation("Sport profiles: run started.");

            var run = await RunAsync(stopwatch, cancellationToken);

            logger.LogInformation(
                "Sport profiles: run finished in {Seconds:0.0} s: {Outcome}.",
                run.Duration.TotalSeconds, run.Outcome);

            return run;
        }
        finally
        {
            _run.Release();
        }
    }

    public void Dispose() => _run.Dispose();

    private async Task<SportProfilesRun> RunAsync(Stopwatch stopwatch, CancellationToken cancellationToken)
    {
        var measures = measureCache.GetAll()
            .Where(x => !x.Disabled)
            .OrderBy(x => x.Order)
            .ThenBy(x => x.Availability)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToList();

        var templateNames = sportsConfiguration.Value.SportFormulaTemplateNames.Values.ToHashSet(StringComparer.Ordinal);
        var sports = computationCache.GetAll()
            .Where(x => x.Type == ComputationType.Sport && x.IsExecutableByUser(isSignedIn: true) && !templateNames.Contains(x.Name))
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .ToList();

        var notReady = WhyNotReady(measures, sports);
        if (notReady is not null)
        {
            logger.LogInformation("Sport profiles: not ready ({Reason}); nothing published.", notReady);
            return NotPublished(SportProfilesRunOutcome.NotReady, [], stopwatch, giveUpAfterLastRetry: true);
        }

        var configuration = engineConfiguration.Value.SportProfile;
        var profiles = new Dictionary<string, SportProfile>(StringComparer.Ordinal);
        var failed = new List<string>();

        foreach (var sport in sports)
        {
            var engine = engineFactory.GetService(sport.Engine);
            var profile = await SportProfiler.ProfileAsync(
                sport.Name,
                measures,
                requirementService.GetCheckedMeasureRequirements(sport),
                ReferenceAthletes.All,
                values => EvaluateAsync(engine, sport, values),
                configuration,
                cancellationToken);

            if (profile is null)
            {
                failed.Add(sport.Name);
            }
            else
            {
                profiles[sport.Name] = profile;
            }
        }

        if (failed.Count == 0)
        {
            Publish(profiles, measures);
            return new SportProfilesRun(SportProfilesRunOutcome.Published, [], null, stopwatch.Elapsed);
        }

        logger.LogWarning(
            "Sport profiles: {Count} sports failed every reference athlete: {Sports}.",
            failed.Count, string.Join(", ", failed));

        var retry = NotPublished(SportProfilesRunOutcome.Retrying, failed, stopwatch, giveUpAfterLastRetry: false);
        if (retry.RetryIn is not null)
        {
            return retry;
        }

        // The retries ran out: publish the sports that profiled; the failing ones stay without a profile.
        Publish(profiles, measures);
        logger.LogWarning(
            "Sport profiles: published without {Sports} after the last retry.",
            string.Join(", ", failed));
        return new SportProfilesRun(SportProfilesRunOutcome.PublishedWithFailures, failed, null, stopwatch.Elapsed);
    }

    /// <summary>
    /// Queues the next retry, if any is left. A not-ready run that has used every retry stops trying (the next engine
    /// refresh triggers a run); a run with failing sports returns without a retry, so the caller publishes.
    /// </summary>
    private SportProfilesRun NotPublished(
        SportProfilesRunOutcome outcome,
        IReadOnlyList<string> failed,
        Stopwatch stopwatch,
        bool giveUpAfterLastRetry)
    {
        var delays = engineConfiguration.Value.SportProfile.EffectiveRetryDelays;
        if (_unpublishedRuns < delays.Length)
        {
            var delay = delays[_unpublishedRuns];
            _unpublishedRuns++;
            retryScheduler.Schedule(delay);
            logger.LogInformation("Sport profiles: retry {Attempt} of {Retries} in {Seconds} s.", _unpublishedRuns, delays.Length, delay.TotalSeconds);
            return new SportProfilesRun(outcome, failed, delay, stopwatch.Elapsed);
        }

        _unpublishedRuns = 0;
        if (giveUpAfterLastRetry)
        {
            logger.LogWarning("Sport profiles: still not ready after the last retry; waiting for the next engine refresh.");
        }

        return new SportProfilesRun(outcome, failed, null, stopwatch.Elapsed);
    }

    private void Publish(Dictionary<string, SportProfile> profiles, IReadOnlyList<Measure> measures)
    {
        _snapshot = new Snapshot(profiles, [.. measures.Select(x => x.Name)]);
        _unpublishedRuns = 0;
        retryScheduler.Cancel();
    }

    /// <summary>Why a run can't start (null when it can): it saves work; publish-nothing is the real protection.</summary>
    private string? WhyNotReady(IReadOnlyList<Measure> measures, IReadOnlyList<Computation> sports)
    {
        if (measures.Count == 0)
        {
            return "the measure cache is empty";
        }

        if (computationCache.IsEmpty || sports.Count == 0)
        {
            return "the computation cache has no sport";
        }

        foreach (var group in sports.GroupBy(x => x.Engine))
        {
            var loaded = engineFactory.GetService(group.Key).ContextComputationNames;
            var missing = group.Count(x => !loaded.Contains(x.Name));
            if (missing > 0)
            {
                return $"the {group.Key} engine context lacks {missing} of {group.Count()} sports";
            }
        }

        return null;
    }

    private async Task<double> EvaluateAsync(IComputationEngine engine, Computation sport, MeasureValue[] values)
    {
        try
        {
            // As evaluation does: without a required measure a sport gets no result.
            if (!requirementService.IsRequiredMeasureProvided(sport, values))
            {
                return double.NaN;
            }

            return await engine.Evaluate<double>(sport, values);
        }
        catch (Exception)
        {
            // A formula error is a missing result here; a sport with no result for any reference athlete is reported.
            return double.NaN;
        }
    }

    private sealed record Snapshot(IReadOnlyDictionary<string, SportProfile> Profiles, IReadOnlyList<string> MeasureOrder);
}
