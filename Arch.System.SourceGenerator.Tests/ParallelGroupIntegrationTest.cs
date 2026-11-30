using System;
using Arch.Buffer;
using Arch.Core;
using NUnit.Framework;
using Schedulers;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     A generated system which writes <see cref="IntComponentA"/>.
/// </summary>
internal sealed partial class IncrementASystem : BaseSystem<World, int>
{
    public IncrementASystem(World world) : base(world) { }

    [Query]
    private static void Increment(ref IntComponentA a) => a.Value++;
}

/// <summary>
///     A generated system which writes <see cref="IntComponentB"/>.
/// </summary>
internal sealed partial class IncrementBSystem : BaseSystem<World, int>
{
    public IncrementBSystem(World world) : base(world) { }

    [Query]
    private static void Increment(ref IntComponentB b) => b.Value++;
}

/// <summary>
///     A generated system which reads <see cref="IntComponentA"/> and therefore has to wait for <see cref="IncrementASystem"/>.
/// </summary>
internal sealed partial class SumASystem : BaseSystem<World, int>
{
    public SumASystem(World world) : base(world) { }

    public long Sum { get; private set; }

    public override void BeforeUpdate(in int t) => Sum = 0;

    [Query(Phase = SystemPhase.AfterUpdate)]
    private void Add(in IntComponentA a) => Sum += a.Value;
}

/// <summary>
///     A generated system which records the destruction of every entity into its command buffer.
/// </summary>
internal sealed partial class DestroyAllSystem : BaseSystem<World, int>
{
    public DestroyAllSystem(World world) : base(world) { }

    [Query]
    private void Destroy(in Entity entity, in IntComponentA a, CommandBuffer buffer) => buffer.Destroy(in entity);
}

/// <summary>
///     A generated system which counts the entities it iterates.
/// </summary>
internal sealed partial class CountBSystem : BaseSystem<World, int>
{
    public CountBSystem(World world) : base(world) { }

    public int Seen { get; private set; }

    [Query]
    private void Count(ref IntComponentB b) => Seen++;
}

/// <summary>
///     Runs generated systems in a <see cref="ParallelGroup{T}"/>, the access they declare decides which of them run at the same time.
/// </summary>
[TestFixture]
internal sealed class ParallelGroupIntegrationTest
{
    private const int EntityCount = 10_000;
    private const int Frames = 20;

    private World _world = null!;
    private JobScheduler _scheduler = null!;

    [SetUp]
    public void SetUp()
    {
        _scheduler = SchedulerFactory.Create();
        World.SharedJobScheduler = _scheduler;
        _world = World.Create();
        for (var index = 0; index < EntityCount; index++)
        {
            _world.Create(new IntComponentA(), new IntComponentB());
        }
    }

    [TearDown]
    public void TearDown()
    {
        World.SharedJobScheduler = null;
        _scheduler.Dispose();
        _world.Dispose();
    }

    [Test]
    public void GeneratedAccess_DecidesWhichSystemsRunTogether()
    {
        var group = new ParallelGroup<int>("Group", new IncrementASystem(_world), new IncrementBSystem(_world), new SumASystem(_world));

        var plan = group.DescribePlan().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.That(plan, Is.EqualTo(new[]
        {
            "IncrementASystem",
            "IncrementBSystem",
            "SumASystem waits for IncrementASystem, IncrementBSystem (runs alone)"
        }));
    }

    [Test]
    public void SystemsThatRecordCommands_RunNextToOthers_AndApplyThemWhenThePhaseEnds()
    {
        var count = new CountBSystem(_world);
        var group = new ParallelGroup<int>("Group", new DestroyAllSystem(_world), count);
        group.Initialize();

        Assert.That(group.DescribePlan(), Is.EqualTo($"DestroyAllSystem{Environment.NewLine}CountBSystem{Environment.NewLine}"));

        group.Update(1);

        // Nothing was destroyed while the other system iterated, the commands were applied when the phase ended.
        Assert.That(count.Seen, Is.EqualTo(EntityCount));
        Assert.That(_world.CountEntities(new QueryDescription().WithAll<IntComponentA>()), Is.EqualTo(0));
    }

    [Test]
    public void RunsManyFramesWithTheSameResultAsSequentially()
    {
        var sum = new SumASystem(_world);
        var group = new ParallelGroup<int>("Group", new IncrementASystem(_world), new IncrementBSystem(_world), sum);
        group.Initialize();

        for (var frame = 1; frame <= Frames; frame++)
        {
            group.BeforeUpdate(frame);
            group.Update(frame);
            group.AfterUpdate(frame);

            Assert.That(sum.Sum, Is.EqualTo((long)EntityCount * frame), $"Frame {frame}");
        }

        var totalB = 0L;
        var query = new QueryDescription().WithAll<IntComponentB>();
        _world.Query(in query, (ref IntComponentB b) => totalB += b.Value);
        Assert.That(totalB, Is.EqualTo((long)EntityCount * Frames));
    }
}
