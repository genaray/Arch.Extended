using Arch.Core;
using Arch.Core.Extensions;
using MessagePack;
using MessagePack.Formatters;
using Utf8Json;
using static NUnit.Framework.Assert;

namespace Arch.Persistence.Tests;

public record struct Route(int Index);

public sealed class RouteStore
{
    public List<Target[]> Stops { get; } = new();

    public Route Add(params Target[] stops)
    {
        Stops.Add(stops);
        return new Route(Stops.Count - 1);
    }
}

public sealed class RouteFormatter(RouteStore store) : IMessagePackFormatter<Route>, IJsonFormatter<Route>
{
    public void Serialize(ref MessagePackWriter writer, Route value, MessagePackSerializerOptions options)
    {
        options.Resolver.GetFormatterWithVerify<Target[]>().Serialize(ref writer, store.Stops[value.Index], options);
    }

    public Route Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        return store.Add(options.Resolver.GetFormatterWithVerify<Target[]>().Deserialize(ref reader, options));
    }

    public void Serialize(ref JsonWriter writer, Route value, IJsonFormatterResolver formatterResolver)
    {
        formatterResolver.GetFormatterWithVerify<Target[]>()
            .Serialize(ref writer, store.Stops[value.Index], formatterResolver);
    }

    public Route Deserialize(ref JsonReader reader, IJsonFormatterResolver formatterResolver)
    {
        var array = formatterResolver.GetFormatterWithVerify<Target[]>().Deserialize(ref reader, formatterResolver);
        return store.Add(array);
    }
}

/// <summary>
///     Checks that entities read by a custom formatter point to the restored world.
/// </summary>
public abstract class FormatterEntityReferenceTests(Func<RouteFormatter, IArchSerializer> createSerializer)
{
    [Test]
    public void EntitiesPointingAtEntitiesFromAFormatterStillPointAtThem()
    {
        var world = World.Create();
        var target = world.Create(new Transform { X = 1 });
        var saved = new RouteStore();
        world.Create(saved.Add(new Target { Entity = target }));

        var loaded = new RouteStore();
        var bytes = createSerializer(new RouteFormatter(saved)).Serialize(world);
        var restored = createSerializer(new RouteFormatter(loaded)).Deserialize(bytes);
        world.Set(target, new Transform { X = 2 });

        var pointedAt = loaded.Stops.Single().Single().Entity;
        That(pointedAt.WorldId, Is.EqualTo(restored.Id));
        That(pointedAt.Get<Transform>().X, Is.EqualTo(1));
    }
}

public class BinaryFormatterEntityReferenceTests()
    : FormatterEntityReferenceTests(formatter => new ArchBinarySerializer(formatter));

public class JsonFormatterEntityReferenceTests()
    : FormatterEntityReferenceTests(formatter => new ArchJsonSerializer(formatter));
