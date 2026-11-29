using Arch.Core;
using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Entities;
using Arch.System;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Systems.Tests;

[TestFixture]
internal sealed class InspectorSessionTests
{
    private World _world = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
        for (var index = 0; index < 100; index++)
        {
            _world.Create(new Position(), new Velocity());
        }
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    [Test]
    public void HasNoStateBeforeTheFirstTick()
    {
        using var session = CreateSession(out _);

        Assert.That(session.Latest, Is.Null);
    }

    [Test]
    public void TickCapturesTheFirstStateAtOnceAndThenWaitsForTheInterval()
    {
        using var session = CreateSession(out _, new InspectorSessionOptions { RefreshInterval = TimeSpan.FromHours(1), PublishMetrics = false });

        Assert.That(session.Tick(), Is.True);
        var first = session.Latest;
        Assert.That(session.Tick(), Is.False);

        Assert.That(session.Latest, Is.SameAs(first));
    }

    [Test]
    public void TickRefreshesEveryTimeWithoutInterval()
    {
        using var session = CreateSession(out _, new InspectorSessionOptions { RefreshInterval = TimeSpan.Zero, PublishMetrics = false });

        Assert.That(session.Tick(), Is.True);
        Assert.That(session.Tick(), Is.True);
    }

    [Test]
    public void CapturesWorldSystemsAndTrace()
    {
        using var session = CreateSession(out var update, new InspectorSessionOptions { PublishMetrics = false });
        RunFrames(update, 12);

        var state = session.Refresh();

        Assert.That(state.World.Snapshot.EntityCount, Is.EqualTo(100));
        Assert.That(state.Systems.Roots.Single().Name, Is.EqualTo("Update"));
        Assert.That(state.Systems.Roots.Single().Children.Select(node => node.Name), Is.EqualTo(new[] { nameof(DeclaredSystem), nameof(UndeclaredSystem) }));
        Assert.That(state.Systems.Timings.Any(timing => timing.Name == nameof(DeclaredSystem) && timing.Phase == SystemPhase.Update && timing.Count == 12), Is.True);
        Assert.That(state.Systems.Insights.Select(insight => insight.Name), Is.EqualTo(new[] { nameof(DeclaredSystem) }));
        Assert.That(state.Trace.Events.Any(span => span.Name == "DeclaredSystem.Update"), Is.True);
        Assert.That(state.Trace.Analysis.Threads, Is.Not.Empty);
    }

    [Test]
    public void RunsBothAdvisors()
    {
        var parallel = new ParallelGroup<float>("Parallel", new JobSchedulerExecutor(null), new ISystem<float>[] { new DeclaredSystem(_world), new UndeclaredSystem(_world) });
        using var session = new InspectorSession<float>(_world, new[] { parallel }, new InspectorSessionOptions { PublishMetrics = false, WorldAdvisor = new AdvisorOptions { SparseFillRatio = 1.1 } });

        var state = session.Refresh();

        Assert.That(state.Systems.Findings.Select(finding => finding.RuleId), Is.EqualTo(new[] { "ARCH-SYSTEM-EXCLUSIVE" }));
        Assert.That(state.World.Findings.Select(finding => finding.RuleId), Does.Contain("ARCH-SPARSE-ARCHETYPE"));
    }

    [Test]
    public void ObservesSeveralRootGroups()
    {
        var update = new Group<float>("Update", new ISystem<float>[] { new DeclaredSystem(_world) });
        var draw = new Group<float>("Draw", new ISystem<float>[] { new UndeclaredSystem(_world) });
        using var session = new InspectorSession<float>(_world, new[] { update, draw }, new InspectorSessionOptions { PublishMetrics = false });
        RunFrames(update, 1);
        RunFrames(draw, 1);

        var state = session.Refresh();

        Assert.That(state.Systems.Roots.Select(root => root.Name), Is.EqualTo(new[] { "Update", "Draw" }));
        Assert.That(state.Systems.Timings.Select(timing => timing.Name), Is.SupersetOf(new[] { nameof(DeclaredSystem), nameof(UndeclaredSystem) }));
    }

    [Test]
    public void ReportsAFindingOnceEvenWithSeveralRootGroups()
    {
        var slow = new DeclaredSystem(_world, TimeSpan.FromMilliseconds(3));
        var quick = new OtherDeclaredSystem(_world);
        var update = new Group<float>("Update", new ISystem<float>[] { slow, quick });
        var draw = new Group<float>("Draw", new ISystem<float>[] { new UndeclaredSystem(_world) });
        using var session = new InspectorSession<float>(_world, new[] { update, draw }, new InspectorSessionOptions { PublishMetrics = false });
        RunFrames(update, 15);
        RunFrames(draw, 15);

        var dominant = session.Refresh().Systems.Findings.Where(finding => finding.RuleId == "ARCH-SYSTEM-DOMINANT").ToArray();

        Assert.That(dominant, Has.Length.EqualTo(1));
        Assert.That(dominant[0].Subject, Is.EqualTo(nameof(DeclaredSystem)));
    }

    [Test]
    public void KeepsAnObserverThatWasSetBefore()
    {
        var existing = new RecordingObserver();
        var update = new Group<float>("Update", new ISystem<float>[] { new UndeclaredSystem(_world) }) { Observer = existing };
        using var session = new InspectorSession<float>(_world, new[] { update }, new InspectorSessionOptions { PublishMetrics = false });

        RunFrames(update, 1);

        Assert.That(existing.Reports, Does.Contain("UndeclaredSystem.Update"));
        Assert.That(session.Refresh().Systems.Timings, Is.Not.Empty);
    }

