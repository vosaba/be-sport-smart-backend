using Bss.Core.Bl.Events.MeasuresCacheRefreshed;
using Bss.Core.Bl.Models;
using Bss.Core.Engine.Services.SportCatalog;
using Bss.Core.Engine.Services.SportProfiles;
using Bss.Tests.Infrastructure;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using static Bss.Tests.Infrastructure.SportProfileTestKit;

namespace Bss.Tests.Core;

/// <summary>
/// The sport profiles job (G2-C2): it publishes all or nothing, never on a missing or half-filled engine context; it
/// retries with backoff (30 s, 2 min, 10 min) and only after the last retry publishes without a failing sport; runs
/// one at a time. Most tests use a profile service of the app's type on its own caches and engine.
/// </summary>
[Collection(AppCollection.Name)]
public class SportProfilesJobTests(BssAppFactory factory)
{
    private static readonly Measure[] FewMeasures = [Age, Gender, Height, Weight];

    [Fact]
    public async Task Before_the_engine_is_loaded_a_run_publishes_nothing_and_queues_a_retry()
    {
        // The state the measures event meets at startup: caches filled, the engine context still empty (initialized:
        // its first refresh has started, but no computation is in it yet).
        var computations = new TestCache<Computation>([Sport("test_a", "(context) => context.measures.height")]);
        using var engine = NewEngine(factory.Services);
        engine.ContextInitialized.ShouldBeTrue();
        engine.ContextComputationNames.ShouldBeEmpty();
        var retries = new RecordingRetryScheduler();
        var service = NewService(factory.Services, new TestCache<Measure>(FewMeasures), computations, engine, retries);

        var run = await service.RefreshAsync(CancellationToken.None);

        run.Outcome.ShouldBe(SportProfilesRunOutcome.NotReady);
        run.RetryIn.ShouldBe(TimeSpan.FromSeconds(30));
        service.IsReady.ShouldBeFalse();
        service.Find("test_a").ShouldBeNull();
        retries.Calls.ShouldBe(["schedule 30s"]);

        // The engine refresh loads the context and triggers a run: published, the pending retry dropped.
        engine.RefreshContext(computations.GetAll());
        engine.ContextComputationNames.ShouldBe(["test_a"]);
        (await service.RefreshAsync(CancellationToken.None)).Outcome.ShouldBe(SportProfilesRunOutcome.Published);
        service.IsReady.ShouldBeTrue();
        service.Find("test_a")!.LevelOf("height").ShouldBe(3);
        retries.Calls.ShouldBe(["schedule 30s", "cancel"]);
    }

    [Fact]
    public async Task Empty_caches_publish_nothing()
    {
        var computations = new TestCache<Computation>([Sport("test_a", "(context) => context.measures.height")]);
        using var engine = NewEngine(factory.Services, [.. computations.GetAll()]);

        var noMeasures = NewService(factory.Services, new TestCache<Measure>(), computations, engine, new RecordingRetryScheduler());
        (await noMeasures.RefreshAsync(CancellationToken.None)).Outcome.ShouldBe(SportProfilesRunOutcome.NotReady);
        noMeasures.IsReady.ShouldBeFalse();

        var noComputations = NewService(factory.Services, new TestCache<Measure>(FewMeasures), new TestCache<Computation>(), engine, new RecordingRetryScheduler());
        (await noComputations.RefreshAsync(CancellationToken.None)).Outcome.ShouldBe(SportProfilesRunOutcome.NotReady);
        noComputations.IsReady.ShouldBeFalse();
    }

    [Fact]
    public async Task A_half_filled_engine_context_never_publishes()
    {
        var a = Sport("test_a", "(context) => context.measures.height");
        var b = Sport("test_b", "(context) => context.measures.weight");
        using var engine = NewEngine(factory.Services, a); // test_b not loaded yet
        var retries = new RecordingRetryScheduler();
        var logs = new CapturingLoggerProvider();
        var service = NewService(factory.Services, new TestCache<Measure>(FewMeasures), new TestCache<Computation>([a, b]), engine, retries, logs);

        // The first run and the three retries: never published, not even after the last retry.
        for (var i = 0; i < 4; i++)
        {
            (await service.RefreshAsync(CancellationToken.None)).Outcome.ShouldBe(SportProfilesRunOutcome.NotReady);
            service.IsReady.ShouldBeFalse();
        }

        retries.Calls.ShouldBe(["schedule 30s", "schedule 120s", "schedule 600s"]);
        retries.Pending.ShouldBe(TimeSpan.FromSeconds(600)); // the last one ran (the recorder keeps it); no new one queued
        logs.Lines.ShouldContain(x => x.Contains("lacks 1 of 2 sports"));

        engine.RefreshContext([b]);
        (await service.RefreshAsync(CancellationToken.None)).Outcome.ShouldBe(SportProfilesRunOutcome.Published);
        service.Find("test_a").ShouldNotBeNull();
        service.Find("test_b").ShouldNotBeNull();
    }

