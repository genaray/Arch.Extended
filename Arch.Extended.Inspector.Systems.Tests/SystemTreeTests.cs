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
    public void OnlyExclusiveMembersOfAParallelGroupBlockParallelism()
    {
        var nested = new Group<float>("Nested", new DeclaredSystem(_world));
        var parallel = new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new UndeclaredSystem(_world), nested);
        var sequential = new Group<float>("Sequential", new UndeclaredSystem(_world));

        var tree = SystemTree.Describe(new Group<float>("Root", parallel, sequential));

        var blocking = tree.Flatten().Where(node => node.BlocksParallelism).Select(node => node.Name).ToArray();

        Assert.That(blocking, Is.EquivalentTo(new[] { nameof(UndeclaredSystem), "Nested" }));
        Assert.That(tree.Children[1].Children.Single().BlocksParallelism, Is.False, "systems of a regular group run one after another anyway");
    }

    [Test]
    public void ReflectsDisabledSystems()
    {
        var disabled = new DeclaredSystem(_world) { Enabled = false };

        var tree = SystemTree.Describe(new Group<float>("Root", disabled, new OtherDeclaredSystem(_world)));

        Assert.That(tree.Children.Select(child => child.Enabled), Is.EqualTo(new[] { false, true }));
    }
}
