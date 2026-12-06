using System.Globalization;
using System.Diagnostics;
using Arch.Core;
using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Monitoring;
using Arch.System;
using NUnit.Framework;
using Schedulers;
using Schedulers.Idle;

namespace Arch.Extended.Inspector.Systems.Tests;

/// <summary>
///     Creates entities right away, as a system of a plain group may.
/// </summary>
public sealed class SpawningSystem : BaseSystem<World, float>
{
    private readonly int _perUpdate;

    public SpawningSystem(World world, int perUpdate)
        : base(world)
    {
        _perUpdate = perUpdate;
    }

    public override void Update(in float t)
    {
        for (var index = 0; index < _perUpdate; index++)
        {
            World.Create(new Position());
        }
    }
}

/// <summary>
///     Records the creation of entities in its command buffer, which a parallel group applies right before the next system that runs alone and when the phase ends.
/// </summary>
public sealed class RecordingSystem : BaseSystem<World, float>
{
    private readonly int _perUpdate;

    public RecordingSystem(World world, int perUpdate)
        : base(world)
    {
        _perUpdate = perUpdate;
    }

    public override void Update(in float t)
    {
        for (var index = 0; index < _perUpdate; index++)
        {
            CommandBuffer.Create(Array.Empty<ComponentType>());
        }

        FlushCommands();
    }

    public override void DescribeAccess(ComponentAccess access)
    {
        access.Write<Health>();
    }
}

[TestFixture]
internal sealed class StructuralChangesTests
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

    private SystemProfiler<float> Profiler()
    {
        return new SystemProfiler<float>(publishMetrics: false, changeCounter: () => WorldChanges.Count(_world));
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

    private static SystemTiming UpdateOf(SystemProfiler<float> profiler, string name)
    {
        return profiler.Capture().Single(timing => timing.Name == name && timing.Phase == SystemPhase.Update);
    }

    [Test]
    public void CountsTheEntitiesASystemCreatesWhileItRuns()
    {
        var group = new Group<float>("Systems", new SpawningSystem(_world, 5), new UndeclaredSystem(_world));
        var profiler = Profiler();
        profiler.Attach(group);

        Run(group, 10);

        Assert.That(UpdateOf(profiler, nameof(SpawningSystem)).Runs.ChangesTotal, Is.EqualTo(50));
        Assert.That(UpdateOf(profiler, nameof(SpawningSystem)).Runs.ChangesMean, Is.EqualTo(5));
        Assert.That(UpdateOf(profiler, nameof(UndeclaredSystem)).Runs.ChangesTotal, Is.Zero, "a system is not blamed for what its neighbours do");
    }

    [Test]
    public void CountsTheEntitiesWhoseCommandsAParallelGroupAppliesWhenThePhaseEnds()
    {
        using var scheduler = new JobScheduler(2, new FixedIdleSpinPolicy(TimeSpan.FromMilliseconds(1)));
        var group = new ParallelGroup<float>(
            "Parallel",
            new JobSchedulerExecutor(scheduler),
            new ISystem<float>[] { new RecordingSystem(_world, 7), new OtherDeclaredSystem(_world) });
        var profiler = Profiler();
        profiler.Attach(group);

        Run(group, 4);

        Assert.That(UpdateOf(profiler, nameof(RecordingSystem)).Runs.ChangesTotal, Is.EqualTo(28), "they were made when the phase was over, not while the system ran");
        Assert.That(UpdateOf(profiler, nameof(OtherDeclaredSystem)).Runs.ChangesTotal, Is.Zero);
    }

    [Test]
    public void CountsTheEntitiesWhoseCommandsAreAppliedBeforeASystemThatRunsAlone()
    {
        using var scheduler = new JobScheduler(2, new FixedIdleSpinPolicy(TimeSpan.FromMilliseconds(1)));
        var group = new ParallelGroup<float>(
            "Parallel",
            new JobSchedulerExecutor(scheduler),
            new ISystem<float>[] { new RecordingSystem(_world, 7), new SpawningSystem(_world, 5) });
        var profiler = Profiler();
        profiler.Attach(group);

        Run(group, 4);

        Assert.That(UpdateOf(profiler, nameof(RecordingSystem)).Runs.ChangesTotal, Is.EqualTo(28), "applied right before the system that runs alone");
        Assert.That(UpdateOf(profiler, nameof(SpawningSystem)).Runs.ChangesTotal, Is.EqualTo(20), "it is not blamed for the commands applied before it started");
    }

    [Test]
    public void ABodyThatDoesNotChangeTheWorldCountsNothing()
    {
        var group = new Group<float>("Systems", new UndeclaredSystem(_world));
        var profiler = Profiler();
        profiler.Attach(group);

        Run(group, 10);

        Assert.That(UpdateOf(profiler, nameof(UndeclaredSystem)).Runs.ChangesTotal, Is.Zero);
    }

    [Test]
    public void CountsNothingWithoutAChangeCounter()
    {
        var group = new Group<float>("Systems", new SpawningSystem(_world, 5));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);

        Run(group, 10);

        Assert.That(UpdateOf(profiler, nameof(SpawningSystem)).Runs.ChangesTotal, Is.Zero);
    }

    [Test]
    public void ReportsASystemThatChangesTheWorldALot()
    {
        var timing = new SystemTiming(nameof(SpawningSystem), typeof(object), SystemPhase.Update, 100, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero,
            new RunStatistics(100, 0, 0, 0, 0, 250_000));
        var root = new Group<float>("Root", new SpawningSystem(_world, 1));

        var finding = new StructuralChangesRule(new SystemAdvisorOptions()).Evaluate(new SystemAdvisorContext(SystemTree.Describe(root), new[] { timing })).Single();

        Assert.That(finding.RuleId, Is.EqualTo("ARCH-SYSTEM-CHURN"));
        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Warning));
        Assert.That(finding.Message, Does.Contain("2,500 entities per update"));
    }

    [Test]
    public void LeavesSystemsAloneThatChangeLittleOrWereMeasuredTooFewTimes()
    {
        var root = new Group<float>("Root", new SpawningSystem(_world, 1));
        SystemTiming Timing(long runs, long changes) => new(nameof(SpawningSystem), typeof(object), SystemPhase.Update, runs, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, new RunStatistics(runs, 0, 0, 0, 0, changes));
        var rule = new StructuralChangesRule(new SystemAdvisorOptions());
        var tree = SystemTree.Describe(root);

        Assert.That(rule.Evaluate(new SystemAdvisorContext(tree, new[] { Timing(100, 50 * 100) })), Is.Empty, "fifty per update is below the limit");
        Assert.That(rule.Evaluate(new SystemAdvisorContext(tree, new[] { Timing(3, 100_000) })), Is.Empty, "three runs say nothing");
        Assert.That(rule.Evaluate(new SystemAdvisorContext(tree, new[] { Timing(100, 150 * 100) })).Single().Severity, Is.EqualTo(FindingSeverity.Info));
    }
}

