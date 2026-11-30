using Arch.Core;
using NUnit.Framework;
using Schedulers;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Tests the generated parallel queries, which run on the shared job scheduler.
/// </summary>
internal partial class ParallelSystem : BaseTestSystem
{
    private const int EntityCount = 2_000;

    public ParallelSystem(World world) : base(world) { }

    [Query(Parallel = true)]
    public static void Add([Data] int amount, ref IntComponentA a, in IntComponentB b)
    {
        a.Value += amount + b.Value;
    }

    public override void Setup()
    {
        for (var index = 0; index < EntityCount; index++)
        {
            World.Create(new IntComponentA(), new IntComponentB { Value = 1 });
        }
    }

    public override void Test()
    {
        using var scheduler = SchedulerFactory.Create();
        World.SharedJobScheduler = scheduler;

        AddQuery(World, 2);

        var sum = 0;
        var query = new QueryDescription().WithAll<IntComponentA>();
        World.Query(in query, (ref IntComponentA a) => sum += a.Value);
        Assert.That(sum, Is.EqualTo(EntityCount * 3));

        var access = new ComponentAccess();
        DescribeAccess(access);
        Assert.That(access.IsExclusive, Is.True, "Parallel queries need the main thread.");
    }
}
