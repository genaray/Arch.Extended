using Arch.Core;
using Arch.Extended.Inspector.Entities;
using Arch.Extended.Inspector.Monitoring;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

public enum Mode
{
    Idle,
    Run
}

public struct Rich
{
    public int Count;
    public float Speed;
    public bool Flag;
    public string? Label;
    public Mode Mode;
    public Position Where;
    public int[] Items;
    public List<string> Names;
    public object? Owner;
    public double Precise;
    public char Letter;
}

public struct WithProperty
{
    public int Health { get; set; }
}

public struct Level5
{
    public int Value;
}

public struct Level4
{
    public Level5 Next;
}

public struct Level3
{
    public Level4 Next;
}

public struct Level2
{
    public Level3 Next;
}

public struct Level1
{
    public Level2 Next;
}

public struct Level0
{
    public Level1 Next;
}

public struct TooDeep
{
    public Level0 Start;
}

[TestFixture]
internal sealed class ObjectInspectorTests
{
    private static InspectedValue Child(InspectedValue value, string name)
    {
        return value.Children!.Single(child => child.Name == name);
    }

    private static InspectedValue InspectRich(Rich rich)
    {
        return ObjectInspector.Inspect("Rich", rich);
    }

    [Test]
    public void ShowsPrimitivesTheWayADeveloperWritesThem()
    {
        var value = InspectRich(new Rich { Count = 42, Speed = 0.1f, Flag = true, Precise = 1.0 / 3, Letter = 'x' });

        Assert.That(Child(value, "Count"), Is.EqualTo(new InspectedValue("Count", "int", ValueKind.Number, "42")));
        Assert.That(Child(value, "Speed").Text, Is.EqualTo("0.1"));
        Assert.That(Child(value, "Speed").Type, Is.EqualTo("float"));
        Assert.That(Child(value, "Precise").Text, Is.EqualTo("0.3333333333333333"));
        Assert.That(Child(value, "Flag"), Is.EqualTo(new InspectedValue("Flag", "bool", ValueKind.Boolean, "true")));
        Assert.That(Child(value, "Letter").Text, Is.EqualTo("'x'"));
    }

    [Test]
    public void ShowsEnumsWithTheirName()
    {
        var value = InspectRich(new Rich { Mode = Mode.Run });

        Assert.That(Child(value, "Mode"), Is.EqualTo(new InspectedValue("Mode", "Mode", ValueKind.Enum, "Run (1)")));
    }

    [Test]
    public void ShowsNullAndTextsAndCutsLongOnes()
    {
        var value = InspectRich(new Rich { Label = new string('a', 300) });
        var empty = InspectRich(new Rich());

        Assert.That(Child(empty, "Label"), Is.EqualTo(new InspectedValue("Label", "string", ValueKind.Null, "null")), "a null keeps the type its field was declared with");
        Assert.That(Child(value, "Label").Text, Has.Length.EqualTo(ObjectInspector.MaxTextLength + 1));
        Assert.That(Child(value, "Label").Text, Does.EndWith("…"));
        Assert.That(Child(value, "Label").Truncated, Is.True);
    }

    [Test]
    public void NamesTheTypeOfAnEmptyReference()
    {
        var value = InspectRich(new Rich { Items = null!, Owner = null });

        Assert.That(Child(value, "Items"), Is.EqualTo(new InspectedValue("Items", "int[]", ValueKind.Null, "null")));
        Assert.That(Child(value, "Names").Type, Is.EqualTo("List<string>"));
        Assert.That(Child(value, "Owner").Type, Is.EqualTo("object"));
    }

    [Test]
    public void OpensNestedStructsAndSummarizesThemInOneLine()
    {
        var value = InspectRich(new Rich { Where = new Position { X = 1, Y = 2 } });

        var where = Child(value, "Where");

        Assert.That(where.Kind, Is.EqualTo(ValueKind.Struct));
        Assert.That(where.Text, Is.EqualTo("{ X: 1, Y: 2 }"));
        Assert.That(where.Children!.Select(child => child.Name), Is.EqualTo(new[] { "X", "Y" }));
    }

    [Test]
    public void ReadsPropertiesWithoutTheirBackingFieldNames()
    {
        var value = ObjectInspector.Inspect("WithProperty", new WithProperty { Health = 7 });

        Assert.That(value.Children!.Select(child => child.Name), Is.EqualTo(new[] { "Health" }));
        Assert.That(value.Children![0].Text, Is.EqualTo("7"));
    }

