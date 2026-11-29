using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arch.Core;
using MessagePack;
using Utf8Json;

namespace Arch.Persistence;

/// <summary>
///     The <see cref="ComponentEntry"/> struct
///     describes a component type that data refers to. Components are saved by name, never by the id Arch gave them: that id depends on the order in which
///     the program happened to use the components, which is different the next time it runs.
/// </summary>
internal readonly struct ComponentEntry
{
    /// <summary>
    ///     Creates a new <see cref="ComponentEntry"/>.
    /// </summary>
    /// <param name="typeName">The full name of the component type.</param>
    /// <param name="assemblyName">The simple name of the assembly the type is in.</param>
    /// <param name="byteSize">How many bytes one component takes.</param>
    public ComponentEntry(string typeName, string assemblyName, int byteSize)
    {
        TypeName = typeName;
        AssemblyName = assemblyName;
        ByteSize = byteSize;
    }

    /// <summary>
    ///     The full name of the component type.
    /// </summary>
    public string TypeName { get; }

    /// <summary>
    ///     The simple name of the assembly the type is in.
    /// </summary>
    public string AssemblyName { get; }

    /// <summary>
    ///     How many bytes one component takes. It is checked when loading, a component that grew or shrank since can not be read with its old layout.
    /// </summary>
    public int ByteSize { get; }

    /// <summary>
    ///     Describes a type.
    /// </summary>
    /// <param name="type">The component <see cref="Type"/>.</param>
    /// <param name="byteSize">How many bytes one component takes.</param>
    public static ComponentEntry Of(Type type, int byteSize)
    {
        return new ComponentEntry(type.FullName ?? type.Name, type.Assembly.GetName().Name ?? string.Empty, byteSize);
    }

    /// <summary>
    ///     The name of the type and its assembly, as it is shown in error messages.
    /// </summary>
    public override string ToString()
    {
        return $"{TypeName}, {AssemblyName}";
    }
}

/// <summary>
///     The <see cref="ComponentTypes"/> class
///     turns the names of component types in data back into types, and into the <see cref="ComponentType"/>s of Arch.
/// </summary>
internal sealed class ComponentTypes
{
    private readonly PersistenceOptions _options;

    /// <summary>
    ///     Creates a new <see cref="ComponentTypes"/>.
    /// </summary>
    /// <param name="options">The <see cref="PersistenceOptions"/>.</param>
    public ComponentTypes(PersistenceOptions options)
    {
        _options = options;
    }

    /// <summary>
    ///     Finds the types of all entries. Registers them with Arch if the program has not used them yet, which is the usual case when a game starts and loads.
    /// </summary>
    /// <param name="entries">The <see cref="ComponentEntry"/>s of the data.</param>
    /// <returns>The <see cref="ComponentType"/> of every entry, in the same order.</returns>
    /// <exception cref="PersistenceException">If a type is not known, or is not as large as when it was saved. The message names all of them.</exception>
    public ComponentType[] Resolve(IReadOnlyList<ComponentEntry> entries)
    {
        var unknown = new List<string>();
        var changed = new List<string>();
        var resolved = new ComponentType[entries.Count];

        for (var index = 0; index < entries.Count; index++)
        {
            var type = Find(entries[index]);
            if (type is null)
            {
                unknown.Add(entries[index].ToString());
                continue;
            }

            resolved[index] = Component.GetComponentType(type);
            if (resolved[index].ByteSize != entries[index].ByteSize)
            {
                changed.Add($"{entries[index]} was {entries[index].ByteSize} bytes and is {resolved[index].ByteSize} now");
            }
        }

        ThrowIfAny(unknown, "The data holds component types that this program does not know: {0}. Add them back, or tell the serializer where they went with PersistenceOptions.ResolveType.");
        ThrowIfAny(changed, "The layout of components changed since the data was saved: {0}. Their data can not be read anymore.");
        return resolved;
    }

    /// <summary>
    ///     Describes the types of a world or entity as entries, to save them.
    /// </summary>
    public static ComponentEntry[] Describe(IReadOnlyList<ComponentType> types)
    {
        return types.Select(type => ComponentEntry.Of(type.Type, type.ByteSize)).ToArray();
    }

