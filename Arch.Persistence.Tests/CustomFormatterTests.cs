using Arch.Core;
using MessagePack;
using MessagePack.Formatters;
using Utf8Json;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

/// <summary>
///     A component that holds a reference, which can not be copied as memory: a formatter is the only way to save it.
/// </summary>
public record struct Sprite(Texture Texture, uint Color);

/// <summary>
///     The reference of a <see cref="Sprite"/>, which a formatter saves as its id.
/// </summary>
public sealed record Texture(int Id);

/// <summary>
///     A component without references, which is copied as memory unless a formatter is given for it.
/// </summary>
public record struct Packed(int A, int B);

/// <summary>
///     Saves a <see cref="Sprite"/> and a <see cref="Packed"/> in a representation of its own, and counts how often it was asked to.
/// </summary>
public sealed class CountingFormatter : IMessagePackFormatter<Sprite>, IJsonFormatter<Sprite>, IMessagePackFormatter<Packed>, IJsonFormatter<Packed>
{
    public int Sprites { get; private set; }

    public int Packs { get; private set; }

    public void Serialize(ref MessagePackWriter writer, Sprite value, MessagePackSerializerOptions options)
    {
        Sprites++;
        writer.Write(value.Texture.Id);
        writer.Write(value.Color);
    }

    public Sprite Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        Sprites++;
        return new Sprite(new Texture(reader.ReadInt32()), reader.ReadUInt32());
    }

    public void Serialize(ref JsonWriter writer, Sprite value, IJsonFormatterResolver formatterResolver)
    {
        Sprites++;
        writer.WriteBeginObject();
        writer.WritePropertyName("texture");
        writer.WriteInt32(value.Texture.Id);
        writer.WriteValueSeparator();
        writer.WritePropertyName("color");
        writer.WriteUInt32(value.Color);
        writer.WriteEndObject();
    }

    public Sprite Deserialize(ref JsonReader reader, IJsonFormatterResolver formatterResolver)
    {
        Sprites++;
        reader.ReadIsBeginObject();
        reader.ReadPropertyName();
        var texture = reader.ReadInt32();
        reader.ReadIsValueSeparator();
        reader.ReadPropertyName();
        var color = reader.ReadUInt32();
        reader.ReadIsEndObject();
        return new Sprite(new Texture(texture), color);
    }

    public void Serialize(ref MessagePackWriter writer, Packed value, MessagePackSerializerOptions options)
    {
        Packs++;
        writer.Write(((long)value.A << 32) | (uint)value.B);
    }

    Packed IMessagePackFormatter<Packed>.Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        Packs++;
        var packed = reader.ReadInt64();
        return new Packed((int)(packed >> 32), (int)packed);
    }

    public void Serialize(ref JsonWriter writer, Packed value, IJsonFormatterResolver formatterResolver)
    {
        Packs++;
        writer.WriteInt64(((long)value.A << 32) | (uint)value.B);
    }

    Packed IJsonFormatter<Packed>.Deserialize(ref JsonReader reader, IJsonFormatterResolver formatterResolver)
    {
        Packs++;
        var packed = reader.ReadInt64();
        return new Packed((int)(packed >> 32), (int)packed);
    }
}

/// <summary>
///     Checks that the formatters a user gives are used, for components that hold references and for components that do not, in both formats.
/// </summary>
public abstract class CustomFormatterTests
{
    private readonly Func<CountingFormatter, IArchSerializer> _createSerializer;

    private CountingFormatter _formatter = null!;
    private IArchSerializer _serializer = null!;

    protected CustomFormatterTests(Func<CountingFormatter, IArchSerializer> createSerializer)
    {
        _createSerializer = createSerializer;
    }

    [SetUp]
    public void SetUp()
    {
        _formatter = new CountingFormatter();
        _serializer = _createSerializer(_formatter);
    }

    private static World WorldWithOneEntity()
    {
        var world = World.Create();
        world.Create(new Sprite(new Texture(7), 0xFF00FF), new Packed(1, 2));
        return world;
    }

    [Test]
    public void AComponentThatHoldsAReferenceIsSavedByItsFormatter()
    {
        var restored = _serializer.Deserialize(_serializer.Serialize(WorldWithOneEntity()));

        var sprite = restored.Get<Sprite>(Single(restored));
        That(sprite.Texture.Id, Is.EqualTo(7));
        That(sprite.Color, Is.EqualTo(0xFF00FFu));
        That(_formatter.Sprites, Is.EqualTo(2), "written once, read once");
    }

    [Test]
    public void AComponentWithoutReferencesIsSavedByItsFormatterToo()
    {
        var restored = _serializer.Deserialize(_serializer.Serialize(WorldWithOneEntity()));

        That(restored.Get<Packed>(Single(restored)), Is.EqualTo(new Packed(1, 2)));
        That(_formatter.Packs, Is.EqualTo(2), "a formatter that was given is not skipped because the memory could be copied");
    }

    [Test]
    public void ASingleEntityIsSavedByTheFormattersToo()
    {
        var world = WorldWithOneEntity();
        var entity = Single(world);

        var target = World.Create();
        var restored = _serializer.Deserialize(target, _serializer.Serialize(world, entity));

        That(target.Get<Sprite>(restored).Texture.Id, Is.EqualTo(7));
        That(target.Get<Packed>(restored), Is.EqualTo(new Packed(1, 2)));
        That(_formatter.Sprites, Is.EqualTo(2));
        That(_formatter.Packs, Is.EqualTo(2));
    }

    private static Entity Single(World world)
    {
        var entities = new List<Entity>();
        world.Query(new QueryDescription().WithAll<Packed>(), (Entity entity) => entities.Add(entity));
        return entities.Single();
    }
}

public class BinaryCustomFormatterTests : CustomFormatterTests
{
    public BinaryCustomFormatterTests() : base(formatter => new ArchBinarySerializer(formatter))
    {
    }

    [Test]
    public void ComponentsWithoutAFormatterAreStillCopiedAsMemory()
    {
        var world = World.Create();
        world.Create(new Packed(1, 2));

        var withFormatter = new ArchBinarySerializer(new CountingFormatter()).Serialize(world);
        var without = new ArchBinarySerializer().Serialize(world);

        That(without, Is.Not.EqualTo(withFormatter), "the formatter changes what is written, so the memory was not copied");
        That(new ArchBinarySerializer().Deserialize(without).Size, Is.EqualTo(1));
    }
}

public class JsonCustomFormatterTests : CustomFormatterTests
{
    public JsonCustomFormatterTests() : base(formatter => new ArchJsonSerializer(formatter))
    {
    }
}