    [Test]
    public void NamesReferencesButNeverLooksIntoThem()
    {
        var value = InspectRich(new Rich { Owner = new List<int> { 1, 2, 3 } });

        var owner = Child(value, "Owner");

        Assert.That(owner.Kind, Is.EqualTo(ValueKind.Collection), "a list is shown, it is a collection of values");
        var reference = InspectRich(new Rich { Owner = new Random() });
        Assert.That(Child(reference, "Owner"), Is.EqualTo(new InspectedValue("Owner", "Random", ValueKind.Reference, "Random")));
        Assert.That(Child(reference, "Owner").Children, Is.Null);
    }

    [Test]
    public void ListsTheItemsOfArraysAndListsAndLimitsThem()
    {
        var value = InspectRich(new Rich { Items = new[] { 10, 20, 30 }, Names = Enumerable.Range(0, 40).Select(index => $"n{index}").ToList() });

        var items = Child(value, "Items");
        var names = Child(value, "Names");

        Assert.That(items.Type, Is.EqualTo("int[]"));
        Assert.That(items.Text, Is.EqualTo("3 items"));
        Assert.That(items.Children!.Select(child => child.Text), Is.EqualTo(new[] { "10", "20", "30" }));
        Assert.That(items.Children!.Select(child => child.Name), Is.EqualTo(new[] { "[0]", "[1]", "[2]" }));
        Assert.That(items.Truncated, Is.False);
        Assert.That(names.Type, Is.EqualTo("List<string>"));
        Assert.That(names.Text, Is.EqualTo("40 items"));
        Assert.That(names.Children, Has.Count.EqualTo(ObjectInspector.MaxItems));
        Assert.That(names.Truncated, Is.True);
    }

    [Test]
    public void StopsOpeningStructsAtTheDepthLimit()
    {
        var value = ObjectInspector.Inspect("TooDeep", new TooDeep());

        var current = value;
        var depth = 0;
        while (current.Children is { Count: > 0 } && current.Kind == ValueKind.Struct)
        {
            current = current.Children[0];
            depth++;
        }

        Assert.That(depth, Is.LessThanOrEqualTo(ObjectInspector.MaxDepth));
        Assert.That(current.Truncated, Is.True);
        Assert.That(current.Text, Is.EqualTo("…"));
    }

    [TestCase(typeof(int), "int")]
    [TestCase(typeof(string), "string")]
    [TestCase(typeof(float[]), "float[]")]
    [TestCase(typeof(List<int>), "List<int>")]
    [TestCase(typeof(Dictionary<string, List<float>>), "Dictionary<string, List<float>>")]
    [TestCase(typeof(Position), "Position")]
    public void WritesTypesTheWayTheyAreWrittenInCode(Type type, string expected)
    {
        Assert.That(ObjectInspector.FriendlyName(type), Is.EqualTo(expected));
    }
}

