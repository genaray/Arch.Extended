using Arch.Core;
using Arch.Extended.Inspector.Analysis;
using Arch.System;
using NUnit.Framework;
using Schedulers;
using Schedulers.Idle;

namespace Arch.Extended.Inspector.Systems.Tests;

/// <summary>
///     Allocates a known amount on every update, and takes a long time every so often.
/// </summary>
public sealed class AllocatingSystem : BaseSystem<World, float>
{
    public static object? Sink;

    private readonly int _bytes;
    private readonly Func<int, TimeSpan> _duration;
    private int _runs;

    public AllocatingSystem(World world, int bytes, Func<int, TimeSpan>? duration = null)
        : base(world)
    {
        _bytes = bytes;
        _duration = duration ?? (_ => TimeSpan.Zero);
    }

    public override void Update(in float t)
    {
        if (_bytes > 0)
        {
            Sink = new byte[_bytes];
        }

        var wait = _duration(_runs++);
        if (wait > TimeSpan.Zero)
        {
            Thread.Sleep(wait);
        }
    }
}

[TestFixture]
internal sealed class AllocationTests
{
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

    private static void Run(Group<float> group, int frames)
    {
        var delta = 0.016f;
        group.Initialize();
        for (var frame = 0; frame < frames; frame++)
        {
            group.Update(in delta);
        }

        group.Dispose();
    }

    [Test]
    public void MeasuresWhatASystemAllocatesPerUpdate()
    {
        var group = new Group<float>("Systems", new AllocatingSystem(_world, 10_000), new UndeclaredSystem(_world));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        Run(group, 20);

        var allocating = profiler.Capture().Single(timing => timing.Name == nameof(AllocatingSystem) && timing.Phase == SystemPhase.Update);
        var quiet = profiler.Capture().Single(timing => timing.Name == nameof(UndeclaredSystem) && timing.Phase == SystemPhase.Update);

        Assert.That(allocating.Runs.Measured, Is.EqualTo(20));
        Assert.That(allocating.Runs.AllocatedMean, Is.InRange(10_000, 10_500));
        Assert.That(allocating.Runs.AllocatedLast, Is.InRange(10_000, 10_500));
        Assert.That(allocating.Runs.AllocatedMax, Is.GreaterThanOrEqualTo(allocating.Runs.AllocatedLast));
        Assert.That(quiet.Runs.AllocatedMean, Is.LessThan(500), "a system that allocates nothing is not blamed for the allocations of its neighbours");
    }

    [Test]
    public void AGroupAllocatesWhatItsSystemsAllocate()
    {
        var nested = new Group<float>("Nested", new AllocatingSystem(_world, 8_000));
        var root = new Group<float>("Root", new ISystem<float>[] { nested });
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(root);

        Run(root, 20);

        var timings = profiler.Capture().Where(timing => timing.Phase == SystemPhase.Update).ToDictionary(timing => timing.Name);

        Assert.That(timings["Nested"].Runs.AllocatedMean, Is.InRange(8_000, 8_600));
        Assert.That(timings[nameof(AllocatingSystem)].Runs.AllocatedMean, Is.InRange(8_000, 8_500));
    }

    [Test]
    public void MeasuresEveryThreadOfAParallelGroupOnItsOwn()
    {
        using var scheduler = new JobScheduler(2, new FixedIdleSpinPolicy(TimeSpan.FromMilliseconds(1)));
        var group = new ParallelGroup<float>(
            "Parallel",
            new JobSchedulerExecutor(scheduler),
            new ISystem<float>[] { new AllocatingSystem(_world, 50_000), new OtherDeclaredSystem(_world), new DeclaredSystem(_world) });
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        Run(group, 10);

        var timings = profiler.Capture().Where(timing => timing.Phase == SystemPhase.Update).ToDictionary(timing => timing.Name);

        Assert.That(timings[nameof(AllocatingSystem)].Runs.AllocatedMean, Is.InRange(50_000, 51_000));
        Assert.That(timings[nameof(OtherDeclaredSystem)].Runs.AllocatedMean, Is.LessThan(2_000));
    }

