using Arch.Core;
using Arch.System;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Systems.Tests;

[TestFixture]
internal sealed class SystemTreeTests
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

    [Test]
    public void DescribesTheNestingAndKindsOfGroups()
    {
        var parallel = new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new OtherDeclaredSystem(_world));
        var fixedStep = new FixedStepGroup<float>("Fixed", 0.02f, time => time, 0.02f, 5, new UndeclaredSystem(_world));
        var root = new Group<float>("Root", parallel, fixedStep);

        var tree = SystemTree.Describe(root);

        Assert.That(tree.Name, Is.EqualTo("Root"));
        Assert.That(tree.Kind, Is.EqualTo(SystemKind.Group));
        Assert.That(tree.Children.Select(child => (child.Name, child.Kind)), Is.EqualTo(new[]
        {
            ("Parallel", SystemKind.ParallelGroup),
            ("Fixed", SystemKind.FixedStepGroup)
        }));
        Assert.That(tree.Children[0].Children.Select(child => child.Name), Is.EqualTo(new[] { nameof(DeclaredSystem), nameof(OtherDeclaredSystem) }));
        Assert.That(tree.Flatten().Select(node => node.Name), Is.EqualTo(new[]
        {
            "Root", "Parallel", nameof(DeclaredSystem), nameof(OtherDeclaredSystem), "Fixed", nameof(UndeclaredSystem)
        }));
    }

    [Test]
    public void ReadsTheDeclaredAccess()
    {
        var tree = SystemTree.Describe(new Group<float>("Root", new DeclaredSystem(_world)));

        var access = tree.Children.Single().Access!;

        Assert.That(access.IsExclusive, Is.False);
        Assert.That(access.Reads, Is.EqualTo(new[] { typeof(Position) }));
        Assert.That(access.Writes, Is.EqualTo(new[] { typeof(Velocity) }));
        Assert.That(access.Touched, Is.EquivalentTo(new[] { typeof(Position), typeof(Velocity) }));
    }

    [Test]
    public void TreatsSystemsWithoutADeclarationAsExclusive()
    {
        var tree = SystemTree.Describe(new Group<float>("Root", new UndeclaredSystem(_world)));

        Assert.That(tree.Children.Single().Access!.IsExclusive, Is.True);
        Assert.That(tree.Access, Is.Null, "a group can not say what it touches");
    }

    [Test]
    public void OnlySystemsThatRunAloneAreMarkedInAParallelGroup()
    {
        var nested = new Group<float>("Nested", new DeclaredSystem(_world));
        var parallel = new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new UndeclaredSystem(_world), nested);
        var sequential = new Group<float>("Sequential", new UndeclaredSystem(_world));

        var tree = SystemTree.Describe(new Group<float>("Root", parallel, sequential));

        var blocking = tree.Flatten().Where(node => node.RunsAlone).Select(node => node.Name).ToArray();

        Assert.That(blocking, Is.EquivalentTo(new[] { nameof(UndeclaredSystem), "Nested" }));
        Assert.That(tree.Children[1].Children.Single().RunsAlone, Is.False, "systems of a regular group run one after another anyway");
    }

    [Test]
    public void ReflectsDisabledSystems()
    {
        var disabled = new DeclaredSystem(_world) { Enabled = false };

        var tree = SystemTree.Describe(new Group<float>("Root", disabled, new OtherDeclaredSystem(_world)));

        Assert.That(tree.Children.Select(child => child.Enabled), Is.EqualTo(new[] { false, true }));
    }

    [Test]
    public void TakesWhatASystemWaitsForFromTheParallelGroup()
    {
        var parallel = new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new OtherDeclaredSystem(_world), new DeclaredSystem(_world), new UndeclaredSystem(_world));

        var children = SystemTree.Describe(parallel).Children;

        Assert.That(children[0].WaitsFor, Is.Empty);
        Assert.That(children[1].WaitsFor, Is.Empty, "touches something else, so it runs next to the first one");
        Assert.That(children[2].WaitsFor, Is.EqualTo(new[] { new SystemWait(0, WaitReason.Conflict) }), "the sibling index tells the first of two systems of the same type");
        Assert.That(children[3].WaitsFor, Is.EqualTo(new[]
        {
            new SystemWait(0, WaitReason.Barrier), new SystemWait(1, WaitReason.Barrier), new SystemWait(2, WaitReason.Barrier)
        }));
        Assert.That(children.Select(child => child.RunsAlone), Is.EqualTo(new[] { false, false, false, true }));
    }

    [Test]
    public void ReportsOrderingsAndWaitsBehindABarrier()
    {
        var parallel = new ParallelGroup<float>("Parallel", new UndeclaredSystem(_world), new DeclaredSystem(_world), new OtherDeclaredSystem(_world));
        parallel.Order<OtherDeclaredSystem>().After<DeclaredSystem>();

        var children = SystemTree.Describe(parallel).Children;

        Assert.That(children[1].WaitsFor, Is.EqualTo(new[] { new SystemWait(0, WaitReason.Barrier) }));
        Assert.That(children[2].WaitsFor, Is.EqualTo(new[] { new SystemWait(0, WaitReason.Barrier), new SystemWait(1, WaitReason.Order) }));
    }

    [Test]
    public void IndexesTheChildrenInTheOrderTheyRunIn()
    {
        var parallel = new ParallelGroup<float>("Parallel", new OtherDeclaredSystem(_world), new DeclaredSystem(_world));
        parallel.Order<OtherDeclaredSystem>().After<DeclaredSystem>();

        var children = SystemTree.Describe(parallel).Children;

        Assert.That(children.Select(child => child.Name), Is.EqualTo(new[] { nameof(DeclaredSystem), nameof(OtherDeclaredSystem) }), "the plan is made before the children are listed");
        Assert.That(children[1].WaitsFor, Is.EqualTo(new[] { new SystemWait(0, WaitReason.Order) }));
    }

    [Test]
    public void DisabledSystemsAndNestedGroupsKeepTheirPlaceInThePlan()
    {
        var nested = new Group<float>("Nested", new DeclaredSystem(_world));
        var parallel = new ParallelGroup<float>(
            "Parallel",
            new DeclaredSystem(_world) { Enabled = false },
            nested,
            new OtherDeclaredSystem(_world),
            new DeclaredSystem(_world));

        var children = SystemTree.Describe(parallel).Children;

        Assert.That(children.Select(child => child.Enabled), Is.EqualTo(new[] { false, true, true, true }));
        Assert.That(children[1].RunsAlone, Is.True, "a group does not say what it touches");
        Assert.That(children[1].WaitsFor, Is.EqualTo(new[] { new SystemWait(0, WaitReason.Barrier) }));
        Assert.That(children[2].WaitsFor, Is.EqualTo(new[] { new SystemWait(1, WaitReason.Barrier) }));
        Assert.That(children[3].WaitsFor, Is.EqualTo(new[] { new SystemWait(1, WaitReason.Barrier) }), "the disabled system conflicts, but is behind the barrier");
        Assert.That(children[1].Children.Single().WaitsFor, Is.Empty, "the systems of a plain group have no plan");
    }

    [Test]
    public void GivesNoPlanToTheSystemsOfPlainGroups()
    {
        var root = new Group<float>("Root", new DeclaredSystem(_world), new DeclaredSystem(_world));

        var tree = SystemTree.Describe(root);

        Assert.That(tree.Flatten().SelectMany(node => node.WaitsFor), Is.Empty);
    }

    [Test]
    public void DescribesAParallelGroupInsideAParallelGroup()
    {
        var inner = new ParallelGroup<float>("Inner", new DeclaredSystem(_world), new DeclaredSystem(_world));
        var outer = new ParallelGroup<float>("Outer", new OtherDeclaredSystem(_world), inner);

        var tree = SystemTree.Describe(outer);

        Assert.That(tree.Children[1].RunsAlone, Is.True);
        Assert.That(tree.Children[1].WaitsFor, Is.EqualTo(new[] { new SystemWait(0, WaitReason.Barrier) }));
        Assert.That(tree.Children[1].Children[1].WaitsFor, Is.EqualTo(new[] { new SystemWait(0, WaitReason.Conflict) }), "indexes are among the children of the own group");
    }
}
