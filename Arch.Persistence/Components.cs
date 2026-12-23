using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Arch.Core;
using Arch.Core.Extensions.Dangerous;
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
///     reads and writes the components of one type, either the arrays in which Arch keeps them or the component of a single entity. There is one for every component type, made when it is first needed.
/// </summary>
/// <remarks>
///     A component that holds no references is a plain block of memory, and is written and read as one. That is what makes saving millions of entities fast.
///     A component that holds references, for example a string, can not be copied, it is written one by one through the formatters of MessagePack and Utf8Json.
///     Those are also where formatters for custom component types come in.
///     The component of an entity is read and written where it is in the world, as an array of one, so nothing is boxed or copied on the way.
/// </remarks>
internal abstract class ComponentCodec
{
    private static readonly ConcurrentDictionary<Type, ComponentCodec> Codecs = new();

    /// <summary>
    ///     Entity that is written into a component's bytes to find the offset of an <see cref="Entity"/> field.
    ///     Every byte is set to 0xFF, so the marker won't match zeroed memory or a nullable field's HasValue flag.
    /// </summary>
    protected static readonly Entity Marker = DangerousEntityExtensions.CreateEntityStruct(-1, -1, -1);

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
    /// <param name="formatters">The <see cref="BinaryFormatters"/>, for components that are not plain memory or have a formatter of their own.</param>
    public abstract void WriteBinary(Array values, int count, BinaryOutput output, BinaryFormatters formatters);

    /// <summary>
    ///     Reads components of the binary format into the first places of an array.
    /// </summary>
    /// <param name="input">The <see cref="BinaryInput"/>.</param>
    /// <param name="values">The array of components, a <c>T[]</c>, which has room for <paramref name="count"/>.</param>
    /// <param name="count">How many components are read.</param>
    /// <param name="formatters">The <see cref="BinaryFormatters"/>, for components that are not plain memory or have a formatter of their own.</param>
    public abstract void ReadBinary(BinaryInput input, Array values, int count, BinaryFormatters formatters);

    /// <summary>
    ///     Writes the first components of an array as a JSON array.
    /// </summary>
    public abstract void WriteJson(Array values, int count, ref JsonWriter writer, IJsonFormatterResolver resolver);

    /// <summary>
    ///     Reads a JSON array of components into the first places of an array.
    /// </summary>
    public abstract void ReadJson(ref JsonReader reader, Array values, int count, IJsonFormatterResolver resolver);

    /// <summary>
    ///     Writes the component of an entity in the binary format, the same as an array of one.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>, which has the component.</param>
    /// <param name="output">The <see cref="BinaryOutput"/>.</param>
    /// <param name="formatters">The <see cref="BinaryFormatters"/>, for components that are not plain memory or have a formatter of their own.</param>
    public abstract void WriteBinary(World world, Entity entity, BinaryOutput output, BinaryFormatters formatters);

    /// <summary>
    ///     Reads a component of the binary format into an entity, the same as an array of one.
    /// </summary>
    /// <param name="input">The <see cref="BinaryInput"/>.</param>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="entity">The <see cref="Entity"/>, which has the component.</param>
    /// <param name="formatters">The <see cref="BinaryFormatters"/>, for components that are not plain memory or have a formatter of their own.</param>
    public abstract void ReadBinary(BinaryInput input, World world, Entity entity, BinaryFormatters formatters);

    /// <summary>
    ///     Writes the component of an entity as a JSON array of one.
    /// </summary>
    public abstract void WriteJson(World world, Entity entity, ref JsonWriter writer, IJsonFormatterResolver resolver);

    /// <summary>
    ///     Reads a JSON array of one component into an entity.
    /// </summary>
    public abstract void ReadJson(ref JsonReader reader, World world, Entity entity, IJsonFormatterResolver resolver);
}

/// <summary>
///     The <see cref="ComponentCodec{T}"/> class
///     is the <see cref="ComponentCodec"/> of the components of type <typeparamref name="T"/>.
/// </summary>
/// <typeparam name="T">The component type.</typeparam>
internal sealed class ComponentCodec<T> : ComponentCodec
{
    private static readonly int Size = Unsafe.SizeOf<T>();

    // ReSharper disable once StaticMemberInGenericType (Array per T is intentional)
    private static readonly int[] EntityFieldOffsets = FindEntityFieldOffsets();

    /// <summary>
    ///     <c>true</c> if the components are plain memory, which the binary format copies as it is.
    /// </summary>
    private static bool HoldsReferences => RuntimeHelpers.IsReferenceOrContainsReferences<T>();