[TestFixture]
internal sealed class EntityBrowserTests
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

    private static readonly string PositionName = typeof(Position).FullName!;
    private static readonly string VelocityName = typeof(Velocity).FullName!;
    private static readonly string NamedName = typeof(Named).FullName!;

    private void Populate()
    {
        for (var index = 0; index < 5; index++)
        {
            _world.Create(new Position { X = index }, new Velocity());
        }

        for (var index = 0; index < 3; index++)
        {
            _world.Create(new Position { X = 100 + index });
        }

        _world.Create(new Named { Name = "alone" });
    }

    private static EntityQuery Query(string[]? with = null, string[]? any = null, string[]? without = null, int skip = 0, int take = 100)
    {
        return new EntityQuery(with ?? Array.Empty<string>(), any ?? Array.Empty<string>(), without ?? Array.Empty<string>(), skip, take);
    }

    [Test]
    public void ListsEveryEntityWithItsArchetype()
    {
        Populate();

        var page = EntityBrowser.Page(_world, EntityQuery.All);

        Assert.That(page.Total, Is.EqualTo(9));
        Assert.That(page.ArchetypeCount, Is.EqualTo(3));
        Assert.That(page.Items, Has.Count.EqualTo(9));
        Assert.That(page.Items.Select(item => item.Archetype).Distinct(), Is.EquivalentTo(new[] { "Position + Velocity", "Position", "Named" }));
        Assert.That(page.Items.Select(item => (item.Id, item.Version)), Is.Unique);
    }

    [Test]
    public void FiltersByComponents()
    {
        Populate();

        Assert.That(EntityBrowser.Page(_world, Query(with: new[] { PositionName })).Total, Is.EqualTo(8));
        Assert.That(EntityBrowser.Page(_world, Query(with: new[] { PositionName, VelocityName })).Total, Is.EqualTo(5));
        Assert.That(EntityBrowser.Page(_world, Query(with: new[] { PositionName }, without: new[] { VelocityName })).Total, Is.EqualTo(3));
        Assert.That(EntityBrowser.Page(_world, Query(any: new[] { VelocityName, NamedName })).Total, Is.EqualTo(6));
        Assert.That(EntityBrowser.Page(_world, Query(with: new[] { "No.Such.Component" })).Total, Is.Zero);
    }

    [Test]
    public void PagesThroughAllEntitiesWithoutGapsOrDuplicates()
    {
        for (var index = 0; index < 3000; index++)
        {
            _world.Create(new Position(), new Velocity());
        }

        var everything = EntityBrowser.Page(_world, Query(take: EntityQuery.MaxTake)).Items.ToList();
        for (var skip = EntityQuery.MaxTake; skip < 3000; skip += EntityQuery.MaxTake)
        {
            everything.AddRange(EntityBrowser.Page(_world, Query(skip: skip, take: EntityQuery.MaxTake)).Items);
        }

        var crossingChunks = EntityBrowser.Page(_world, Query(skip: 1000, take: 7)).Items;

        Assert.That(everything, Has.Count.EqualTo(3000));
        Assert.That(everything.Select(item => item.Id), Is.Unique);
        Assert.That(crossingChunks, Is.EqualTo(everything.Skip(1000).Take(7)));
    }

    [Test]
    public void SkipsAcrossArchetypes()
    {
        Populate();

        var all = EntityBrowser.Page(_world, EntityQuery.All).Items;
        var page = EntityBrowser.Page(_world, Query(skip: 4, take: 3));

        Assert.That(page.Total, Is.EqualTo(9), "the total does not depend on the page");
        Assert.That(page.Skip, Is.EqualTo(4));
        Assert.That(page.Items, Is.EqualTo(all.Skip(4).Take(3)));
    }

    [Test]
    public void ReturnsNoItemsBeyondTheEnd()
    {
        Populate();

        var page = EntityBrowser.Page(_world, Query(skip: 100));

        Assert.That(page.Items, Is.Empty);
        Assert.That(page.Total, Is.EqualTo(9));
    }

    [Test]
    public void LimitsThePageSize()
    {
        for (var index = 0; index < EntityQuery.MaxTake + 50; index++)
        {
            _world.Create(new Position());
        }

        Assert.That(EntityBrowser.Page(_world, Query(take: 100000)).Items, Has.Count.EqualTo(EntityQuery.MaxTake));
        Assert.That(EntityBrowser.Page(_world, Query(take: -5)).Items, Is.Empty);
        Assert.That(EntityBrowser.Page(_world, Query(skip: -5, take: 3)).Items, Has.Count.EqualTo(3));
    }

    [Test]
    public void IgnoresArchetypesWithoutEntities()
    {
        var entity = _world.Create(new Named { Name = "gone" });
        _world.Destroy(entity);

        var page = EntityBrowser.Page(_world, EntityQuery.All);

        Assert.That(page.Total, Is.Zero);
        Assert.That(page.ArchetypeCount, Is.Zero);
    }

    [Test]
    public void InspectsTheComponentsOfAnEntity()
    {
        var entity = _world.Create(new Position { X = 1, Y = 2 }, new Named { Name = "hero" });

        var details = EntityBrowser.Inspect(_world, entity.Id, entity.Version)!;

        Assert.That(details.Id, Is.EqualTo(entity.Id));
        Assert.That(details.WorldId, Is.EqualTo(_world.Id));
        Assert.That(details.Archetype, Is.EqualTo("Position + Named"));
        Assert.That(details.Components.Select(component => component.Name), Is.EquivalentTo(new[] { nameof(Position), nameof(Named) }));

        var position = details.Components.Single(component => component.Name == nameof(Position));
        Assert.That(position.FullName, Is.EqualTo(typeof(Position).FullName));
        Assert.That(position.ByteSize, Is.EqualTo(8));
        Assert.That(position.Value.Text, Is.EqualTo("{ X: 1, Y: 2 }"));
        Assert.That(details.Components.Single(component => component.Name == nameof(Named)).Value.Children!.Single().Text, Is.EqualTo("hero"));
    }

    [Test]
    public void KnowsWhenAnEntityIsGone()
    {
        var entity = _world.Create(new Position());
        _world.Destroy(entity);

        Assert.That(EntityBrowser.Inspect(_world, entity.Id, entity.Version), Is.Null);
    }

    [Test]
    public void NeverShowsAnotherEntityThatReusedTheId()
    {
        var old = _world.Create(new Position { X = 1 });
        _world.Destroy(old);
        var reused = _world.Create(new Position { X = 2 });

        Assert.That(reused.Id, Is.EqualTo(old.Id), "Arch reuses ids");
        Assert.That(EntityBrowser.Inspect(_world, old.Id, old.Version), Is.Null);
        Assert.That(EntityBrowser.Inspect(_world, reused.Id, reused.Version)!.Components.Single().Value.Text, Is.EqualTo("{ X: 2, Y: 0 }"));
    }

    [Test]
    public void KnowsWhenAnEntityNeverExisted()
    {
        _world.Create(new Position());

        Assert.That(EntityBrowser.Inspect(_world, 123456, 1), Is.Null);
        Assert.That(EntityBrowser.Inspect(_world, -1, 1), Is.Null);
    }

    [Test]
    public void ShowsTheValuesOfEntitiesItListed()
    {
        Populate();

        var item = EntityBrowser.Page(_world, Query(with: new[] { NamedName })).Items.Single();
        var details = EntityBrowser.Inspect(_world, item.Id, item.Version)!;

        Assert.That(details.Components.Single().Value.Children!.Single().Text, Is.EqualTo("alone"));
    }
}

