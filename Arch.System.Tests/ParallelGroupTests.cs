using Arch.Core;
using NUnit.Framework;
using Schedulers;

namespace Arch.System.Tests;

[TestFixture]
internal sealed class ParallelGroupTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private List<string> _log = null!;
    private JobScheduler _scheduler = null!;

    [SetUp]
    public void SetUp()
    {
        _log = new List<string>();
        _scheduler = new JobScheduler(2);
        World.SharedJobScheduler = _scheduler;
    }

    [TearDown]
    public void TearDown()
    {
        World.SharedJobScheduler = null;
        _scheduler.Dispose();
    }

    private TestSystem Create(string name) => new(name, _log);

    private static string[] Plan(ParallelGroup<float> group)
    {
        return group.DescribePlan().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    private static SystemWait<float> Wait(ISystem<float> system, WaitReason reason) => new(system, reason);

    [Test]
    public void Systems_WithDisjointAccess_WaitForNothing()
    {
        var group = new ParallelGroup<float>("Group",
            Create("A").Writes<ComponentA>(),
            Create("B").Writes<ComponentB>(),
            Create("C").Reads<ComponentC>());

        Assert.That(Plan(group), Is.EqualTo(new[] { "TestSystem", "TestSystem", "TestSystem" }));
        Assert.That(group.GetSchedule().SelectMany(entry => entry.WaitsFor), Is.Empty);
    }

    [Test]
    public void Systems_ThatConflict_WaitForTheEarlierOnesInOrderOfAddition()
    {
        var a = Create("A").Writes<ComponentA>();
        var b = Create("B").Reads<ComponentA>();
        var c = Create("C").Writes<ComponentB>();
        var d = Create("D").Writes<ComponentA>();
        var group = new ParallelGroup<float>("Group", a, b, c, d);

        var schedule = group.GetSchedule();

        Assert.That(schedule.Select(entry => entry.System), Is.EqualTo(new[] { a, b, c, d }));
        Assert.That(schedule[0].WaitsFor, Is.Empty);
        Assert.That(schedule[1].WaitsFor, Is.EqualTo(new[] { Wait(a, WaitReason.Conflict) }));
        Assert.That(schedule[2].WaitsFor, Is.Empty);
        Assert.That(schedule[3].WaitsFor, Is.EqualTo(new[] { Wait(a, WaitReason.Conflict), Wait(b, WaitReason.Conflict) }));
        Assert.That(schedule.Select(entry => entry.RunsAlone), Has.All.False);
    }

    [Test]
    public void OrderedSystems_Wait_EvenIfTheyDoNotConflict()
    {
        var first = new FirstSystem();
        var second = new SecondSystem();
        var group = new ParallelGroup<float>("Group", first, second, new IndependentSystem());
        group.Order<SecondSystem>().After<FirstSystem>();

        Assert.That(Plan(group), Is.EqualTo(new[] { "FirstSystem", "SecondSystem waits for FirstSystem", "IndependentSystem" }));
        Assert.That(group.GetSchedule()[1].WaitsFor, Is.EqualTo(new[] { Wait(first, WaitReason.Order) }));
    }

    [Test]
    public void OrderedByAttribute_Waits()
    {
        var group = new ParallelGroup<float>("Group", new AttributedSystem(), new FirstSystem());

        Assert.That(Plan(group), Is.EqualTo(new[] { "FirstSystem", "AttributedSystem waits for FirstSystem" }));
    }

    [Test]
    public void OrderStatedAfterwards_ChangesThePlan()
    {
        var group = new ParallelGroup<float>("Group", new FirstSystem(), new SecondSystem());
        Assert.That(Plan(group), Is.EqualTo(new[] { "FirstSystem", "SecondSystem" }));

        group.Order<SecondSystem>().After<FirstSystem>();

        Assert.That(Plan(group), Is.EqualTo(new[] { "FirstSystem", "SecondSystem waits for FirstSystem" }));
    }

    [Test]
    public void TwoReaders_DoNotConflict()
    {
        var group = new ParallelGroup<float>("Group", Create("A").Reads<ComponentA>(), Create("B").Reads<ComponentA>());

        Assert.That(Plan(group), Is.EqualTo(new[] { "TestSystem", "TestSystem" }));
    }

    [Test]
    public void SystemWithoutDeclaredAccess_RunsAlone()
    {
        var group = new ParallelGroup<float>("Group", Create("A").Writes<ComponentA>(), new UndeclaredSystem(), Create("B").Writes<ComponentB>());

        Assert.That(Plan(group), Is.EqualTo(new[]
        {
            "TestSystem",
            "UndeclaredSystem waits for TestSystem (runs alone)",
            "TestSystem waits for UndeclaredSystem"
        }));
    }

    [Test]
    public void ExclusiveSystem_RunsAlone()
    {
        var a = Create("A").Writes<ComponentA>();
        var b = Create("B").Exclusive();
        var group = new ParallelGroup<float>("Group", a, b);

        var schedule = group.GetSchedule();

        Assert.That(schedule[1].RunsAlone, Is.True);
        Assert.That(schedule[1].WaitsFor, Is.EqualTo(new[] { Wait(a, WaitReason.Barrier) }));
    }

    [Test]
    public void SystemsBehindABarrier_WaitForTheBarrierAndTheirOwnConflictsAfterIt()
    {
        var a = Create("A").Writes<ComponentA>();
        var b = Create("B").Writes<ComponentB>();
        var barrier = Create("Barrier").Exclusive();
        var c = Create("C").Writes<ComponentA>();
        var d = Create("D").Writes<ComponentB>();
        var e = Create("E").Reads<ComponentA>();
        var group = new ParallelGroup<float>("Group", a, b, barrier, c, d, e);

        var schedule = group.GetSchedule();

        Assert.That(schedule[2].WaitsFor, Is.EqualTo(new[] { Wait(a, WaitReason.Barrier), Wait(b, WaitReason.Barrier) }));
        Assert.That(schedule[3].WaitsFor, Is.EqualTo(new[] { Wait(barrier, WaitReason.Barrier) }), "The conflict with A is covered by the barrier.");
        Assert.That(schedule[4].WaitsFor, Is.EqualTo(new[] { Wait(barrier, WaitReason.Barrier) }));
        Assert.That(schedule[5].WaitsFor, Is.EqualTo(new[] { Wait(barrier, WaitReason.Barrier), Wait(c, WaitReason.Conflict) }));
    }

    [Test]
    public void SecondBarrier_WaitsForTheFirstOneAndTheSystemsBetween()
    {
        var first = Create("First").Exclusive();
        var a = Create("A").Writes<ComponentA>();
        var b = Create("B").Writes<ComponentB>();
        var second = Create("Second").Exclusive();
        var group = new ParallelGroup<float>("Group", first, a, b, second);

        Assert.That(group.GetSchedule()[3].WaitsFor, Is.EqualTo(new[]
        {
            Wait(first, WaitReason.Barrier), Wait(a, WaitReason.Barrier), Wait(b, WaitReason.Barrier)
        }));
    }

    [Test]
    public void DescribePlan_NamesWhatEverySystemWaitsFor()
    {
        var group = new ParallelGroup<float>("Group", new MovementSystem(), new ColorSystem(), new DebugSystem());

        Assert.That(group.DescribePlan(), Is.EqualTo(
            $"MovementSystem{Environment.NewLine}ColorSystem{Environment.NewLine}DebugSystem waits for MovementSystem, ColorSystem (runs alone){Environment.NewLine}"));
    }

    [Test]
    public void SystemWithoutConflicts_RunsWhileAnEarlierSystemStillRuns()
    {
        using var cRan = new ManualResetEventSlim();
        var cRanWhileAWasRunning = false;
        var a = Create("A").Writes<ComponentA>();
        var b = Create("B").Writes<ComponentB>();
        var c = Create("C").Reads<ComponentB>();
        a.OnUpdate = _ => cRanWhileAWasRunning = cRan.Wait(Timeout);
        c.OnUpdate = _ => cRan.Set();
        var group = new ParallelGroup<float>("Group", a, b, c);
        var delta = 1f;

        group.Update(in delta);

        Assert.That(cRanWhileAWasRunning, Is.True, "C only conflicts with B, so it must not wait for A.");
    }

    [Test]
    public void NonConflictingSystems_RunAtTheSameTime()
    {
        using var barrier = new Barrier(2);
        var reached = new bool[2];
        var first = Create("A").Writes<ComponentA>();
        var second = Create("B").Writes<ComponentB>();
        first.OnUpdate = _ => reached[0] = barrier.SignalAndWait(Timeout);
        second.OnUpdate = _ => reached[1] = barrier.SignalAndWait(Timeout);
        var group = new ParallelGroup<float>("Group", first, second);
        var delta = 1f;

        group.Update(in delta);

        Assert.That(reached, Is.EqualTo(new[] { true, true }), "Both systems should have been inside Update at the same time.");
    }

    [Test]
    public void ConflictingSystems_NeverRunAtTheSameTime()
    {
        var running = 0;
        var maximum = 0;
        void Track(float _)
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref maximum, now);
            Thread.Sleep(20);
            Interlocked.Decrement(ref running);
        }

        var first = Create("A").Writes<ComponentA>();
        var second = Create("B").Reads<ComponentA>();
        first.OnUpdate = Track;
        second.OnUpdate = Track;
        var group = new ParallelGroup<float>("Group", first, second, Create("C").Writes<ComponentB>());
        var delta = 1f;

        group.Update(in delta);

        Assert.That(maximum, Is.EqualTo(1));
        Assert.That(_log.IndexOf("A.Update"), Is.LessThan(_log.IndexOf("B.Update")));
    }

    [Test]
    public void SystemsThatAllWaitForTheOneBefore_RunOnTheCallingThreadWithoutTheExecutor()
    {
        var executor = new CountingExecutor();
        var threads = new List<int>();
        void Track(float _) => threads.Add(Environment.CurrentManagedThreadId);
        var first = Create("A").Writes<ComponentA>();
        var second = Create("B").Reads<ComponentA>();
        var third = Create("C").Writes<ComponentA>();
        first.OnUpdate = Track;
        second.OnUpdate = Track;
        third.OnUpdate = Track;
        var group = new ParallelGroup<float>("Group", executor, new ISystem<float>[] { first, second, third });
        var delta = 1f;

        group.Update(in delta);

        Assert.That(executor.Calls, Is.EqualTo(0));
        Assert.That(threads, Is.EqualTo(Enumerable.Repeat(Environment.CurrentManagedThreadId, 3)));
        Assert.That(_log, Is.EqualTo(new[] { "A.Update", "B.Update", "C.Update" }));
    }

    [Test]
    public void SystemsThatCanRunTogether_UseTheExecutor()
    {
        var executor = new CountingExecutor();
        var group = new ParallelGroup<float>("Group", executor, new ISystem<float>[] { Create("A").Writes<ComponentA>(), Create("B").Writes<ComponentB>() });
        var delta = 1f;

        group.Update(in delta);

        Assert.That(executor.Calls, Is.EqualTo(1));
    }

    [Test]
    public void EmptyGroup_AndGroupOfOneSystem_Update()
    {
        var empty = new ParallelGroup<float>("Empty");
        var single = new ParallelGroup<float>("Single", Create("A").Writes<ComponentA>());
        var delta = 1f;

        empty.Update(in delta);
        single.Update(in delta);

        Assert.That(_log, Is.EqualTo(new[] { "A.Update" }));
    }

    [Test]
    public void AllPhases_ReachAllSystemsWithTheData()
    {
        var first = Create("A").Writes<ComponentA>();
        var second = Create("B").Writes<ComponentB>();
        var group = new ParallelGroup<float>("Group", first, second);
        var delta = 0.25f;

        group.Initialize();
        group.BeforeUpdate(in delta);
        group.Update(in delta);
        group.AfterUpdate(in delta);

        Assert.That(_log, Is.SupersetOf(new[] { "A.BeforeUpdate", "B.BeforeUpdate", "A.Update", "B.Update", "A.AfterUpdate", "B.AfterUpdate" }));
        Assert.That(first.LastData, Is.EqualTo(delta));
        Assert.That(second.LastData, Is.EqualTo(delta));
    }

    [Test]
    public void Systems_ArePreparedBeforeTheyRunInParallel()
    {
        var first = Create("A").Writes<ComponentA>();
        var second = Create("B").Writes<ComponentB>();
        var group = new ParallelGroup<float>("Group", first, second);
        var delta = 1f;

        group.Update(in delta);

        Assert.That(first.PrepareCount, Is.EqualTo(1));
        Assert.That(second.PrepareCount, Is.EqualTo(1));
    }

    [Test]
    public void DisabledSystem_IsSkipped_AndTheSystemsWaitingForItStillRun()
    {
        var disabled = Create("A").Writes<ComponentA>();
        disabled.Enabled = false;
        var group = new ParallelGroup<float>("Group", disabled, Create("B").Reads<ComponentA>(), Create("C").Writes<ComponentB>());
        var delta = 1f;

        group.Update(in delta);

        Assert.That(_log, Is.EquivalentTo(new[] { "B.Update", "C.Update" }));
    }

    [Test]
    public void SystemAddedLater_IsPlanned()
    {
        var group = new ParallelGroup<float>("Group", Create("A").Writes<ComponentA>());
        group.Initialize();

        group.Add(Create("B").Writes<ComponentA>());

        Assert.That(Plan(group), Is.EqualTo(new[] { "TestSystem", "TestSystem waits for TestSystem" }));
    }

    [Test]
    public void SystemRemoved_IsLeftOutOfThePlan()
    {
        var a = Create("A").Writes<ComponentA>();
        var b = Create("B").Writes<ComponentA>();
        var group = new ParallelGroup<float>("Group", a, b);
        Assert.That(group.GetSchedule(), Has.Count.EqualTo(2));

        group.Remove(a);

        Assert.That(group.GetSchedule().Single().WaitsFor, Is.Empty);
    }

    [Test]
    public void ExceptionInSystem_ThrowsOutOfUpdate_AndGroupStaysUsable()
    {
        var failing = Create("A").Writes<ComponentA>();
        failing.OnUpdate = _ => throw new InvalidOperationException("boom");
        var group = new ParallelGroup<float>("Group", failing, Create("B").Writes<ComponentB>());
        var delta = 1f;

        var exception = Assert.Throws<AggregateException>(() => group.Update(in delta));
        Assert.That(exception!.InnerExceptions, Has.One.TypeOf<InvalidOperationException>());

        failing.OnUpdate = null;
        _log.Clear();
        group.Update(in delta);
        Assert.That(_log, Is.EquivalentTo(new[] { "A.Update", "B.Update" }));
    }

    [Test]
    public void ExceptionInSystem_DoesNotStopTheOthers()
    {
        var failing = Create("A").Writes<ComponentA>();
        failing.OnUpdate = _ => throw new InvalidOperationException("boom");
        var group = new ParallelGroup<float>("Group", failing, Create("B").Reads<ComponentA>(), Create("C").Writes<ComponentB>());
        var delta = 1f;

        Assert.That(() => group.Update(in delta), Throws.TypeOf<AggregateException>());

        Assert.That(_log, Is.EquivalentTo(new[] { "A.Update", "B.Update", "C.Update" }));
    }

    [Test]
    public void ParallelForExecutor_RunsTheGraphAsWell()
    {
        var a = Create("A").Writes<ComponentA>();
        var b = Create("B").Reads<ComponentA>();
        var group = new ParallelGroup<float>("Group", new ParallelForExecutor(), new ISystem<float>[] { a, b, Create("C").Writes<ComponentB>() });
        var delta = 1f;

        group.Update(in delta);

        Assert.That(_log, Is.EquivalentTo(new[] { "A.Update", "B.Update", "C.Update" }));
        Assert.That(_log.IndexOf("A.Update"), Is.LessThan(_log.IndexOf("B.Update")));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RandomSystems_RunOncePerFrame_InOrderAndNeverAtTheSameTimeIfTheyConflict(bool useThreadPool)
    {
        const int systemCount = 16;
        const int frames = 300;
        var random = new Random(20240607);
        var clock = 0;
        var starts = new int[systemCount];
        var ends = new int[systemCount];
        var runs = new int[systemCount];
        var spins = new int[systemCount];
        var components = new[] { typeof(ComponentA), typeof(ComponentB), typeof(ComponentC), typeof(ComponentD) };
        var systems = new StampSystem[systemCount];
        for (var index = 0; index < systemCount; index++)
        {
            systems[index] = new StampSystem(index, () => Interlocked.Increment(ref clock), starts, ends, runs, spins);
            foreach (var component in components)
            {
                switch (random.Next(4))
                {
                    case 0:
                        systems[index].Access.Read(component);
                        break;
                    case 1:
                        systems[index].Access.Write(component);
                        break;
                }
            }

            if (random.Next(12) == 0)
            {
                systems[index].Access.RequireExclusive();
            }
        }

        IParallelExecutor executor = useThreadPool ? new ParallelForExecutor() : JobSchedulerExecutor.Default;
        var group = new ParallelGroup<float>("Group", executor, systems);
        var delta = 1f;

        for (var frame = 0; frame < frames; frame++)
        {
            Array.Clear(runs);
            for (var index = 0; index < systemCount; index++)
            {
                spins[index] = random.Next(1, 200);
            }

            group.Update(in delta);

            for (var index = 0; index < systemCount; index++)
            {
                if (runs[index] != 1)
                {
                    Assert.Fail($"Frame {frame}: system {index} ran {runs[index]} times.");
                }

                for (var later = index + 1; later < systemCount; later++)
                {
                    if (systems[index].Access.ConflictsWith(systems[later].Access) && ends[index] >= starts[later])
                    {
                        Assert.Fail($"Frame {frame}: the conflicting systems {index} and {later} did not run one after the other in that order.");
                    }
                }
            }
        }
    }

    private static void InterlockedMax(ref int location, int value)
    {
        int current;
        while ((current = Volatile.Read(ref location)) < value)
        {
            Interlocked.CompareExchange(ref location, value, current);
        }
    }

    private struct ComponentD { }

    /// <summary>
    ///     Records when it started and ended, as a position of a shared clock, and how often it ran.
    /// </summary>
    private sealed class StampSystem : ISystem<float>, IParallelSystem
    {
        private readonly int _index;
        private readonly Func<int> _tick;
        private readonly int[] _starts;
        private readonly int[] _ends;
        private readonly int[] _runs;
        private readonly int[] _spins;

        public StampSystem(int index, Func<int> tick, int[] starts, int[] ends, int[] runs, int[] spins)
        {
            _index = index;
            _tick = tick;
            _starts = starts;
            _ends = ends;
            _runs = runs;
            _spins = spins;
        }

        public ComponentAccess Access { get; } = new();

        public void Initialize() { }
        public void BeforeUpdate(in float t) { }

        public void Update(in float t)
        {
            _starts[_index] = _tick();
            Thread.SpinWait(_spins[_index]);
            Interlocked.Increment(ref _runs[_index]);
            _ends[_index] = _tick();
        }

        public void AfterUpdate(in float t) { }
        public void Dispose() { }

        public void DescribeAccess(ComponentAccess access)
        {
            foreach (var type in Access.Reads)
            {
                access.Read(type);
            }

            foreach (var type in Access.Writes)
            {
                access.Write(type);
            }

            if (Access.IsExclusive)
            {
                access.RequireExclusive();
            }
        }

        public void PrepareQueries() { }
    }

    /// <summary>
    ///     Counts how often it is used and hands the work to the job scheduler executor.
    /// </summary>
    private sealed class CountingExecutor : IParallelExecutor
    {
        public int Calls { get; private set; }

        public void Run(int count, int[][] waitsFor, Action<int> run)
        {
            Calls++;
            JobSchedulerExecutor.Default.Run(count, waitsFor, run);
        }
    }

    private abstract class DeclaredSystem : ISystem<float>, IParallelSystem
    {
        public void Initialize() { }
        public void BeforeUpdate(in float t) { }
        public void Update(in float t) { }
        public void AfterUpdate(in float t) { }
        public void Dispose() { }
        public virtual void DescribeAccess(ComponentAccess access) { }
        public void PrepareQueries() { }
    }

    private sealed class FirstSystem : DeclaredSystem { }

    private sealed class SecondSystem : DeclaredSystem { }

    private sealed class IndependentSystem : DeclaredSystem { }

    private sealed class MovementSystem : DeclaredSystem
    {
        public override void DescribeAccess(ComponentAccess access) => access.Write<ComponentA>();
    }

    private sealed class ColorSystem : DeclaredSystem
    {
        public override void DescribeAccess(ComponentAccess access) => access.Write<ComponentB>();
    }

    private sealed class DebugSystem : DeclaredSystem
    {
        public override void DescribeAccess(ComponentAccess access) => access.RequireExclusive();
    }

    [UpdateAfter(typeof(FirstSystem))]
    private sealed class AttributedSystem : DeclaredSystem { }

    private sealed class UndeclaredSystem : ISystem<float>
    {
        public void Initialize() { }
        public void BeforeUpdate(in float t) { }
        public void Update(in float t) { }
        public void AfterUpdate(in float t) { }
        public void Dispose() { }
    }

    [Test]
    public void Observer_IsToldWhenTheCommandsOfASystemAreAppliedAtTheEndOfThePhase()
    {
        using var world = World.Create();
        var spawner = new RecordingSystem(world, _log, "Spawner", typeof(ComponentA));
        var group = new ParallelGroup<float>("Group", new ISystem<float>[] { spawner, Create("B").Writes<ComponentB>() }) { Observer = new OrderingObserver(_log) };
        var delta = 1f;

        group.Update(in delta);

        Assert.That(world.CountEntities(new QueryDescription()), Is.EqualTo(1));
        Assert.That(_log.Where(entry => entry.Contains("Spawner")), Is.EqualTo(new[] { "recorded Spawner", "playing back Spawner", "played back Spawner" }));
        Assert.That(spawner.DefersCommandPlayback, Is.False, "The group lets the system play back by itself again after the update.");
    }

    [Test]
    public void Commands_AreAppliedRightBeforeASystemThatRunsAlone_AndAtTheEndInOrderOfAddition()
    {
        using var world = World.Create();
        using var secondRecorded = new ManualResetEventSlim();
        var first = new RecordingSystem(world, _log, "R1", typeof(ComponentA));
        var second = new RecordingSystem(world, _log, "R2", typeof(ComponentB));
        first.OnRecorded = () => secondRecorded.Wait(Timeout);
        second.OnRecorded = secondRecorded.Set;
        var barrier = Create("Barrier").Exclusive();
        barrier.OnUpdate = _ => _log.Add($"barrier sees {world.CountEntities(new QueryDescription())}");
        var last = new RecordingSystem(world, _log, "R3", typeof(ComponentC));
        var group = new ParallelGroup<float>("Group", new ISystem<float>[] { first, second, barrier, last }) { Observer = new OrderingObserver(_log) };
        var delta = 1f;

        group.Update(in delta);

        Assert.That(_log.Where(entry => !entry.StartsWith("recorded")), Is.EqualTo(new[]
        {
            "playing back R1", "played back R1", "playing back R2", "played back R2",
            "Barrier.Update", "barrier sees 2",
            "playing back R3", "played back R3"
        }), "R2 recorded first, but the commands are applied in the order the systems were added in.");
        Assert.That(world.CountEntities(new QueryDescription()), Is.EqualTo(3));
    }

    [Test]
    public void SystemThatRunsAlone_AppliesItsOwnCommandsWithoutTheGroup()
    {
        using var world = World.Create();
        var alone = new RecordingSystem(world, _log, "Alone", null);
        var group = new ParallelGroup<float>("Group", new ISystem<float>[] { alone, Create("B").Writes<ComponentB>(), Create("C").Writes<ComponentC>() })
        {
            Observer = new OrderingObserver(_log)
        };
        var delta = 1f;
        Assert.That(group.GetSchedule()[0].RunsAlone, Is.True);

        group.Update(in delta);

        Assert.That(world.CountEntities(new QueryDescription()), Is.EqualTo(1));
        Assert.That(_log, Has.None.StartsWith("playing back"));
    }

    [Test]
    public void SystemsThatAllWaitForTheOneBefore_ApplyTheirCommandsAfterEachQueryLikeAPlainGroup()
    {
        using var world = World.Create();
        var first = new RecordingSystem(world, _log, "R1", typeof(ComponentA));
        var second = new RecordingSystem(world, _log, "R2", typeof(ComponentA));
        var group = new ParallelGroup<float>("Group", new ISystem<float>[] { first, second }) { Observer = new OrderingObserver(_log) };
        var delta = 1f;

        group.Update(in delta);

        Assert.That(world.CountEntities(new QueryDescription()), Is.EqualTo(2));
        Assert.That(_log, Has.None.StartsWith("playing back"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Chain_PlaysBackUnflushedCommandsAfterEveryUpdate(bool addConflictingSystem)
    {
        using var world = World.Create();
        using var group = new ParallelGroup<float>("Group", new SpawnSystem(world));
        if (addConflictingSystem)
        {
            group.Add(Create("Writer").Writes<ComponentA>());
        }

        for (var tick = 1; tick <= 3; tick++)
        {
            group.Update(1f);

            Assert.That(world.CountEntities(new QueryDescription().WithAll<ComponentA>()), Is.EqualTo(tick));
        }
    }

    [Test]
    public void Chain_PlaysBackUnflushedCommandsBeforeAnExclusiveSystem()
    {
        using var world = World.Create();
        var barrier = Create("Barrier").Exclusive();
        barrier.OnUpdate = _ => Assert.That(world.CountEntities(new QueryDescription()), Is.EqualTo(1));
        using var group = new ParallelGroup<float>("Group", new SpawnSystem(world), barrier);

        group.Update(1f);
    }

    [Test]
    public void Chain_PlaysBackPendingCommandsWhenALaterSystemThrows()
    {
        using var world = World.Create();
        var failing = Create("Failing").Writes<ComponentA>();
        failing.OnUpdate = _ => throw new InvalidOperationException("boom");
        using var group = new ParallelGroup<float>("Group", new SpawnSystem(world), failing);

        Assert.Throws<InvalidOperationException>(() => group.Update(1f));

        Assert.That(world.CountEntities(new QueryDescription()), Is.EqualTo(1));
    }

    private sealed class SpawnSystem(World world) : BaseSystem<World, float>(world)
    {
        public override void DescribeAccess(ComponentAccess access) => access.Write<ComponentA>();

        public override void Update(in float t)
        {
            var entity = CommandBuffer.Create(Array.Empty<ComponentType>());
            CommandBuffer.Add(entity, new ComponentA());
        }
    }

    [Test]
    public void CommandsRecordedBeforeAnException_AreAppliedAnyway()
    {
        using var world = World.Create();
        var recorder = new RecordingSystem(world, _log, "R1", typeof(ComponentA));
        var failing = Create("Failing").Writes<ComponentB>();
        failing.OnUpdate = _ => throw new InvalidOperationException("boom");
        var group = new ParallelGroup<float>("Group", new ISystem<float>[] { recorder, failing });
        var delta = 1f;

        Assert.That(() => group.Update(in delta), Throws.TypeOf<AggregateException>());

        Assert.That(world.CountEntities(new QueryDescription()), Is.EqualTo(1));
    }

    /// <summary>
    ///     Records the creation of an entity in its command buffer and plays it back right away, unless the group asks it not to.
    ///     Runs alone if it does not get a component to write.
    /// </summary>
    private sealed class RecordingSystem : BaseSystem<World, float>
    {
        private readonly List<string> _log;
        private readonly Type? _component;

        public RecordingSystem(World world, List<string> log, string name, Type? component)
            : base(world)
        {
            _log = log;
            Name = name;
            _component = component;
        }

        public string Name { get; }

        public Action? OnRecorded { get; set; }

        public override void Update(in float t)
        {
            CommandBuffer.Create(Array.Empty<ComponentType>());
            lock (_log)
            {
                _log.Add($"recorded {Name}");
            }

            OnRecorded?.Invoke();
            FlushCommands();
        }

        public override void DescribeAccess(ComponentAccess access)
        {
            if (_component is null)
            {
                access.RequireExclusive();
                return;
            }

            access.Write(_component);
        }
    }

    private sealed class OrderingObserver : ISystemObserver<float>
    {
        private readonly List<string> _log;

        public OrderingObserver(List<string> log)
        {
            _log = log;
        }

        public void OnCommandsPlayingBack(ISystem<float> system, SystemPhase phase)
        {
            _log.Add($"playing back {NameOf(system)}");
        }

        public void OnCommandsPlayedBack(ISystem<float> system, SystemPhase phase)
        {
            _log.Add($"played back {NameOf(system)}");
        }

        public void OnSystemExecuted(ISystem<float> system, SystemPhase phase, TimeSpan elapsed)
        {
        }

        private static string NameOf(ISystem<float> system) => system is RecordingSystem recording ? recording.Name : system.GetType().Name;
    }
}