[TestFixture]
internal sealed class FrameTests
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

    private static void RunUpdate(Group<float> group)
    {
        var delta = 0.016f;
        group.Update(in delta);
    }

    [Test]
    public void AddsUpWhatEverySystemDidInTheFrame()
    {
        var slow = new DeclaredSystem(_world, TimeSpan.FromMilliseconds(5));
        var group = new Group<float>("Systems", slow, new UndeclaredSystem(_world));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);
        group.Initialize();
        profiler.EndFrame(TimeSpan.Zero);

        RunUpdate(group);
        RunUpdate(group);
        var frame = profiler.EndFrame(TimeSpan.FromMilliseconds(20));

        var systems = profiler.FrameSystems;
        Assert.That(systems, Is.EquivalentTo(new[] { nameof(DeclaredSystem), nameof(UndeclaredSystem) }), "the group is not a system of its own here");
        Assert.That(frame.Interval, Is.EqualTo(TimeSpan.FromMilliseconds(20)));
        Assert.That(frame.SystemTimes[systems.ToList().IndexOf(nameof(DeclaredSystem))], Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(9)), "two updates of at least 5 ms");
        Assert.That(frame.Work, Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(9)));
        Assert.That(frame.EndTimestamp, Is.GreaterThan(0));
    }

    [Test]
    public void StartsEveryFrameAtZero()
    {
        var group = new Group<float>("Systems", new DeclaredSystem(_world, TimeSpan.FromMilliseconds(5)));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);
        group.Initialize();

        RunUpdate(group);
        profiler.EndFrame(TimeSpan.Zero);
        var empty = profiler.EndFrame(TimeSpan.Zero);

        Assert.That(empty.Work, Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public void DoesNotCountGroupsTwice()
    {
        var nested = new Group<float>("Nested", new DeclaredSystem(_world, TimeSpan.FromMilliseconds(5)));
        var root = new Group<float>("Root", new ISystem<float>[] { nested });
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(root);
        root.Initialize();
        profiler.EndFrame(TimeSpan.Zero);

        var clock = Stopwatch.StartNew();
        RunUpdate(root);
        var elapsed = clock.Elapsed;
        var frame = profiler.EndFrame(TimeSpan.Zero);

        Assert.That(profiler.FrameSystems, Is.EqualTo(new[] { nameof(DeclaredSystem) }));
        Assert.That(frame.Work, Is.LessThanOrEqualTo(elapsed), "the system ran once, its time can not be more than the time the whole update took");
    }

    [Test]
    public void SystemsThatCameLaterHaveNoTimeInOlderFrames()
    {
        var late = new UndeclaredSystem(_world);
        var group = new Group<float>("Systems", new DeclaredSystem(_world));
        using var profiler = new SystemProfiler<float>(publishMetrics: false);
        profiler.Attach(group);
        group.Initialize();

        RunUpdate(group);
        var first = profiler.EndFrame(TimeSpan.Zero);
        group.Add(late);
        profiler.Attach(group);
        RunUpdate(group);
        var second = profiler.EndFrame(TimeSpan.Zero);

        Assert.That(first.SystemTimes, Has.Length.EqualTo(1));
        Assert.That(second.SystemTimes, Has.Length.EqualTo(2));
    }

    [Test]
    public void TheSessionKeepsTheLatestFrames()
    {
        var group = new Group<float>("Update", new ISystem<float>[] { new DeclaredSystem(_world, TimeSpan.FromMilliseconds(1)) });
        using var session = new InspectorSession<float>(_world, new[] { group }, new InspectorSessionOptions { PublishMetrics = false, FrameHistoryLength = 5, RefreshInterval = TimeSpan.Zero });
        group.Initialize();

        for (var frame = 0; frame < 9; frame++)
        {
            RunUpdate(group);
            session.Tick();
        }

        var report = session.Latest!.Frames;
        Assert.That(report.Frames, Has.Count.EqualTo(5));
        Assert.That(report.Systems, Is.EqualTo(new[] { nameof(DeclaredSystem) }));
        Assert.That(report.Frames.Select(frame => frame.EndTimestamp), Is.Ordered.Ascending);
        Assert.That(report.Frames.Skip(1).Select(frame => frame.Interval), Is.All.GreaterThan(TimeSpan.Zero));
        Assert.That(report.Frames.Select(frame => frame.SystemTimes[0]), Is.All.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(0.9)));
    }

    [Test]
    public void TheFirstTickOnlyStartsTheClock()
    {
        var group = new Group<float>("Update", new ISystem<float>[] { new DeclaredSystem(_world) });
        using var session = new InspectorSession<float>(_world, new[] { group }, new InspectorSessionOptions { PublishMetrics = false, RefreshInterval = TimeSpan.Zero });

        session.Tick();

        Assert.That(session.Latest!.Frames.Frames, Is.Empty);
    }

    [Test]
    public void TheHistoryTellsWhatTheGarbageCollectorDid()
    {
        var group = new Group<float>("Update", new ISystem<float>[] { new DeclaredSystem(_world) });
        using var session = new InspectorSession<float>(_world, new[] { group }, new InspectorSessionOptions { PublishMetrics = false, RefreshInterval = TimeSpan.Zero });
        session.Tick();

        GC.Collect(2, GCCollectionMode.Forced, true);
        session.Tick();

        var sample = session.Latest!.History.Last();
        Assert.That(sample.HeapBytes, Is.GreaterThan(0));
        Assert.That(sample.Gc.Gen2, Is.GreaterThanOrEqualTo(1));
    }
}

