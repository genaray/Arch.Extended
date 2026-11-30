using System.Collections.Generic;
using Arch.Core;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Tests the phases, the order and the manual queries of generated systems.
/// </summary>
internal partial class PhaseSystem : BaseTestSystem
{
    public PhaseSystem(World world) : base(world) { }

    protected readonly List<string> Log = new();

    [Query(Phase = SystemPhase.AfterUpdate)]
    [All(typeof(IntComponentA))]
    public void After() => Log.Add("After");

    [Query(Order = 2)]
    [All(typeof(IntComponentA))]
    public void UpdateLast() => Log.Add("UpdateLast");

    [Query(Order = 1)]
    [All(typeof(IntComponentA))]
    public void UpdateSecond() => Log.Add("UpdateSecond");

    [Query]
    [All(typeof(IntComponentA))]
    public void UpdateFirst() => Log.Add("UpdateFirst");

    [Query(Phase = SystemPhase.BeforeUpdate)]
    [All(typeof(IntComponentA))]
    public void Before() => Log.Add("Before");

    [Query(AutoRun = false)]
    [All(typeof(IntComponentA))]
    public void Manual() => Log.Add("Manual");

    public override void Setup()
    {
        World.Create(new IntComponentA());
    }

    public override void Test()
    {
        base.Test();

        Assert.That(Log, Is.EqualTo(new[] { "Before", "UpdateFirst", "UpdateSecond", "UpdateLast", "After" }));

        Log.Clear();
        ManualQuery(World);
        Assert.That(Log, Is.EqualTo(new[] { "Manual" }));
    }
}

/// <summary>
///     Tests that the queries of a derived system run together with the ones of its base.
/// </summary>
internal partial class DerivedPhaseSystem : PhaseSystem
{
    public DerivedPhaseSystem(World world) : base(world) { }

    [Query]
    [All(typeof(IntComponentA))]
    public void DerivedUpdate() => Log.Add("DerivedUpdate");

    [Query(Phase = SystemPhase.AfterUpdate)]
    [All(typeof(IntComponentA))]
    public void DerivedAfter() => Log.Add("DerivedAfter");

    public override void Test()
    {
        BeforeUpdate(0);
        Update(0);
        AfterUpdate(0);

        Assert.That(Log, Is.EqualTo(new[]
        {
            "Before",
            "UpdateFirst", "UpdateSecond", "UpdateLast", "DerivedUpdate",
            "After", "DerivedAfter"
        }));
    }
}

/// <summary>
///     Tests that a hand written update is left alone, while the queries can still be run through the generated helper.
/// </summary>
internal sealed partial class ManualUpdateSystem : BaseTestSystem
{
    public ManualUpdateSystem(World world) : base(world) { }

    private int _count;

    [Query]
    [All(typeof(IntComponentA))]
    public void Count() => _count++;

    public override void Update(in int t)
    {
        RunQueries(SystemPhase.Update, in t);
        RunQueries(SystemPhase.Update, in t);
    }

    public override void Setup()
    {
        World.Create(new IntComponentA());
    }

    public override void Test()
    {
        base.Test();
        Assert.That(_count, Is.EqualTo(2));
    }
}