    [Test]
    public void StillWorksForAnObserverThatKnowsNothingOfTheHook()
    {
        var group = new Group<float>("Systems", new AllocatingSystem(_world, 1_000)) { Observer = new TimingOnlyObserver() };

        Assert.DoesNotThrow(() => Run(group, 2));
    }

    [Test]
    public void ForgetsMeasurementsOfARunThatThrew()
    {
        var group = new Group<float>("Systems", new ThrowingSystem(_world), new AllocatingSystem(_world, 5_000));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);
        var delta = 0.016f;
        group.Initialize();

        Assert.Throws<InvalidOperationException>(() => group.Update(in delta));
        for (var run = 0; run < 20; run++)
        {
            group.Update(in delta);
        }

        Assert.That(profiler.Capture().Single(timing => timing.Name == nameof(AllocatingSystem)).Runs.AllocatedMean, Is.InRange(5_000, 5_500));
    }

    private sealed class ThrowingSystem : BaseSystem<World, float>
    {
        private bool _thrown;

        public ThrowingSystem(World world)
            : base(world)
        {
        }

        public override void Update(in float t)
        {
            if (!_thrown)
            {
                _thrown = true;
                throw new InvalidOperationException();
            }
        }
    }

    private sealed class TimingOnlyObserver : ISystemObserver<float>
    {
        public void OnSystemExecuted(ISystem<float> system, SystemPhase phase, TimeSpan elapsed)
        {
        }
    }
}

[TestFixture]
internal sealed class SpikeTests
{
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

    private static void Run(Group<float> group, int frames)
    {
        var delta = 0.016f;
        group.Initialize();
        for (var frame = 0; frame < frames; frame++)
        {
            group.Update(in delta);
        }

        group.Dispose();
    }

    [Test]
    public void FindsARunThatTookFarLongerThanUsual()
    {
        var system = new AllocatingSystem(_world, 0, run => run == 40 ? TimeSpan.FromMilliseconds(30) : TimeSpan.FromMilliseconds(1));
        var group = new Group<float>("Systems", system);
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        Run(group, 50);

        var spike = profiler.CaptureSpikes().Single(candidate => candidate.Duration >= TimeSpan.FromMilliseconds(25));
        Assert.That(spike.Name, Is.EqualTo(nameof(AllocatingSystem)));
        Assert.That(spike.Phase, Is.EqualTo(SystemPhase.Update));
        Assert.That(spike.Duration, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(25)));
        Assert.That(spike.Typical, Is.LessThan(TimeSpan.FromMilliseconds(5)));
        Assert.That(spike.Factor, Is.GreaterThan(5));
        Assert.That(spike.ThreadId, Is.EqualTo(Environment.CurrentManagedThreadId));
        Assert.That(spike.Timestamp, Is.GreaterThan(0));
        Assert.That(spike.Measurement, Is.Not.Null);
    }

    [Test]
    public void SaysWhatTheSpikeAllocatedAndIfTheCollectorRan()
    {
        var system = new CollectingSystem(_world);
        var group = new Group<float>("Systems", system);
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        Run(group, 50);

        var spike = profiler.CaptureSpikes().Single(candidate => candidate.Duration >= TimeSpan.FromMilliseconds(15));
        Assert.That(spike.Measurement!.Value.HadCollection, Is.True);
        Assert.That(spike.Measurement.Value.Gen2, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void IgnoresShortRunsAndTheStartWhereTheMedianMeansNothing()
    {
        var system = new AllocatingSystem(_world, 0, run => run == 3 ? TimeSpan.FromMilliseconds(20) : TimeSpan.Zero);
        var group = new Group<float>("Systems", system);
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        Run(group, 50);

        Assert.That(profiler.CaptureSpikes(), Is.Empty, "the fourth run is before enough runs were seen");
    }

    [Test]
    public void LetsYouChooseWhatIsASpike()
    {
        var system = new AllocatingSystem(_world, 0, run => run == 40 ? TimeSpan.FromMilliseconds(6) : TimeSpan.FromMilliseconds(5));
        var group = new Group<float>("Systems", system);
        using var profiler = new SystemProfiler<float>(publishMetrics: false) { SpikeFactor = 1.1, SpikeMinimum = TimeSpan.FromMilliseconds(0.5), SpikeMinSamples = 10 };
        profiler.Attach(group);

        Run(group, 50);

        Assert.That(profiler.CaptureSpikes(), Is.Not.Empty);
    }

    [Test]
    public void KeepsTheLatestSpikesFirstAndForgetsOldOnes()
    {
        var log = new SpikeLog(3);
        for (var index = 1; index <= 5; index++)
        {
            log.Add(new SystemSpike(index, DateTimeOffset.UtcNow, "S", SystemPhase.Update, TimeSpan.FromMilliseconds(index), TimeSpan.FromMilliseconds(1), null, 1));
        }

        Assert.That(log.Capture().Select(spike => spike.Timestamp), Is.EqualTo(new long[] { 5, 4, 3 }));

        log.Clear();
        Assert.That(log.Capture(), Is.Empty);
    }

    [Test]
    public void ResetForgetsSpikes()
    {
        var system = new AllocatingSystem(_world, 0, run => run == 40 ? TimeSpan.FromMilliseconds(30) : TimeSpan.FromMilliseconds(1));
        var group = new Group<float>("Systems", system);
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);
        Run(group, 50);

        profiler.Reset();

        Assert.That(profiler.CaptureSpikes(), Is.Empty);
    }

    /// <summary>
    ///     Is quick except once, where it makes the garbage collector run.
    /// </summary>
    private sealed class CollectingSystem : BaseSystem<World, float>
    {
        private int _runs;

        public CollectingSystem(World world)
            : base(world)
        {
        }

        public override void Update(in float t)
        {
            Thread.Sleep(1);
            if (++_runs == 40)
            {
                GC.Collect(2, GCCollectionMode.Forced, true);
                Thread.Sleep(20);
            }
        }
    }
}