[TestFixture]
internal sealed class PerformanceBudgetTests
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

    private InspectorState Run(params ISystem<float>[] systems)
    {
        var group = new Group<float>("Update", systems);
        using var session = new InspectorSession<float>(_world, new[] { group }, new InspectorSessionOptions { PublishMetrics = false });
        var delta = 0.016f;
        group.Initialize();
        for (var frame = 0; frame < 20; frame++)
        {
            group.Update(in delta);
        }

        return session.Refresh();
    }

    [Test]
    public void AcceptsSystemsThatStayInsideTheirLimits()
    {
        var state = Run(new DeclaredSystem(_world, TimeSpan.FromMilliseconds(1)), new AllocatingSystem(_world, 1_000));
        var budget = new PerformanceBudget()
            .MaxMean(nameof(DeclaredSystem), TimeSpan.FromMilliseconds(50))
            .MaxP95(nameof(DeclaredSystem), TimeSpan.FromMilliseconds(100))
            .MaxAllocatedPerUpdate(nameof(AllocatingSystem), 2_000)
            .MaxStructuralChangesPerUpdate(nameof(AllocatingSystem), 0);

        Assert.That(budget.Check(state), Is.Empty);
        Assert.DoesNotThrow(() => budget.AssertWithin(state));
    }

    [TestCase(2)]
    [TestCase(4)]
    public void NamesEverySystemThatIsOverItsLimit(int durationMilliseconds)
    {
        var state = Run(new DeclaredSystem(_world, TimeSpan.FromMilliseconds(durationMilliseconds)), new AllocatingSystem(_world, 10_000));
        var budget = new PerformanceBudget()
            .MaxMean(nameof(DeclaredSystem), TimeSpan.FromMilliseconds(0.5))
            .MaxAllocatedPerUpdate(nameof(AllocatingSystem), 0);

        var violations = budget.Check(state);
        // A requested sleep can take longer, so use the mean recorded by the profiler.
        var timing = state.Systems.Timings.Single(timing => timing.Name == nameof(DeclaredSystem) && timing.Phase == SystemPhase.Update);
        var expectedMean = timing.Mean.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture);

        Assert.That(violations.Select(violation => violation.System), Is.EqualTo(new[] { nameof(DeclaredSystem), nameof(AllocatingSystem) }));
        Assert.That(violations[0].Metric, Is.EqualTo("mean time"));
        Assert.That(violations[0].Message, Is.EqualTo($"DeclaredSystem: mean time is {expectedMean} ms, the budget is 0.5 ms."));
        Assert.That(violations[1].Message, Does.Contain("allocation per update is 10,0").And.Contain("the budget is 0 B"));
    }

    [Test]
    public void ThrowsAnExceptionThatListsEverything()
    {
        var state = Run(new AllocatingSystem(_world, 10_000), new SpawningSystem(_world, 50));
        var budget = new PerformanceBudget()
            .MaxAllocatedPerUpdate(nameof(AllocatingSystem), 0)
            .MaxStructuralChangesPerUpdate(nameof(SpawningSystem), 10);

        var exception = Assert.Throws<BudgetExceededException>(() => budget.AssertWithin(state))!;

        Assert.That(exception.Violations, Has.Count.EqualTo(2));
        Assert.That(exception.Message, Does.StartWith("The performance budget is exceeded:"));
        Assert.That(exception.Message, Does.Contain("AllocatingSystem").And.Contain("SpawningSystem"));
    }

    [Test]
    public void ASystemThatWasNotMeasuredIsAViolationSoATypoDoesNotPass()
    {
        var state = Run(new DeclaredSystem(_world));

        var violation = new PerformanceBudget().MaxMean("DeclaredSystm", TimeSpan.FromSeconds(1)).Check(state).Single();

        Assert.That(violation.Message, Does.Contain("DeclaredSystm was not measured"));
    }

    [Test]
    public void MessagesDoNotDependOnTheCurrentCulture()
    {
        var state = Run(new AllocatingSystem(_world, 10_000));
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            Assert.That(new PerformanceBudget().MaxAllocatedPerUpdate(nameof(AllocatingSystem), 0).Check(state).Single().Message, Does.Contain("10,0"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Test]
    public void AnEmptyBudgetAcceptsEverything()
    {
        Assert.That(new PerformanceBudget().Check(Run(new DeclaredSystem(_world))), Is.Empty);
    }
}