    [Test]
    public void ThePublishedStateCanBeReadWhileTheSessionKeepsRefreshing()
    {
        using var session = CreateSession(out var update, new InspectorSessionOptions { RefreshInterval = TimeSpan.Zero, PublishMetrics = false });
        using var stop = new CancellationTokenSource();
        var failures = 0;
        var reader = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                var state = session.Latest;
                if (state is not null && state.World.Snapshot.EntityCount != 100)
                {
                    Interlocked.Increment(ref failures);
                }
            }
        });
        reader.Start();

        for (var frame = 0; frame < 200; frame++)
        {
            RunFrames(update, 1);
            session.Tick();
        }

        stop.Cancel();
        reader.Join();

        Assert.That(failures, Is.Zero);
    }

    [Test]
    public void KeepsAHistoryAndForgetsTheOldestSamples()
    {
        using var session = CreateSession(out _, new InspectorSessionOptions { PublishMetrics = false, HistoryLength = 3 });

        for (var refresh = 0; refresh < 5; refresh++)
        {
            _world.Create(new Position());
            session.Refresh();
        }

        var history = session.Latest!.History;

        Assert.That(history, Has.Count.EqualTo(3));
        Assert.That(history.Select(sample => sample.Entities), Is.EqualTo(new[] { 103, 104, 105 }));
        Assert.That(history.Select(sample => sample.At), Is.Ordered);
    }

    [Test]
    public void HistoryShowsHowLongTheSystemsTookRecentlyAndNotSinceTheStart()
    {
        using var session = CreateSession(out var update, new InspectorSessionOptions { PublishMetrics = false });
        var slow = new DeclaredSystem(_world, TimeSpan.FromMilliseconds(4));
        var group = new Group<float>("Slow", new ISystem<float>[] { slow });
        using var other = new InspectorSession<float>(_world, new[] { group }, new InspectorSessionOptions { PublishMetrics = false });

        RunFrames(group, 3);
        var busy = other.Refresh().History.Last();
        var idle = other.Refresh().History.Last();
        RunFrames(group, 3);
        var again = other.Refresh().History.Last();

        Assert.That(busy.SystemMeans[nameof(DeclaredSystem)], Is.GreaterThanOrEqualTo(3.5));
        Assert.That(busy.SystemMs, Is.GreaterThanOrEqualTo(3.5));
        Assert.That(idle.SystemMeans[nameof(DeclaredSystem)], Is.Zero, "nothing ran since the last refresh");
        Assert.That(idle.SystemMs, Is.Zero);
        Assert.That(again.SystemMeans[nameof(DeclaredSystem)], Is.GreaterThanOrEqualTo(3.5));
        Assert.That(update, Is.Not.Null);
    }

    [Test]
    public async Task AnswersEntityRequestsOnTheNextTick()
    {
        using var session = CreateSession(out _, new InspectorSessionOptions { PublishMetrics = false });

        var pending = Task.Run(() => session.QueryAsync(EntityQuery.All));
        await Task.Delay(100);
        Assert.That(pending.IsCompleted, Is.False, "the game thread has not ticked yet");

        session.Tick();
        var page = await pending;

        Assert.That(page.Total, Is.EqualTo(100));
        Assert.That(page.Items, Has.Count.EqualTo(100));
    }

    [Test]
    public async Task InspectsAnEntityOnTheNextTick()
    {
        using var session = CreateSession(out _, new InspectorSessionOptions { PublishMetrics = false });
        var item = EntityBrowser.Page(_world, EntityQuery.All).Items[0];

        var pending = session.InspectAsync(item.Id, item.Version);
        session.Tick();
        var details = await pending;

        Assert.That(details!.Id, Is.EqualTo(item.Id));
        Assert.That(details.Components.Select(component => component.Name), Is.EquivalentTo(new[] { nameof(Position), nameof(Velocity) }));
    }

    [Test]
    public void GivesUpIfTheGameDoesNotTick()
    {
        using var session = CreateSession(out _, new InspectorSessionOptions { PublishMetrics = false, EntityRequestTimeout = TimeSpan.FromMilliseconds(50) });

        Assert.ThrowsAsync<TimeoutException>(async () => await session.QueryAsync(EntityQuery.All));
    }

    /// <summary>
    ///     The declared system takes a moment: a run that is quicker than one tick of a <see cref="TimeSpan"/> has a duration of zero, which tells nothing about the data it touched.
    /// </summary>
    private InspectorSession<float> CreateSession(out Group<float> update, InspectorSessionOptions? options = null)
    {
        update = new Group<float>("Update", new ISystem<float>[] { new DeclaredSystem(_world, TimeSpan.FromMilliseconds(1)), new UndeclaredSystem(_world) });
        return new InspectorSession<float>(_world, new[] { update }, options ?? new InspectorSessionOptions { PublishMetrics = false });
    }

    private static void RunFrames(Group<float> group, int frames)
    {
        var delta = 0.016f;
        for (var frame = 0; frame < frames; frame++)
        {
            group.BeforeUpdate(in delta);
            group.Update(in delta);
            group.AfterUpdate(in delta);
        }
    }
}
