using Arch.Core;
using Arch.Extended.Inspector.Entities;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class ValueFilterTests
{
    private static readonly string PositionName = typeof(Position).FullName!;
    private static readonly string NamedName = typeof(Named).FullName!;
    private static readonly string RichName = typeof(Rich).FullName!;

    private World _world = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
        for (var index = 0; index < 10; index++)
        {
            _world.Create(new Position { X = index, Y = -index }, new Velocity());
        }

        _world.Create(new Position { X = 5, Y = 5 });
        _world.Create(new Named { Name = "Hero" });
        _world.Create(new Named { Name = "Goblin" });
        _world.Create(new Named { Name = null! });
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    private EntityPage Find(params ValueFilter[] filters)
    {
        return EntityBrowser.Page(_world, new EntityQuery(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), 0, 100, filters));
    }

    private static ValueFilter Position_(string path, string op, string value)
    {
        return new ValueFilter(PositionName, path, op, value);
    }

    [TestCase(">", "6", 3)]
    [TestCase(">=", "6", 4)]
    [TestCase("<", "2", 2)]
    [TestCase("<=", "2", 3)]
    [TestCase("==", "5", 2)]
    [TestCase("!=", "5", 9)]
    public void ComparesNumbers(string op, string value, int expected)
    {
        Assert.That(Find(Position_("X", op, value)).Total, Is.EqualTo(expected));
    }

    [Test]
    public void ReadsDecimalPointsTheSameInEveryCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try
        {
            Assert.That(Find(Position_("X", ">", "8.5")).Total, Is.EqualTo(1));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Test]
    public void RequiresAllFiltersAndKeepsAcrossArchetypes()
    {
        var page = Find(Position_("X", ">=", "5"), Position_("Y", ">", "0"));

        Assert.That(page.Total, Is.EqualTo(1));
        Assert.That(page.Items.Single().Archetype, Is.EqualTo("Position"));
        Assert.That(page.ArchetypeCount, Is.EqualTo(1));
    }

    [Test]
    public void TheComponentOfAFilterCountsAsRequired()
    {
        Assert.That(Find(new ValueFilter(NamedName, "Name", "contains", "o")).Items.Select(item => item.Archetype), Is.All.EqualTo("Named"));
    }

    [Test]
    public void ComparesTextsAndTreatsNullAsEmpty()
    {
        Assert.That(Find(new ValueFilter(NamedName, "Name", "contains", "GOB")).Total, Is.EqualTo(1), "contains ignores case");
        Assert.That(Find(new ValueFilter(NamedName, "Name", "==", "Hero")).Total, Is.EqualTo(1));
        Assert.That(Find(new ValueFilter(NamedName, "Name", "==", "hero")).Total, Is.Zero, "== is exact");
        Assert.That(Find(new ValueFilter(NamedName, "Name", "==", "")).Total, Is.EqualTo(1), "null is the empty text");
        Assert.That(Find(new ValueFilter(NamedName, "Name", "!=", "Hero")).Total, Is.EqualTo(2));
    }

    [Test]
    public void ComparesBooleansEnumsAndNestedFields()
    {
        _world.Create(new Rich { Flag = true, Mode = Mode.Run, Where = new Position { X = 7 } });
        _world.Create(new Rich { Flag = false, Mode = Mode.Idle, Where = new Position { X = 1 } });

        Assert.That(Find(new ValueFilter(RichName, "Flag", "==", "true")).Total, Is.EqualTo(1));
        Assert.That(Find(new ValueFilter(RichName, "Flag", "!=", "true")).Total, Is.EqualTo(1));
        Assert.That(Find(new ValueFilter(RichName, "Mode", "==", "run")).Total, Is.EqualTo(1), "enum names ignore case");
        Assert.That(Find(new ValueFilter(RichName, "Mode", "==", "0")).Total, Is.EqualTo(1), "enums can be given as numbers");
        Assert.That(Find(new ValueFilter(RichName, "Where.X", ">", "3")).Total, Is.EqualTo(1));
    }

    [Test]
    public void FindsThePropertiesOfStructsByTheirName()
    {
        _world.Create(new WithProperty { Health = 3 });
        _world.Create(new WithProperty { Health = 30 });

        Assert.That(Find(new ValueFilter(typeof(WithProperty).FullName!, "Health", ">", "10")).Total, Is.EqualTo(1));
    }

    [Test]
    public void PagesThroughTheMatchesWithoutGapsOrDuplicates()
    {
        var seen = new List<(int, int)>();
        for (var skip = 0; skip < 20; skip += 3)
        {
            var page = EntityBrowser.Page(_world, new EntityQuery(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), skip, 3, new[] { Position_("X", ">=", "0") }));
            Assert.That(page.Total, Is.EqualTo(11));
            seen.AddRange(page.Items.Select(item => (item.Id, item.Version)));
        }

        Assert.That(seen, Has.Count.EqualTo(11));
        Assert.That(seen, Is.Unique);
    }

    [Test]
    public void SaysWhereTheEntitiesAreStored()
    {
        var item = Find(Position_("X", "==", "9")).Items.Single();

        Assert.That(item.Chunk, Is.Zero);
        Assert.That(item.Slot, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void SaysWhatIsWrongWithAFilter()
    {
        _world.Create(new Rich());
        Assert.That(() => Find(Position_("Z", ">", "1")), Throws.TypeOf<ValueFilterException>().With.Message.Contains("no field 'Z'"));
        Assert.That(() => Find(Position_("X", ">", "many")), Throws.TypeOf<ValueFilterException>().With.Message.Contains("not a number"));
        Assert.That(() => Find(Position_("X", "contains", "1")), Throws.TypeOf<ValueFilterException>().With.Message.Contains("Use"));
        Assert.That(() => Find(new ValueFilter(RichName, "Flag", "==", "maybe")), Throws.TypeOf<ValueFilterException>().With.Message.Contains("true or false"));
        Assert.That(() => Find(new ValueFilter(RichName, "Mode", "==", "Sleep")), Throws.TypeOf<ValueFilterException>().With.Message.Contains("Idle, Run"));
        Assert.That(() => Find(new ValueFilter(RichName, "Where", "==", "1")), Throws.TypeOf<ValueFilterException>().With.Message.Contains("can not be compared"));
    }

    [Test]
    public void ReportsThatItStoppedLookingInAHugeWorld()
    {
        using var huge = World.Create();
        for (var index = 0; index < EntityQuery.MaxScanned + 10; index++)
        {
            huge.Create(new Position { X = 1 });
        }

        var page = EntityBrowser.Page(huge, new EntityQuery(Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), 0, 10, new[] { Position_("X", "==", "1") }));

        Assert.That(page.Truncated, Is.True);
        Assert.That(page.Total, Is.EqualTo(EntityQuery.MaxScanned));
        Assert.That(Find(Position_("X", "==", "1")).Truncated, Is.False);
    }

    [Test]
    public void ListsTheFieldsAFilterCanUse()
    {
        _world.Create(new Rich());

        var fields = EntityBrowser.FieldsOf(_world, RichName)!;

        Assert.That(fields.Select(field => field.Path), Is.EquivalentTo(new[] { "Count", "Speed", "Flag", "Label", "Mode", "Where.X", "Where.Y", "Precise" }));
        Assert.That(fields.Single(field => field.Path == "Mode").Kind, Is.EqualTo(ValueKind.Enum));
        Assert.That(fields.Single(field => field.Path == "Label").Kind, Is.EqualTo(ValueKind.Text));
        Assert.That(fields.Single(field => field.Path == "Where.X").Type, Is.EqualTo("float"));
        Assert.That(EntityBrowser.FieldsOf(_world, "Nope"), Is.Null);
    }

    [Test]
    public void InspectsEntitiesOfAWorldThatWasRestoredFromAFile()
    {
        // Older versions of Arch.Persistence left the entity table with a version of zero, so World.IsAlive said no to every restored entity.
        var entity = _world.Create(new Position { X = 3 });
        Unsafe.AsRef(in _world.GetEntityData(entity).Version) = 0;
        Assert.That(_world.IsAlive(entity), Is.False, "this is what the restored world looks like");

        var details = EntityBrowser.Inspect(_world, entity.Id, entity.Version);

        Assert.That(details, Is.Not.Null);
        Assert.That(details!.Components.Single().Value.Text, Is.EqualTo("{ X: 3, Y: 0 }"));
    }

    [Test]
    public void DescribesWhereAnEntityIsStored()
    {
        var entity = _world.Create(new Position(), new Velocity());

        var storage = EntityBrowser.Inspect(_world, entity.Id, entity.Version)!.Storage;

        Assert.That(storage.ArchetypeEntities, Is.EqualTo(11));
        Assert.That(storage.ChunkCount, Is.EqualTo(1));
        Assert.That(storage.Chunk, Is.Zero);
        Assert.That(storage.Slot, Is.EqualTo(10));
        Assert.That(storage.ChunkEntities, Is.EqualTo(11));
        Assert.That(storage.ChunkCapacity, Is.GreaterThanOrEqualTo(11));
        Assert.That(storage.BytesPerEntity, Is.EqualTo(Unsafe.SizeOf<Entity>() + 8 + 8), "the handle, Position and Velocity");
        Assert.That(storage.ChunkSizeBytes, Is.GreaterThan(0));
    }
}
