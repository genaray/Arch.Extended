using System.Linq;
using Arch.Core;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Tests the access which generated systems declare for parallel groups.
/// </summary>
internal partial class AccessSystem : BaseTestSystem
{
    public AccessSystem(World world) : base(world) { }

    [Query]
    public void Move(ref IntComponentA a, in IntComponentB b) { }

    [Query]
    public static void Combine(in IntComponentB b, ref IntComponentC c, in Entity entity) { }

    public override void Setup()
    {
        World.Create(new IntComponentA(), new IntComponentB(), new IntComponentC());
    }

    public override void Test()
    {
        var access = new ComponentAccess();
        DescribeAccess(access);

        Assert.Multiple(() =>
        {
            Assert.That(access.IsExclusive, Is.False);
            Assert.That(access.Writes, Is.EquivalentTo(new[] { typeof(IntComponentA), typeof(IntComponentC) }));
            Assert.That(access.Reads, Is.EquivalentTo(new[] { typeof(IntComponentB) }));
        });

        // Preparing resolves the queries, afterwards a parallel group can use them from several threads.
        PrepareQueries();
        base.Test();
    }
}

/// <summary>
///     Tests that the access of a base system is part of the access of a derived system.
/// </summary>
internal partial class DerivedAccessSystem : AccessSystem
{
    public DerivedAccessSystem(World world) : base(world) { }

    [Query]
    public void Extra(ref IntComponentD d) { }

    public override void Test()
    {
        var access = new ComponentAccess();
        DescribeAccess(access);

        Assert.Multiple(() =>
        {
            Assert.That(access.IsExclusive, Is.False);
            Assert.That(access.Writes, Is.EquivalentTo(new[] { typeof(IntComponentA), typeof(IntComponentC), typeof(IntComponentD) }));
            Assert.That(access.Reads, Is.EquivalentTo(new[] { typeof(IntComponentB) }));
        });
    }
}

/// <summary>
///     Tests that a query without components, which can only work through the world, makes the system exclusive.
/// </summary>
internal partial class WorldAccessSystem : BaseTestSystem
{
    public WorldAccessSystem(World world) : base(world) { }

    [Query]
    [All(typeof(IntComponentA))]
    public void ThroughTheWorld(in Entity entity) { }

    public override void Setup() { }

    public override void Test()
    {
        var access = new ComponentAccess();
        DescribeAccess(access);
        Assert.That(access.IsExclusive, Is.True);
    }
}

/// <summary>
///     Tests that systems which update by hand stay exclusive, since the generator does not know what they do.
/// </summary>
internal sealed partial class HandWrittenAccessSystem : BaseTestSystem
{
    public HandWrittenAccessSystem(World world) : base(world) { }

    [Query]
    public void Move(ref IntComponentA a) { }

    public override void Update(in int t) { }

    public override void Setup() { }

    public override void Test()
    {
        var access = new ComponentAccess();
        DescribeAccess(access);
        Assert.That(access.IsExclusive, Is.True);
    }
}
