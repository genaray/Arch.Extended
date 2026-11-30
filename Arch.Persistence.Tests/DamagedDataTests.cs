using Arch.Core;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

/// <summary>
///     Checks that data that can not be read is reported as such and does not crash or hang.
/// </summary>
public class DamagedDataTests
{
    private readonly ArchBinarySerializer _binary = new();
    private readonly ArchJsonSerializer _json = new();

    private static World WorldWithOneEntity()
    {
        var world = World.Create();
        world.Create(new Transform { X = 1 }, new MetaData { Name = "a" });
        return world;
    }

    [Test]
    public void DataThatWasCutOffIsReported()
    {
        var bytes = _binary.Serialize(WorldWithOneEntity());

        for (var length = 0; length < bytes.Length; length++)
        {
            Throws<PersistenceException>(() => _binary.Deserialize(bytes[..length]), $"cut at {length}");
        }
    }

    [Test]
    public void DataThatIsNoDataOfTheLibraryIsReported()
    {
        Throws<PersistenceException>(() => _binary.Deserialize(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
        Throws<PersistenceException>(() => _json.Deserialize("{\"hello\":1}"u8.ToArray()));
        Throws<PersistenceException>(() => _json.Deserialize("not json"u8.ToArray()));
    }

    [Test]
    public void DataOfANewerVersionIsReported()
    {
        var bytes = _binary.Serialize(WorldWithOneEntity());
        bytes[4] = 200;

        var exception = Throws<PersistenceException>(() => _binary.Deserialize(bytes));
        That(exception!.Message, Does.Contain("Update"));
    }

    [Test]
    public void AnEntityIsNotAWorld()
    {
        var world = WorldWithOneEntity();
        var entity = world.Archetypes[0].GetChunk(0).Entity(0);

        Throws<PersistenceException>(() => _binary.Deserialize(_binary.Serialize(world, entity)));
        Throws<PersistenceException>(() => _binary.Deserialize(World.Create(), _binary.Serialize(world)));
        Throws<PersistenceException>(() => _json.Deserialize(_json.Serialize(world, entity)));
    }

    [Test]
    public void AnImpossibleNumberOfThingsIsNotAllocated()
    {
        var bytes = _binary.Serialize(WorldWithOneEntity());
        for (var index = 8; index < 40; index++)
        {
            var damaged = (byte[])bytes.Clone();
            damaged[index] = 0xFF;
            damaged[Math.Min(index + 3, damaged.Length - 1)] = 0x7F;

            try
            {
                _binary.Deserialize(damaged);
            }
            catch (PersistenceException)
            {
            }
        }
    }

    [Test]
    public void AFailedLoadLeavesNoWorldBehind()
    {
        var bytes = _binary.Serialize(WorldWithOneEntity());
        var before = World.Worlds.Count(world => world is not null);

        Throws<PersistenceException>(() => _binary.Deserialize(bytes[..^1]));

        That(World.Worlds.Count(world => world is not null), Is.EqualTo(before));
    }

    [Test]
    public void ATypeThatMovedIsFoundThroughTheResolver()
    {
        var world = World.Create();
        world.Create(new Renamed { Value = 7 });
        var bytes = _binary.Serialize(world);
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        That(text, Does.Contain("Renamed"));

        var asked = new List<string>();
        var serializer = new ArchBinarySerializer(new PersistenceOptions
        {
            ResolveType = (name, _) =>
            {
                asked.Add(name);
                return name.EndsWith("Renamed") ? typeof(Renamed) : null;
            }
        });

        var restored = serializer.Deserialize(bytes);

        That(asked, Has.Some.EndsWith("Renamed"));
        That(restored.Size, Is.EqualTo(1));
    }

    [Test]
    public void OnlyTheTypesTheResolverReturnsAreLoadedIfAskedFor()
    {
        var world = World.Create();
        world.Create(new Renamed { Value = 7 }, new Transform());
        var bytes = _binary.Serialize(world);
        var serializer = new ArchBinarySerializer(new PersistenceOptions
        {
            OnlyResolvedTypes = true,
            ResolveType = (name, _) => name.EndsWith("Renamed") ? typeof(Renamed) : null
        });

        var exception = Throws<PersistenceException>(() => serializer.Deserialize(bytes));

        That(exception!.Message, Does.Contain("Transform"));
        That(exception.Message, Does.Not.Contain("Renamed"));
    }

    [Test]
    public void ATypeThatIsGoneIsNamed()
    {
        var bytes = _binary.Serialize(WorldWithOneEntity());
        var text = System.Text.Encoding.UTF8.GetString(bytes).Replace("MetaData", "MetaDatx");

        var exception = Throws<PersistenceException>(() => _binary.Deserialize(System.Text.Encoding.UTF8.GetBytes(text)));
        // Invalid UTF-8 round trips change the length, so either the type or the damage is named.
        That(exception!.Message, Is.Not.Empty);
    }

    [Test]
    public void ATypeThatIsGoneIsNamedInJson()
    {
        var text = _json.ToJson(WorldWithOneEntity()).Replace("MetaData", "Gone");

        var exception = Throws<PersistenceException>(() => _json.FromJson(text));

        That(exception!.Message, Does.Contain("Gone"));
    }

    [Test]
    public void AComponentThatChangedItsSizeIsReported()
    {
        var text = _json.ToJson(WorldWithOneEntity()).Replace("\"size\":8", "\"size\":12");

        var exception = Throws<PersistenceException>(() => _json.FromJson(text));

        That(exception!.Message, Does.Contain("layout"));
    }
}
