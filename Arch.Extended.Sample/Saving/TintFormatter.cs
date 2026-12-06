using Arch.Extended.Sample.Simulation;
using MessagePack;
using MessagePack.Formatters;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Saving;

/// <summary>
///     The <see cref="TintFormatter"/> class
///     tells the serializer how to save a <see cref="Tint"/>.
/// </summary>
/// <remarks>
///     Arch.Persistence saves components with MessagePack, which knows how to save plain structs of numbers. The positions and velocities of this sample are such structs,
///     but MonoGame's <see cref="Color"/> is not, so the sample brings a formatter for the one component that holds it. The color is saved as the one number it is made of.
/// </remarks>
public sealed class TintFormatter : IMessagePackFormatter<Tint>
{
    /// <inheritdoc />
    public void Serialize(ref MessagePackWriter writer, Tint value, MessagePackSerializerOptions options)
    {
        writer.WriteUInt32(value.Value.PackedValue);
    }

    /// <inheritdoc />
    public Tint Deserialize(ref MessagePackReader reader, MessagePackSerializerOptions options)
    {
        return new Tint { Value = new Color { PackedValue = reader.ReadUInt32() } };
    }
}
