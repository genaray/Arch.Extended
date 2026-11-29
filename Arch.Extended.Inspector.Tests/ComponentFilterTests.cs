using Arch.Core;
using NUnit.Framework;
using static Arch.Extended.Inspector.Tests.SnapshotFactory;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class ComponentFilterTests
{
    private ArchetypeSnapshot _positionVelocity = null!;
    private ArchetypeSnapshot _positionOnly = null!;

    [SetUp]
    public void SetUp()
    {
        var position = Component(typeof(Position), 8);
        var velocity = Component(typeof(Velocity), 8);

        _positionVelocity = Archetype(new[] { position, velocity }, 1, 1);
        _positionOnly = Archetype(new[] { position }, 1, 1);
    }

    [Test]
    public void EmptyFilterMatchesEverything()
    {
        var filter = new ComponentFilter();

        Assert.That(filter.Matches(_positionVelocity), Is.True);
        Assert.That(filter.Matches(_positionOnly), Is.True);
    }

    [Test]
    public void AllRequiresEveryComponent()
    {
        var filter = new ComponentFilter(all: new[] { typeof(Position), typeof(Velocity) });

        Assert.That(filter.Matches(_positionVelocity), Is.True);
        Assert.That(filter.Matches(_positionOnly), Is.False);
    }

    [Test]
    public void AnyRequiresOneComponent()
    {
        var filter = new ComponentFilter(any: new[] { typeof(Velocity), typeof(Tag) });

        Assert.That(filter.Matches(_positionVelocity), Is.True);
        Assert.That(filter.Matches(_positionOnly), Is.False);
    }

    [Test]
    public void NoneRejectsArchetypesWithTheComponent()
    {
        var filter = new ComponentFilter(none: new[] { typeof(Velocity) });

        Assert.That(filter.Matches(_positionVelocity), Is.False);
        Assert.That(filter.Matches(_positionOnly), Is.True);
    }

    [Test]
    public void ExclusiveRequiresTheExactComponents()
    {
        var filter = new ComponentFilter(exclusive: new[] { typeof(Position) });

        Assert.That(filter.Matches(_positionOnly), Is.True);
        Assert.That(filter.Matches(_positionVelocity), Is.False);
    }

    [Test]
    public void CanBeCreatedFromAQueryDescription()
    {
        var query = new QueryDescription().WithAll<Position>().WithNone<Velocity>();

        var filter = ComponentFilter.From(in query);

        Assert.That(filter.All, Is.EqualTo(new[] { typeof(Position) }));
        Assert.That(filter.None, Is.EqualTo(new[] { typeof(Velocity) }));
        Assert.That(filter.Any, Is.Empty);
        Assert.That(filter.Exclusive, Is.Empty);
        Assert.That(filter.Matches(_positionOnly), Is.True);
        Assert.That(filter.Matches(_positionVelocity), Is.False);
    }
}