    /// <inheritdoc />
    public override void WriteBinary(Array values, int count, BinaryOutput output, BinaryFormatters formatters)
    {
        WriteBinary(((T[])values).AsSpan(0, count), output, formatters);
    }

    /// <inheritdoc />
    public override void ReadBinary(BinaryInput input, Array values, int count, BinaryFormatters formatters)
    {
        ReadBinary(input, ((T[])values).AsSpan(0, count), formatters);
    }

    /// <inheritdoc />
    public override void WriteJson(Array values, int count, ref JsonWriter writer, IJsonFormatterResolver resolver)
    {
        WriteJson(((T[])values).AsSpan(0, count), ref writer, resolver);
    }

    /// <inheritdoc />
    public override void ReadJson(ref JsonReader reader, Array values, int count, IJsonFormatterResolver resolver)
    {
        ReadJson(ref reader, ((T[])values).AsSpan(0, count), resolver);
    }

    /// <inheritdoc />
    public override void WriteBinary(World world, Entity entity, BinaryOutput output, BinaryFormatters formatters)
    {
        WriteBinary(OneOf(world, entity), output, formatters);
    }

    /// <inheritdoc />
    public override void ReadBinary(BinaryInput input, World world, Entity entity, BinaryFormatters formatters)
    {
        ReadBinary(input, OneOf(world, entity), formatters);
    }

    /// <inheritdoc />
    public override void WriteJson(World world, Entity entity, ref JsonWriter writer, IJsonFormatterResolver resolver)
    {
        WriteJson(OneOf(world, entity), ref writer, resolver);
    }

    /// <inheritdoc />
    public override void ReadJson(ref JsonReader reader, World world, Entity entity, IJsonFormatterResolver resolver)
    {
        ReadJson(ref reader, OneOf(world, entity), resolver);
    }

    /// <summary>
    ///     The component of an entity as a span of one, so that it is read and written where it is.
    /// </summary>
    /// <summary>
    ///     If the components are copied as memory: they hold no references, and the user gave no formatter of their own for them.
    /// </summary>
    private static bool IsPlainMemory(BinaryFormatters formatters)
    {
        return !HoldsReferences && !formatters.HasFormatterFor(typeof(T));
    }

    private static Span<T> OneOf(World world, Entity entity)
    {
        return MemoryMarshal.CreateSpan(ref world.Get<T>(entity), 1);
    }

    /// <summary>
    ///     Writes components in the binary format. The arrays of a chunk and the component of an entity are written alike.
    /// </summary>
    private static void WriteBinary(Span<T> components, BinaryOutput output, BinaryFormatters formatters)
    {
        if (components.IsEmpty)
        {
            return;
        }

        if (IsPlainMemory(formatters))
        {
            output.WriteBytes(AsBytes(components));
            return;
        }

        var writer = new MessagePackWriter(output.Writer);
        for (var index = 0; index < components.Length; index++)
        {
            MessagePackSerializer.Serialize(ref writer, components[index], formatters.Options);
        }

        writer.Flush();
    }

    /// <summary>
    ///     Reads components of the binary format into a span, the mirror of <see cref="WriteBinary(Span{T}, BinaryOutput, BinaryFormatters)"/>.
    /// </summary>
    private static void ReadBinary(BinaryInput input, Span<T> components, BinaryFormatters formatters)
    {
        if (components.IsEmpty)
        {
            return;
        }

        if (IsPlainMemory(formatters))
        {
            input.ReadBytes(checked(components.Length * Size)).CopyTo(AsBytes(components));
            if (EntityFieldOffsets.Length > 0)
            {
                SetEntityWorldIds(components);
            }

            return;
        }

        var reader = new MessagePackReader(input.Remaining);
        for (var index = 0; index < components.Length; index++)
        {
            components[index] = MessagePackSerializer.Deserialize<T>(ref reader, formatters.Options);
        }

        input.Advance((int)reader.Consumed);
    }

    /// <summary>
    ///     Writes components as a JSON array.
    /// </summary>
    private static void WriteJson(Span<T> components, ref JsonWriter writer, IJsonFormatterResolver resolver)
    {
        var formatter = resolver.GetFormatterWithVerify<T>();

        writer.WriteBeginArray();
        for (var index = 0; index < components.Length; index++)
        {
            if (index > 0)
            {
                writer.WriteValueSeparator();
            }

            formatter.Serialize(ref writer, components[index], resolver);
        }

        writer.WriteEndArray();
    }