    private Type? Find(ComponentEntry entry)
    {
        var resolved = _options.ResolveType?.Invoke(entry.TypeName, entry.AssemblyName);
        if (resolved is not null || _options.OnlyResolvedTypes)
        {
            return resolved;
        }

        return FindByName(entry) ?? FindInLoadedAssemblies(entry);
    }

    /// <summary>
    ///     Asks the runtime for the type. Names that are no valid type or assembly names, which damaged data has, are types that are not known.
    /// </summary>
    private static Type? FindByName(ComponentEntry entry)
    {
        try
        {
            return Type.GetType($"{entry.TypeName}, {entry.AssemblyName}");
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or BadImageFormatException or TypeLoadException)
        {
            return null;
        }
    }

    private static Type? FindInLoadedAssemblies(ComponentEntry entry)
    {
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => assembly.GetName().Name == entry.AssemblyName)
            .Select(assembly => assembly.GetType(entry.TypeName))
            .FirstOrDefault(type => type is not null);
    }

    private static void ThrowIfAny(List<string> problems, string message)
    {
        if (problems.Count > 0)
        {
            throw new PersistenceException(string.Format(message, string.Join("; ", problems)));
        }
    }
}

/// <summary>
///     The <see cref="ComponentCodec"/> class
///     reads and writes the components of one type, which Arch keeps in arrays. There is one for every component type, made when it is first needed.
/// </summary>
/// <remarks>
///     A component that holds no references is a plain block of memory, and is written and read as one. That is what makes saving millions of entities fast.
///     A component that holds references, for example a string, can not be copied, it is written one by one through the formatters of MessagePack and Utf8Json.
///     Those are also where formatters for custom component types come in.
/// </remarks>
internal abstract class ComponentCodec
{
    private static readonly ConcurrentDictionary<Type, ComponentCodec> Codecs = new();

    /// <summary>
    ///     Finds the codec of a component type.
    /// </summary>
    /// <param name="type">The component <see cref="Type"/>.</param>
    public static ComponentCodec For(Type type)
    {
        return Codecs.GetOrAdd(type, key => (ComponentCodec)Activator.CreateInstance(typeof(ComponentCodec<>).MakeGenericType(key))!);
    }

    /// <summary>
    ///     Writes the first components of an array in the binary format.
    /// </summary>
    /// <param name="values">The array of components, a <c>T[]</c>.</param>
    /// <param name="count">How many components of it are written.</param>
    /// <param name="output">The <see cref="BinaryOutput"/>.</param>
    /// <param name="options">The <see cref="MessagePackSerializerOptions"/>, for components that are not plain memory.</param>
    public abstract void WriteBinary(Array values, int count, BinaryOutput output, MessagePackSerializerOptions options);

    /// <summary>
    ///     Reads components of the binary format into the first places of an array.
    /// </summary>
    /// <param name="input">The <see cref="BinaryInput"/>.</param>
    /// <param name="values">The array of components, a <c>T[]</c>, which has room for <paramref name="count"/>.</param>
    /// <param name="count">How many components are read.</param>
    /// <param name="options">The <see cref="MessagePackSerializerOptions"/>, for components that are not plain memory.</param>
    public abstract void ReadBinary(BinaryInput input, Array values, int count, MessagePackSerializerOptions options);

    /// <summary>
    ///     Writes the first components of an array as a JSON array.
    /// </summary>
    public abstract void WriteJson(Array values, int count, ref JsonWriter writer, IJsonFormatterResolver resolver);

    /// <summary>
    ///     Reads a JSON array of components into the first places of an array.
    /// </summary>
    public abstract void ReadJson(ref JsonReader reader, Array values, int count, IJsonFormatterResolver resolver);
}

/// <summary>
///     The <see cref="ComponentCodec{T}"/> class
///     is the <see cref="ComponentCodec"/> of the components of type <typeparamref name="T"/>.
/// </summary>
/// <typeparam name="T">The component type.</typeparam>
internal sealed class ComponentCodec<T> : ComponentCodec
{
    private static readonly int Size = Unsafe.SizeOf<T>();

    /// <summary>
    ///     <c>true</c> if the components are plain memory, which the binary format copies as it is.
    /// </summary>
    private static bool IsPlainMemory => !RuntimeHelpers.IsReferenceOrContainsReferences<T>();

