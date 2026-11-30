using NUnit.Framework;

namespace Arch.System.Tests;

[TestFixture]
internal sealed class OrderingTests
{
    private static string[] NamesOf(Group<float> group) => group.Select(system => system.GetType().Name).ToArray();

    [Test]
    public void WithoutConstraints_KeepsOrderOfAddition()
    {
        var group = new Group<float>("Group", new SystemC(), new SystemA(), new SystemB());

        group.Initialize();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(SystemC), nameof(SystemA), nameof(SystemB) }));
    }

    [Test]
    public void Builder_After_MovesSystemBehindOther()
    {
        var group = new Group<float>("Group", new SystemA(), new SystemB(), new SystemC());
        group.Order<SystemA>().After<SystemC>();

        group.Initialize();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(SystemB), nameof(SystemC), nameof(SystemA) }));
    }

    [Test]
    public void Builder_Before_MovesSystemInFrontOfOther()
    {
        var group = new Group<float>("Group", new SystemA(), new SystemB(), new SystemC());
        group.Order<SystemC>().Before<SystemA>();

        group.Initialize();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(SystemB), nameof(SystemC), nameof(SystemA) }));
    }

    [Test]
    public void Builder_CanChainSeveralConstraints()
    {
        var group = new Group<float>("Group", new SystemA(), new SystemB(), new SystemC());
        group.Order<SystemB>().After<SystemC>().Before<SystemA>();

        group.Initialize();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(SystemC), nameof(SystemB), nameof(SystemA) }));
    }

    [Test]
    public void Attributes_AreResolved()
    {
        var group = new Group<float>("Group", new AttributedLast(), new SystemA(), new AttributedFirst());

        group.Initialize();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(AttributedFirst), nameof(SystemA), nameof(AttributedLast) }));
    }

    [Test]
    public void Constraints_ToSystemsOutsideOfTheGroup_AreIgnored()
    {
        var group = new Group<float>("Group", new SystemA(), new SystemB());
        group.Order<SystemA>().After<SystemC>();

        group.Initialize();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(SystemA), nameof(SystemB) }));
    }

    [Test]
    public void Constraints_MatchDerivedSystems()
    {
        var group = new Group<float>("Group", new SystemA(), new DerivedB());
        group.Order<SystemA>().After<SystemB>();

        group.Initialize();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(DerivedB), nameof(SystemA) }));
    }

    [Test]
    public void Cycle_ThrowsWithTheInvolvedSystems()
    {
        var group = new Group<float>("Cyclic", new SystemA(), new SystemB());
        group.Order<SystemA>().After<SystemB>();
        group.Order<SystemB>().After<SystemA>();

        var exception = Assert.Throws<InvalidOperationException>(() => group.Initialize());

        Assert.That(exception!.Message, Does.Contain("Cyclic").And.Contain(nameof(SystemA)).And.Contain(nameof(SystemB)));
    }

    [Test]
    public void SystemAddedAfterInitialize_IsOrderedAndInitialized()
    {
        var group = new Group<float>("Group", new SystemA(), new SystemB());
        group.Order<SystemC>().Before<SystemA>();
        group.Initialize();

        group.Add(new SystemC());

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(SystemB), nameof(SystemC), nameof(SystemA) }));
    }

    [Test]
    public void ConstraintAddedAfterInitialize_ReordersImmediately()
    {
        var group = new Group<float>("Group", new SystemA(), new SystemB());
        group.Initialize();

        group.Order<SystemA>().After<SystemB>();

        Assert.That(NamesOf(group), Is.EqualTo(new[] { nameof(SystemB), nameof(SystemA) }));
    }

    private abstract class TestSystemBase : ISystem<float>
    {
        public void Initialize() { }
        public void BeforeUpdate(in float t) { }
        public void Update(in float t) { }
        public void AfterUpdate(in float t) { }
        public void Dispose() { }
    }

    private sealed class SystemA : TestSystemBase { }

    private class SystemB : TestSystemBase { }

    private sealed class DerivedB : SystemB { }

    private sealed class SystemC : TestSystemBase { }

    [UpdateBefore(typeof(SystemA))]
    private sealed class AttributedFirst : TestSystemBase { }

    [UpdateAfter(typeof(SystemA))]
    private sealed class AttributedLast : TestSystemBase { }
}