[TestFixture]
internal sealed class GameThreadQueueTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Test]
    public async Task RunsWorkOnTheThreadThatDrains()
    {
        var queue = new GameThreadQueue();
        var gameThread = 0;
        var worker = queue.RunAsync(() => Environment.CurrentManagedThreadId, Patience);

        gameThread = Environment.CurrentManagedThreadId;
        queue.Drain();

        Assert.That(await worker, Is.EqualTo(gameThread));
    }

    [Test]
    public async Task DoesNotRunWorkBeforeItIsDrained()
    {
        var queue = new GameThreadQueue();
        var ran = false;

        var pending = queue.RunAsync(() => ran = true, Patience);
        await Task.Delay(50);
        Assert.That(ran, Is.False);
        Assert.That(pending.IsCompleted, Is.False);

        queue.Drain();
        await pending;
        Assert.That(ran, Is.True);
    }

    [Test]
    public void PassesOnExceptions()
    {
        var queue = new GameThreadQueue();
        var pending = queue.RunAsync<int>(() => throw new InvalidOperationException("boom"), Patience);

        queue.Drain();

        Assert.ThrowsAsync<InvalidOperationException>(async () => await pending);
    }

    [Test]
    public void GivesUpIfTheGameDoesNotAnswer()
    {
        var queue = new GameThreadQueue();

        Assert.ThrowsAsync<TimeoutException>(async () => await queue.RunAsync(() => 1, TimeSpan.FromMilliseconds(50)));
    }

    [Test]
    public async Task DoesNotRunWorkOfARequestThatGaveUp()
    {
        var queue = new GameThreadQueue();
        var ran = false;
        try
        {
            await queue.RunAsync(() => ran = true, TimeSpan.FromMilliseconds(30));
        }
        catch (TimeoutException)
        {
        }

        queue.Drain();

        Assert.That(ran, Is.False);
    }

    [Test]
    public async Task RunsOnlyAsMuchWorkAsAllowedPerDrain()
    {
        var queue = new GameThreadQueue();
        var pending = Enumerable.Range(0, 10).Select(index => queue.RunAsync(() => index, Patience)).ToArray();

        Assert.That(queue.Drain(maxItems: 4), Is.EqualTo(4));
        Assert.That(queue.Drain(maxItems: 100), Is.EqualTo(6));
        Assert.That(await Task.WhenAll(pending), Is.EqualTo(Enumerable.Range(0, 10)));
        Assert.That(queue.Drain(), Is.Zero);
    }

    [Test]
    public async Task ServesManyThreadsAtOnce()
    {
        var queue = new GameThreadQueue();
        using var stop = new CancellationTokenSource();
        var game = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                queue.Drain();
                Thread.Sleep(1);
            }
        });

        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(index => Task.Run(() => queue.RunAsync(() => index * 2, Patience))));
        stop.Cancel();
        await game;

        Assert.That(results, Is.EqualTo(Enumerable.Range(0, 50).Select(index => index * 2)));
    }
}