    /// <inheritdoc />
    public override void WriteBinary(Array values, int count, BinaryOutput output, MessagePackSerializerOptions options)
    {
        var components = (T[])values;
        if (count == 0)
        {
            return;
        }

        if (IsPlainMemory)
        {
            output.WriteBytes(AsBytes(components, count));
            return;
        }

        var writer = new MessagePackWriter(output.Writer);
        for (var index = 0; index < count; index++)
        {
            MessagePackSerializer.Serialize(ref writer, components[index], options);
        }

        writer.Flush();
    }

    /// <inheritdoc />
    public override void ReadBinary(BinaryInput input, Array values, int count, MessagePackSerializerOptions options)
    {
        var components = (T[])values;
        if (count == 0)
        {
            return;
        }

        if (IsPlainMemory)
        {
            input.ReadBytes(checked(count * Size)).CopyTo(AsBytes(components, count));
            return;
        }

        var reader = new MessagePackReader(input.Remaining);
        for (var index = 0; index < count; index++)
        {
            components[index] = MessagePackSerializer.Deserialize<T>(ref reader, options);
        }

        input.Advance((int)reader.Consumed);
    }

    /// <inheritdoc />
    public override void WriteJson(Array values, int count, ref JsonWriter writer, IJsonFormatterResolver resolver)
    {
        var components = (T[])values;
        var formatter = resolver.GetFormatterWithVerify<T>();

        writer.WriteBeginArray();
        for (var index = 0; index < count; index++)
        {
            if (index > 0)
            {
                writer.WriteValueSeparator();
            }

            formatter.Serialize(ref writer, components[index], resolver);
        }

        writer.WriteEndArray();
    }

    /// <inheritdoc />
    public override void ReadJson(ref JsonReader reader, Array values, int count, IJsonFormatterResolver resolver)
    {
        var components = (T[])values;
        var formatter = resolver.GetFormatterWithVerify<T>();
        var read = 0;

        reader.ReadIsBeginArrayWithVerify();
        while (!reader.ReadIsEndArrayWithSkipValueSeparator(ref read))
        {
            if (read > count)
            {
                throw new PersistenceException($"The data holds more {typeof(T).Name} components than entities.");
            }

            components[read - 1] = formatter.Deserialize(ref reader, resolver);
        }

        if (read != count)
        {
            throw new PersistenceException($"The data holds {read} {typeof(T).Name} components for {count} entities.");
        }
    }

    /// <summary>
    ///     The memory of the first components of an array, as bytes. Only for components that hold no references.
    /// </summary>
    private static Span<byte> AsBytes(T[] components, int count)
    {
        return MemoryMarshal.CreateSpan(ref Unsafe.As<T, byte>(ref components[0]), count * Size);
    }
}

/// <summary>
///     The <see cref="EntityComponents"/> class
///     moves the components of a single entity in and out of a world, as arrays of one component, which is what <see cref="ComponentCodec"/> works with.
/// </summary>
internal static class EntityComponents
{
    /// <summary>
    ///     The component types of an entity.
    /// </summary>
    /// <exception cref="ArgumentException">If the entity does not exist in the world.</exception>
    public static ComponentType[] Of(World world, Entity entity)
    {
        if (!world.IsAlive(entity))
        {
            throw new ArgumentException($"The entity {entity.Id} does not exist in the world, it can not be saved.", nameof(entity));
        }

        return world.GetArchetype(entity).Signature.Components.ToArray();
    }

    /// <summary>
    ///     The component of one type of an entity, as an array of one.
    /// </summary>
    public static Array ValueOf(World world, Entity entity, ComponentType type)
    {
        var values = Array.CreateInstance(type.Type, 1);
        values.SetValue(world.Get(entity, type), 0);
        return values;
    }

    /// <summary>
    ///     Creates an entity with components.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="types">The component types.</param>
    /// <param name="values">An array of one component for each type.</param>
    public static Entity Create(World world, ComponentType[] types, Array[] values)
    {
        var entity = world.Create(types);
        for (var index = 0; index < types.Length; index++)
        {
            world.Set(entity, values[index].GetValue(0)!);
        }

        return entity;
    }
}