    /// <summary>
    ///     Reads a JSON array of components into a span, which it has to fill exactly.
    /// </summary>
    private static void ReadJson(ref JsonReader reader, Span<T> components, IJsonFormatterResolver resolver)
    {
        var formatter = resolver.GetFormatterWithVerify<T>();
        var read = 0;

        reader.ReadIsBeginArrayWithVerify();
        while (!reader.ReadIsEndArrayWithSkipValueSeparator(ref read))
        {
            if (read > components.Length)
            {
                throw new PersistenceException($"The data holds more {typeof(T).Name} components than entities.");
            }

            components[read - 1] = formatter.Deserialize(ref reader, resolver);
        }

        if (read != components.Length)
        {
            throw new PersistenceException($"The data holds {read} {typeof(T).Name} components for {components.Length} entities.");
        }
    }

    /// <summary>
    ///     The memory of components as bytes. Only for components that hold no references.
    /// </summary>
    private static Span<byte> AsBytes(Span<T> components)
    {
        return MemoryMarshal.CreateSpan(ref Unsafe.As<T, byte>(ref MemoryMarshal.GetReference(components)), components.Length * Size);
    }

    /// <summary>
    ///     Sets <see cref="Entity.WorldId"/> values in a span of components to the id of the world currently being
    ///     restored on the executing thread.
    /// </summary>
    /// <param name="components">A span of components to update.</param>
    private static void SetEntityWorldIds(Span<T> components)
    {
        var worldId = RestoringWorld.Id;
        var bytes = AsBytes(components);
        for (var index = 0; index < components.Length; index++)
        {
            foreach (var offset in EntityFieldOffsets)
            {
                ref var position = ref bytes[index * Size + offset];
                var entity = Unsafe.ReadUnaligned<Entity>(ref position);
                Unsafe.WriteUnaligned(ref position, RestoringWorld.SetWorldId(entity, worldId));
            }
        }
    }