    [Fact]
    public async Task A_sport_that_fails_every_reference_athlete_blocks_publishing_until_the_last_retry_then_has_no_uses()
    {
        var ok = Sport("test_ok", "(context) => context.measures.height");
        var broken = Sport("test_broken", "(context) => { throw new Error('broken'); }");
        using var engine = NewEngine(factory.Services, ok, broken);
        var retries = new RecordingRetryScheduler();
        var logs = new CapturingLoggerProvider();
        var service = NewService(factory.Services, new TestCache<Measure>(FewMeasures), new TestCache<Computation>([ok, broken]), engine, retries, logs);

        foreach (var wait in new[] { 30, 120, 600 })
        {
            var run = await service.RefreshAsync(CancellationToken.None);
            run.Outcome.ShouldBe(SportProfilesRunOutcome.Retrying);
            run.Failed.ShouldBe(["test_broken"]);
            run.RetryIn.ShouldBe(TimeSpan.FromSeconds(wait));
            service.IsReady.ShouldBeFalse();
            service.Find("test_ok").ShouldBeNull();
        }

        var last = await service.RefreshAsync(CancellationToken.None);

        last.Outcome.ShouldBe(SportProfilesRunOutcome.PublishedWithFailures);
        last.RetryIn.ShouldBeNull();
        service.IsReady.ShouldBeTrue();
        service.Find("test_ok")!.LevelOf("height").ShouldBe(3);
        service.Find("test_broken").ShouldBeNull();
        service.ForSport(new CatalogSport("test_broken", "test-broken", "test_broken", [], [])).ShouldBeNull();
        retries.Calls.ShouldBe(["schedule 30s", "schedule 120s", "schedule 600s", "cancel"]);
        logs.Lines.ShouldContain(x => x.StartsWith("Warning") && x.Contains("published without test_broken after the last retry"));

        // A group whose positions all failed has no uses either; one profiled position is enough.
        var group = new CatalogSport("test_group", "test-group", null, [], [new CatalogPosition("test_broken", "test-broken", [])]);
        service.ForSport(group).ShouldBeNull();
        var mixed = group with { Positions = [new CatalogPosition("test_broken", "test-broken", []), new CatalogPosition("test_ok", "test-ok", [])] };
        service.ForSport(mixed)!.LevelOf("height").ShouldBe(3);
    }

    [Fact]
    public async Task Two_triggers_at_once_run_one_after_the_other()
    {
        var engine = new GatedEngine("test_a");
        var logs = new CapturingLoggerProvider();
        var service = NewService(
            factory.Services,
            new TestCache<Measure>([Height]),
            new TestCache<Computation>([Sport("test_a", "(context) => 1")]),
            engine,
            new RecordingRetryScheduler(),
            logs);

        var first = Task.Run(() => service.RefreshAsync(CancellationToken.None));
        await WaitUntil(() => engine.Calls == 1);
        var second = Task.Run(() => service.RefreshAsync(CancellationToken.None));
        await Task.Delay(300);

        // The second run waits for the first, which is held inside its first evaluation.
        engine.Calls.ShouldBe(1);
        second.IsCompleted.ShouldBeFalse();

        engine.Gate.SetResult();
        var runs = await Task.WhenAll(first, second);

        runs.ShouldAllBe(x => x.Outcome == SportProfilesRunOutcome.Published);
        engine.MostAtOnce.ShouldBe(1);
        logs.Lines
            .Where(x => x.Contains("Sport profiles: run "))
            .Select(x => x.Contains("run started") ? "started" : "finished")
            .ShouldBe(["started", "finished", "started", "finished"]);
    }

    [Fact]
    public async Task At_startup_the_measures_event_comes_before_the_engine_and_its_run_queues_a_retry_that_the_engine_refresh_drops()
    {
        // BssAppFactory ran the startup jobs: the measures cache (its event triggers a run on empty computations),
        // then the computations cache (the engine refresh triggers a run that publishes).
        factory.ProfileRetries.Calls.Take(2).ShouldBe(["schedule 30s", "cancel"]);
        factory.Services.GetRequiredService<ISportProfileService>().IsReady.ShouldBeTrue();
    }

    [Fact]
    public async Task The_measures_event_runs_the_job_again()
    {
        var service = factory.Services.GetRequiredService<ISportProfileService>();
        var publishedBefore = factory.ProfileRetries.Calls.Count(x => x == "cancel");

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMediator>().Publish(new MeasuresCacheRefreshedEvent());
        }

        // Each publish drops a pending retry: one more publish.
        factory.ProfileRetries.Calls.Count(x => x == "cancel").ShouldBe(publishedBefore + 1);
        service.IsReady.ShouldBeTrue();
        service.Find(TestCatalogue.ReachSport)!.LevelOf(TestCatalogue.Height).ShouldBe(3);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                throw new ShouldAssertException("Timed out waiting.");
            }

            await Task.Delay(10);
        }
    }
}
