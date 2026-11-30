using System.Buffers;
using Arch.Core;
using Arch.Core.Extensions;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

/// <summary>
///     Checks that the data of single entities did not change: what the first version of the entity path wrote still loads, and is still what is written.
///     The constants were made with that version, from an entity with a <see cref="Transform"/> of 1.5 and -2, a <see cref="MetaData"/> named "golden" and a <see cref="Marker"/>.
/// </summary>
public class StoredEntityTests
{
    private const string BinaryEntity = "QVJDSAEAAgMAAAAgAAAAQXJjaC5QZXJzaXN0ZW5jZS5UZXN0cy5UcmFuc2Zvcm0WAAAAQXJjaC5QZXJzaXN0ZW5jZS5UZXN0cwgAAAAfAAAAQXJjaC5QZXJzaXN0ZW5jZS5UZXN0cy5NZXRhRGF0YRYAAABBcmNoLlBlcnNpc3RlbmNlLlRlc3RzCAAAAB0AAABBcmNoLlBlcnNpc3RlbmNlLlRlc3RzLk1hcmtlchYAAABBcmNoLlBlcnNpc3RlbmNlLlRlc3RzAQAAAAAAwD8AAADAgaROYW1lpmdvbGRlbgBFTkQh";

    private const string JsonEntity = "{\"format\":\"arch-entity\",\"version\":1,\"components\":[{\"type\":\"Arch.Persistence.Tests.Transform\",\"assembly\":\"Arch.Persistence.Tests\",\"size\":8},{\"type\":\"Arch.Persistence.Tests.MetaData\",\"assembly\":\"Arch.Persistence.Tests\",\"size\":8},{\"type\":\"Arch.Persistence.Tests.Marker\",\"assembly\":\"Arch.Persistence.Tests\",\"size\":1}],\"data\":[[{\"x\":1.5,\"y\":-2}],[{\"name\":\"golden\"}],[{}]]}";

    private readonly ArchBinarySerializer _binary = new();
    private readonly ArchJsonSerializer _json = new();

    private static Entity GoldenEntity(World world)
    {
        return world.Create(new Transform { X = 1.5f, Y = -2 }, new MetaData { Name = "golden" }, new Marker());
    }

    private static void AssertIsGolden(World world, Entity entity)
    {
        That(world.Get<Transform>(entity), Is.EqualTo(new Transform { X = 1.5f, Y = -2 }));
        That(world.Get<MetaData>(entity).Name, Is.EqualTo("golden"));
        That(world.Has<Marker>(entity), Is.True);
    }

    [Test]
    public void ABinaryEntityOfTheFirstVersionStillLoads()
    {
        var world = World.Create();

        var entity = _binary.Deserialize(world, Convert.FromBase64String(BinaryEntity));

        AssertIsGolden(world, entity);
    }

    [Test]
    public void AJsonEntityOfTheFirstVersionStillLoads()
    {
        var world = World.Create();

        var entity = _json.FromJson(world, JsonEntity);

        AssertIsGolden(world, entity);
    }

    [Test]
    public void AnEntityIsStillWrittenTheSame()
    {
        var world = World.Create();
        var entity = GoldenEntity(world);

        That(Convert.ToBase64String(_binary.Serialize(world, entity)), Is.EqualTo(BinaryEntity));
        That(_json.ToJson(world, entity), Is.EqualTo(JsonEntity));
    }

    [Test]
    public void AnEntityThatCanNotBeReadIsNotLeftBehind()
    {
        var world = World.Create();
        var binary = Convert.FromBase64String(BinaryEntity);

        Throws<PersistenceException>(() => _binary.Deserialize(world, binary[..^1]));
        Throws<PersistenceException>(() => _json.FromJson(world, JsonEntity.Replace("[{}]", "[{},{}]")));

        That(world.Size, Is.EqualTo(0));
    }

    [Test]
    public void EntitiesWithComponentsOfAnySizeAreSavedAndLoaded()
    {
        var world = World.Create();
        var payload = default(LargePayload);
        payload.Data[4095] = 7;
        var entity = world.Create(payload, new Velocity { Y = 3 });
        var target = World.Create();

        var restored = _binary.Deserialize(target, _binary.Serialize(world, entity));

        That(target.Get<LargePayload>(restored).Data[4095], Is.EqualTo(7));
        That(target.Get<Velocity>(restored).Y, Is.EqualTo(3));
    }
}