    /// <summary>
    ///     Finds the byte offset to every <see cref="Entity"/> field in this component type, including in nested
    ///     struct fields and in every element of inline arrays.
    /// </summary>
    /// <returns>The offset array.</returns>
    private static int[] FindEntityFieldOffsets()
    {
        if (HoldsReferences)
        {
            // Offsets to entity fields aren't needed because this component is a class, has reference fields, or has
            // nested values with reference fields. This component is therefore never copied as raw memory. Formatters
            // update the world ids instead.
            return Array.Empty<int>();
        }

        var offsets = new List<int>();
        CollectEntityFieldOffsets(Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), new List<FieldInfo>(), offsets);
        return offsets.ToArray();
    }

    /// <summary>
    ///     Recursively finds the byte offsets of the given type's <see cref="Entity"/> fields, including in nested
    ///     struct fields and in every element of inline arrays.
    /// </summary>
    /// <param name="type">The type to inspect.</param>
    /// <param name="path">The in-progress path fields from <typeparamref name="T"/> to <paramref name="type"/> that
    /// were previously visited.</param>
    /// <param name="offsets">Offsets are written to this list.</param>
    private static void CollectEntityFieldOffsets(Type type, List<FieldInfo> path, List<int> offsets)
    {
        if (type == typeof(Entity))
        {
            if (FindEntityFieldOffset(path) is { } offset)
            {
                offsets.Add(offset);
            }

            return;
        }

        // Store the start of the offsets range that will be repeated if this type is an inline array.
        var start = offsets.Count;

        AddFieldOffsets(type, path, offsets);
        AddInlineElementOffsets(type, offsets, start);
    }

    /// <summary>
    ///     Recursively finds the byte offsets of the given type's <see cref="Entity"/> fields.
    /// </summary>
    /// <param name="type">The type to inspect.</param>
    /// <param name="path">The in-progress path fields from <typeparamref name="T"/> to <paramref name="type"/> that
    /// were previously visited.</param>
    /// <param name="offsets">Offsets are written to this list.</param>
    private static void AddFieldOffsets(Type type, List<FieldInfo> path, List<int> offsets)
    {
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var fieldType = field.FieldType;
            if (!fieldType.IsValueType || fieldType.IsPrimitive || fieldType.IsEnum)
            {
                continue;
            }

            path.Add(field);
            CollectEntityFieldOffsets(Nullable.GetUnderlyingType(fieldType) ?? fieldType, path, offsets);
            path.RemoveAt(path.Count - 1);
        }
    }

    /// <summary>
    ///     Adds offsets for additional elements if <paramref name="type"/> is a multi-element inline array.
    ///     This is important because an inline array only has a field for its first element. A single field can
    ///     therefore have multiple offsets, which this function returns.
    /// </summary>
    /// <param name="type">The type to inspect.</param>
    /// <param name="offsets">Offsets to repeat are read from this list, and new offsets are written to it.</param>
    /// <param name="start">The index in <paramref name="offsets"/> for the first offset to repeat. The range may have
    /// zero to many offsets. If the value is equal to the size of the offsets list, this function does nothing.</param>
    private static void AddInlineElementOffsets(Type type, List<int> offsets, int start)
    {
#if NET8_0_OR_GREATER
        var length = type.GetCustomAttribute<InlineArrayAttribute>()?.Length ?? 1;
        if (length <= 1)
        {
            return;
        }

        // Get the managed size of the type (NOTE: Marshal.SizeOf returns the unmanaged size).
        var size = (int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(type).Invoke(null, null)!;
        var elementSize = size / length;
        var end = offsets.Count;
        for (var element = 1; element < length; element++)
        {
            for (var index = start; index < end; index++)
            {
                offsets.Add(offsets[index] + element * elementSize);
            }
        }
#else
        // Inline arrays are not supported before .NET 8.
#endif
    }

    /// <summary>
    ///     Finds the byte offset of the <see cref="Entity"/> field at the given path for this component.
    /// </summary>
    /// <param name="path">A sequence of fields, starting at this component <typeparamref name="T"/>.</param>
    /// <returns>The field offset, or null if the field overlaps another field.</returns>
    private static int? FindEntityFieldOffset(IReadOnlyList<FieldInfo> path)
    {
        var root = Array.CreateInstance(Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), 1).GetValue(0)!;
        var component = SetNestedFieldValue(root, path, 0, Marker)!;
        ZeroOtherFields(component, path);
        var offset = FindMarkerOffset((T)component);
        return offset != -1 ? offset : null;
    }

    /// <summary>
    ///     Zeroes every field of an explicit-layout struct except one: the field at the end of <paramref name="path"/>,
    ///     which will only be zeroed if there is overlap with another field.
    /// </summary>
    /// <param name="target">A boxed component with <see cref="ComponentCodec.Marker"/> written to the field at
    /// <paramref name="path"/>.</param>
    /// <param name="path">The path of the field that won't be intentionally zeroed, starting from a field in
    /// <paramref name="target"/>.</param>
    private static void ZeroOtherFields(object target, IReadOnlyList<FieldInfo> path)
    {
        for (var depth = 0; depth < path.Count; depth++)
        {
            var parent = path[depth].DeclaringType!;
            if (!parent.IsExplicitLayout)
            {
                // Don't traverse structs without explicit layouts.
                continue;
            }

            // Zero every field except the one at the end of the path.
            var fields = parent.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (var field in fields)
            {
                if (field == path[depth])
                {
                    continue;
                }

                var fieldPath = path.Take(depth).Append(field).ToArray();
                var zeroed = Array.CreateInstance(field.FieldType, 1).GetValue(0);
                SetNestedFieldValue(target, fieldPath, 0, zeroed);
            }
        }
    }

    /// <summary>
    ///     Finds the byte offset of <see cref="ComponentCodec.Marker"/> within the memory of a component.
    /// </summary>
    /// <param name="value">A component with <see cref="ComponentCodec.Marker"/> written into a field.</param>
    /// <returns>The offset of the first byte of the marker, or -1 if it isn't found.</returns>
    private static int FindMarkerOffset(T value)
    {
        var marker = Marker;
        var components = MemoryMarshal.CreateSpan(ref value, 1);
        var markerBytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref marker, 1));
        return AsBytes(components).IndexOf(markerBytes);
    }

    /// <summary>
    ///     Recursively sets a field to <paramref name="value"/>. The specific field is defined by the subrange of
    ///     <paramref name="path"/> which starts at <paramref name="depth"/>, relative to <paramref name="target"/>.
    /// </summary>
    /// <param name="target">The object that the subrange of path starts at.</param>
    /// <param name="path">A sequence of fields, where each field belongs to the value of the field before it.</param>
    /// <param name="depth">The starting point of the path subrange for this call.</param>
    /// <param name="value">The value to set on the field.</param>
    /// <returns><paramref name="target"/> with the field set, or <paramref name="value"/> at the end of
    /// <paramref name="path"/>.</returns>
    private static object? SetNestedFieldValue(object target, IReadOnlyList<FieldInfo> path, int depth, object? value)
    {
        if (depth == path.Count)
        {
            // Reached the end of the path. The caller in the previous level writes this value in the last field.
            return value;
        }

        var field = path[depth];
        var fieldValue = field.GetValue(target) ??
            Array.CreateInstance(Nullable.GetUnderlyingType(field.FieldType)!, 1).GetValue(0)!;
        field.SetValue(target, SetNestedFieldValue(fieldValue, path, depth + 1, value));
        return target;
    }
}
