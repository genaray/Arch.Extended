using System.Diagnostics.Metrics;
using Arch.Core;
using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Tracing;
using Arch.System;
using NUnit.Framework;
using Schedulers;
using Schedulers.Idle;

namespace Arch.Extended.Inspector.Systems.Tests;

[TestFixture]
internal sealed class SystemProfilerTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(2);

    private World _world = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    [Test]
    public void RecordsEveryPhaseOfEverySystem()
    {
        var group = new Group<float>("Systems", new DeclaredSystem(_world, Short), new UndeclaredSystem(_world));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        RunFrames(group, 3);

        var timings = profiler.Capture();

        Assert.That(timings, Has.Count.EqualTo(6));
        Assert.That(timings.Select(timing => timing.Count), Is.All.EqualTo(3));

        var update = timings.Single(timing => timing.Name == nameof(DeclaredSystem) && timing.Phase == SystemPhase.Update);
        Assert.That(update.SystemType, Is.EqualTo(typeof(DeclaredSystem)));
        Assert.That(update.Mean, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(1.5)));
        Assert.That(update.Min, Is.LessThanOrEqualTo(update.Mean));
        Assert.That(update.Max, Is.GreaterThanOrEqualTo(update.Mean));
        Assert.That(update.Total, Is.GreaterThan(TimeSpan.Zero));
        Assert.That(update.P95, Is.GreaterThan(TimeSpan.Zero));
        Assert.That(timings[0], Is.SameAs(update), "the system that took longest comes first");
    }

    [Test]
    public void AttachCoversNestedGroups()
    {
        var nested = new Group<float>("Nested", new DeclaredSystem(_world));
        var root = new Group<float>("Root", nested, new UndeclaredSystem(_world));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(root);

        RunFrames(root, 1);

        var names = profiler.Capture().Select(timing => timing.Name).Distinct().ToArray();

        Assert.That(names, Is.EquivalentTo(new[] { "Nested", nameof(DeclaredSystem), nameof(UndeclaredSystem) }));
    }

    [Test]
    public void AttachKeepsAnExistingObserver()
    {
        var existing = new RecordingObserver();
        var group = new Group<float>("Systems", new UndeclaredSystem(_world)) { Observer = existing };
        using var profiler = new SystemProfiler<float>(publishMetrics: false);

        profiler.Attach(group);
        RunFrames(group, 1);

        Assert.That(existing.Reports, Does.Contain("UndeclaredSystem.Update"));
        Assert.That(profiler.Capture(), Is.Not.Empty);
    }

    [Test]
    public void ResetForgetsTheTimings()
    {
        var group = new Group<float>("Systems", new UndeclaredSystem(_world));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);
        RunFrames(group, 1);

        profiler.Reset();

        Assert.That(profiler.Capture(), Is.Empty);
    }

    [Test]
    public void KeepsInstancesOfOneTypeApartButSharesTheirName()
    {
        var first = new UndeclaredSystem(_world);
        var second = new UndeclaredSystem(_world);
        var group = new Group<float>("Systems", first, second);
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        RunFrames(group, 2);

        var update = profiler.Capture().Where(timing => timing.Phase == SystemPhase.Update).ToArray();

        Assert.That(update, Has.Length.EqualTo(2));
        Assert.That(update.Select(timing => timing.Name), Is.All.EqualTo(nameof(UndeclaredSystem)));
        Assert.That(update.Select(timing => timing.Count), Is.All.EqualTo(2));
    }

    [Test]
    public void RecordsEveryRunIntoTheTrace()
    {
        var trace = new ExecutionTrace();
        var group = new Group<float>("Systems", new DeclaredSystem(_world, Short));
        using var profiler = new SystemProfiler<float>(trace, publishMetrics: false);
        profiler.Attach(group);

        RunFrames(group, 2);

        var updates = trace.Capture().Where(span => span.Name == "DeclaredSystem.Update").ToArray();

        Assert.That(updates, Has.Length.EqualTo(2));
        Assert.That(updates.Select(span => span.Duration), Is.All.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(1.5)));
        Assert.That(updates.Select(span => span.ThreadId), Is.All.EqualTo(Environment.CurrentManagedThreadId));
    }

    [Test]
    public void ShowsSystemsOfAParallelGroupOnSeveralThreads()
    {
        using var scheduler = new JobScheduler(2, new FixedIdleSpinPolicy(TimeSpan.FromMilliseconds(1)));
        var trace = new ExecutionTrace();
        var duration = TimeSpan.FromMilliseconds(150);
        var group = new ParallelGroup<float>(
            "Parallel",
            new JobSchedulerExecutor(scheduler),
            new ISystem<float>[] { new DeclaredSystem(_world, duration), new OtherDeclaredSystem(_world, duration) });
        using var profiler = new SystemProfiler<float>(trace, publishMetrics: false);
        profiler.Attach(group);

        RunFrames(group, 1);

        var updates = trace.Capture().Where(span => span.Name.EndsWith(".Update")).ToArray();
        var analysis = TraceAnalyzer.Analyze(updates);

        Assert.That(updates.Select(span => span.ThreadId).Distinct().Count(), Is.EqualTo(2));
        Assert.That(updates.Select(span => span.ThreadName), Has.Some.Contain("worker"), "one system ran on a worker of the job scheduler");
        Assert.That(analysis.Parallelism, Is.GreaterThan(1.5));
    }

    [Test]
    public void PublishesTheDurationHistogramWhileSomeoneListens()
    {
        var group = new Group<float>("Systems", new DeclaredSystem(_world, Short));
        using var profiler = new SystemProfiler<float>();
        profiler.Attach(group);
        var recorded = new List<(double Seconds, string? Name, string? Phase)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == InspectorMeter.Name && instrument.Name == "arch.system.duration")
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            var dictionary = tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value);
            recorded.Add((value, (string?)dictionary["arch.system.name"], (string?)dictionary["arch.system.phase"]));
        });
        listener.Start();

        RunFrames(group, 2);

        var updates = recorded.Where(entry => entry.Name == nameof(DeclaredSystem) && entry.Phase == "Update").ToArray();

        Assert.That(updates, Has.Length.EqualTo(2));
        Assert.That(updates.Select(entry => entry.Seconds), Is.All.GreaterThanOrEqualTo(0.0015));
    }

    private static void RunFrames(Group<float> group, int frames)
    {
        var delta = 0.016f;
        group.Initialize();

        for (var frame = 0; frame < frames; frame++)
        {
            group.BeforeUpdate(in delta);
            group.Update(in delta);
            group.AfterUpdate(in delta);
        }

        group.Dispose();
    }
}