[TestFixture]
internal sealed class AllocatingSystemRuleTests
{
    private static SystemTiming Allocating(string name, long bytesPerRun, long runs = 100, long runsWithCollection = 0)
    {
        var mean = TimeSpan.FromMilliseconds(1);
        return new SystemTiming(name, typeof(object), SystemPhase.Update, runs, TimeSpan.FromTicks(mean.Ticks * runs), mean, mean, mean, mean, mean, mean, mean,
            new RunStatistics(runs, bytesPerRun * runs, bytesPerRun, bytesPerRun * 2, runsWithCollection, 0));
    }

    private static IReadOnlyList<Finding> Evaluate(params SystemTiming[] timings)
    {
        using var world = World.Create();
        var root = new Group<float>("Root", new UndeclaredSystem(world));
        var options = new SystemAdvisorOptions();
        return new AllocatingSystemRule(options).Evaluate(new SystemAdvisorContext(SystemTree.Describe(root), timings)).ToArray();
    }

    [Test]
    public void ReportsASystemThatAllocatesEveryUpdate()
    {
        var finding = Evaluate(Allocating(nameof(UndeclaredSystem), 4_096)).Single();

        Assert.That(finding.RuleId, Is.EqualTo("ARCH-SYSTEM-ALLOCATES"));
        Assert.That(finding.Subject, Is.EqualTo(nameof(UndeclaredSystem)));
        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Info));
        Assert.That(finding.Message, Does.Contain("4 KiB per update").And.Contain("8 KiB at most"));
    }

    [Test]
    public void WarnsAboutLargeAllocationsAndMentionsCollections()
    {
        var finding = Evaluate(Allocating(nameof(UndeclaredSystem), 64 * 1024, runsWithCollection: 7)).Single();

        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Warning));
        Assert.That(finding.Message, Does.Contain("7 of its 100 updates"));
    }

    [Test]
    public void LeavesSystemsAloneThatAllocateLittleOrWereNotMeasuredEnough()
    {
        Assert.That(Evaluate(Allocating(nameof(UndeclaredSystem), 100)), Is.Empty);
        Assert.That(Evaluate(Allocating(nameof(UndeclaredSystem), 100_000, runs: 3)), Is.Empty);
    }

    [Test]
    public void DoesNotReportGroupsTwice()
    {
        Assert.That(Evaluate(Allocating("Root", 100_000)), Is.Empty);
    }
}
