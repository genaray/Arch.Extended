using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Arch.Extended.Inspector.Entities;

namespace Arch.Extended.Inspector.Layout;

/// <summary>
///     The <see cref="StructLayoutMapper"/> class
///     finds out how the runtime lays a struct out in memory. It asks the runtime instead of calculating the layout, so it is right for structs that hold references,
///     which the runtime orders as it likes, and for structs with an explicit layout.
/// </summary>
/// <remarks>
///     <para>
///         How it fits together: <see cref="Map(Type)"/> goes through the fields of a struct, asks the runtime for the offset of each (a generated method returns the distance of a field from the start of the struct),
///         enters structs inside the struct up to <see cref="MaxDepth"/>, orders the fields by offset and finally lists the bytes no field covers as gaps. The result is a <see cref="StructLayout"/>.
///         The <see cref="StructLayoutAnalyzer"/> in the same file answers a different question: how many bytes reordering the fields would save.
///     </para>
///     <para>
///         It reads the address of every field with generated code, and uses reflection. It does not work with trimming or AOT.
///     </para>
/// </remarks>
public static class StructLayoutMapper
{
    /// <summary>
    ///     How many levels of structs inside structs are mapped.
    /// </summary>
    public const int MaxDepth = 3;

    private static readonly MethodInfo OffsetMethod = typeof(StructLayoutMapper).GetMethod(nameof(OffsetOf), BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>
    ///     Maps a struct.
    /// </summary>
    /// <param name="type">The <see cref="Type"/> of the struct.</param>
    /// <returns>The <see cref="StructLayout"/>, <c>null</c> if the type is not a struct or its layout can not be asked for, as with an open generic type.</returns>
    public static StructLayout? Map(Type type)
    {
        return IsMappable(type) ? Map(type, 0) : null;
    }

    /// <summary>
    ///     Maps a struct and, until <see cref="MaxDepth"/> is reached, the structs inside of it.
    /// </summary>
    private static StructLayout Map(Type type, int depth)
    {
        var fields = type.GetFields(StructReflection.InstanceFields)
            .Select(field => MapField(type, field, depth))
            .OrderBy(field => field.Offset)
            .ThenBy(field => field.Name, StringComparer.Ordinal)
            .ToArray();

        var size = StructReflection.SizeOf(type);
        return new StructLayout(size, fields, FindGaps(fields, size));
    }

    /// <summary>
    ///     Whether a type is a struct that has a layout to ask the runtime for.
    /// </summary>
    private static bool IsMappable(Type type)
    {
        return type.IsValueType && !type.IsPrimitive && !type.IsEnum && !type.IsPointer && !type.ContainsGenericParameters;
    }

    /// <summary>
    ///     Maps one field of a struct.
    /// </summary>
    private static FieldLayout MapField(Type owner, FieldInfo field, int depth)
    {
        var type = field.FieldType;
        var inner = IsMappable(type) && depth + 1 < MaxDepth ? Map(type, depth + 1) : null;

        return new FieldLayout(
            ComponentFields.DisplayName(field),
            ObjectInspector.FriendlyName(type),
            OffsetOfField(owner, field),
            StructReflection.SizeOf(type),
            !type.IsValueType,
            inner);
    }

    /// <summary>
    ///     Generates a method that takes a struct by reference and returns the distance of one field from its start, which is the offset the runtime chose.
    /// </summary>
    private static int OffsetOfField(Type owner, FieldInfo field)
    {
        var method = new DynamicMethod($"Offset of {field.Name}", typeof(int), new[] { owner.MakeByRefType() }, typeof(StructLayoutMapper).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, field);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Ret);

        var delegateType = typeof(OffsetReader<>).MakeGenericType(owner);
        var reader = method.CreateDelegate(delegateType);
        var instance = Activator.CreateInstance(owner)!;

        return (int)OffsetMethod.MakeGenericMethod(owner).Invoke(null, new[] { reader, instance })!;
    }

    /// <summary>
    ///     Reads the offset of a field from a struct passed by reference. A struct can only be taken by reference through a delegate of its own type.
    /// </summary>
    private delegate int OffsetReader<T>(ref T value);

    /// <summary>
    ///     Calls an <see cref="OffsetReader{T}"/> with a default instance. It is invoked by reflection, because the struct type is only known at runtime.
    /// </summary>
    private static int OffsetOf<T>(OffsetReader<T> reader, T value)
    {
        return reader(ref value);
    }

    /// <summary>
    ///     The bytes that lie between the fields, and after the last one. Fields may overlap in a struct with an explicit layout, so a gap only begins where
    ///     the furthest end of all fields before it is.
    /// </summary>
    private static IReadOnlyList<LayoutGap> FindGaps(IReadOnlyList<FieldLayout> fields, int size)
    {
        if (fields.Count == 0)
        {
            return Array.Empty<LayoutGap>();
        }

        var gaps = new List<LayoutGap>();
        var covered = 0;

        foreach (var field in fields)
        {
            if (field.Offset > covered)
            {
                gaps.Add(new LayoutGap(covered, field.Offset - covered));
            }

            covered = Math.Max(covered, field.Offset + field.Size);
        }

        if (size > covered)
        {
            gaps.Add(new LayoutGap(covered, size - covered));
        }

        return gaps;
    }
}

/// <summary>
///     The <see cref="StructLayout"/> record
///     tells how a struct is laid out in memory by the runtime: which field is where, and which bytes are left unused.
/// </summary>
/// <param name="Size">The size of the struct in bytes.</param>
/// <param name="Fields">The fields in the order they lie in memory, which is not always the order they are declared in.</param>
/// <param name="Gaps">The bytes between and after the fields that none of them uses.</param>
public sealed record StructLayout(int Size, IReadOnlyList<FieldLayout> Fields, IReadOnlyList<LayoutGap> Gaps)
{
    /// <summary>
    ///     How many bytes no field uses.
    /// </summary>
    public int PaddingBytes => Gaps.Sum(gap => gap.Size);

    /// <summary>
    ///     <c>true</c> if the struct holds a reference, or a struct that does.
    /// </summary>
    public bool ContainsReferences => Fields.Any(field => field.IsReference || field.Inner?.ContainsReferences == true);

    /// <summary>
    ///     Whether elements of an array of this struct never straddle two cache lines, which is the case if the size divides the size of a line.
    /// </summary>
    public bool FitsCacheLines => Size > 0 && CacheLineBytes % Size == 0;

    /// <summary>
    ///     How many elements of an array fit into one cache line, rounded down. Zero if one element is larger than a line.
    /// </summary>
    public int ElementsPerCacheLine => Size == 0 ? 0 : CacheLineBytes / Size;

    /// <summary>
    ///     The size of a cache line in bytes, which is 64 on the processors games run on.
    /// </summary>
    public const int CacheLineBytes = 64;
}

/// <summary>
///     The <see cref="FieldLayout"/> record
///     tells where one field of a struct lies in memory.
/// </summary>
/// <param name="Name">The name of the field. A field behind a property is called like the property.</param>
/// <param name="Type">The type of the field written the way it is in code.</param>
/// <param name="Offset">Where the field begins, in bytes from the start of the struct it belongs to.</param>
/// <param name="Size">How many bytes the field is long.</param>
/// <param name="IsReference"><c>true</c> if the field is a reference to an object on the heap, which the garbage collector has to follow.</param>
/// <param name="Inner">The layout of the field if it is a struct itself, <c>null</c> otherwise or if it is nested too deeply.</param>
public sealed record FieldLayout(string Name, string Type, int Offset, int Size, bool IsReference, StructLayout? Inner);

/// <summary>
///     The <see cref="LayoutGap"/> record
///     is a stretch of bytes in a struct that no field uses. The processor reads it with the rest, it only costs memory and cache.
/// </summary>
/// <param name="Offset">Where the gap begins, in bytes from the start of the struct.</param>
/// <param name="Size">How many bytes it is long.</param>
public sealed record LayoutGap(int Offset, int Size);

/// <summary>
///     The <see cref="StructLayoutAnalyzer"/> class
///     inspects the memory layout of component structs, for example to find padding that field reordering would remove.
/// </summary>
/// <remarks>
///     <para>
///         How it fits together: <see cref="Analyze"/> measures size and alignment of every field, lays the fields out in declaration order the way the runtime does for a sequential struct
///         and compares the result with the real size. Only if both agree, the layout is understood and the size of the best order (largest alignment first) is returned as <see cref="StructLayoutInfo"/>.
///     </para>
///     <para>
///         It relies on reflection and is therefore not meant for trimmed or AOT builds.
///         Structs with references, explicit layouts or any layout it can not reproduce exactly are reported as not analyzable.
///     </para>
/// </remarks>
internal static class StructLayoutAnalyzer
{
    /// <summary>
    ///     Checks if a type is, or contains, a reference. The garbage collector has to scan such types and their data is not contiguous.
    /// </summary>
    /// <param name="type">The type to check.</param>
    /// <returns><c>true</c> if an instance holds at least one reference.</returns>
    public static bool ContainsReferences(Type type)
    {
        if (!type.IsValueType)
        {
            return true;
        }

        if (type.IsPrimitive || type.IsEnum || type.IsPointer)
        {
            return false;
        }

        foreach (var field in type.GetFields(StructReflection.InstanceFields))
        {
            if (ContainsReferences(field.FieldType))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Analyzes the layout of a struct.
    /// </summary>
    /// <param name="type">The struct type.</param>
    /// <returns>
    ///     The <see cref="StructLayoutInfo"/>, or <c>null</c> if the struct can not be analyzed reliably.
    /// </returns>
    public static StructLayoutInfo? Analyze(Type type)
    {
        if (!IsPlainSequentialStruct(type))
        {
            return null;
        }

        var fields = MeasureFields(type);
        if (fields is null || fields.Count == 0)
        {
            return null;
        }

        var alignment = fields.Max(field => field.Alignment);
        var actualSize = StructReflection.SizeOf(type);

        // The simulated layout has to match the real one, otherwise an assumption does not hold (packing, fixed buffers, ...) and any advice would be wrong.
        if (AlignUp(SequentialEnd(fields), alignment) != actualSize)
        {
            return null;
        }

        var optimalSize = AlignUp(fields.Sum(field => field.Size), alignment);
        return new StructLayoutInfo(actualSize, optimalSize, alignment);
    }

    /// <summary>
    ///     Whether a type is a struct whose layout can be reproduced: sequential and without references, which the runtime would reorder.
    /// </summary>
    private static bool IsPlainSequentialStruct(Type type)
    {
        return type.IsValueType
               && !type.IsPrimitive
               && !type.IsEnum
               && type.IsLayoutSequential
               && !ContainsReferences(type);
    }

    /// <summary>
    ///     Measures every field of a struct, <c>null</c> if one of them has a type that can not be measured.
    /// </summary>
    private static List<(int Size, int Alignment)>? MeasureFields(Type type)
    {
        var measures = new List<(int Size, int Alignment)>();

        foreach (var field in type.GetFields(StructReflection.InstanceFields))
        {
            if (!TryMeasure(field.FieldType, out var measure))
            {
                return null;
            }

            measures.Add(measure);
        }

        return measures;
    }

    /// <summary>
    ///     Measures the size and alignment of a field type: enums by their underlying type, pointers as one machine word, then primitives and structs.
    ///     A struct is measured by its runtime size and the largest alignment of its fields.
    /// </summary>
    private static bool TryMeasure(Type type, out (int Size, int Alignment) measure)
    {
        if (type.IsEnum)
        {
            return TryMeasure(Enum.GetUnderlyingType(type), out measure);
        }

        if (type.IsPointer || type == typeof(IntPtr) || type == typeof(UIntPtr))
        {
            measure = (IntPtr.Size, IntPtr.Size);
            return true;
        }

        if (TryMeasurePrimitive(type, out measure))
        {
            return true;
        }

        measure = default;
        if (!type.IsValueType || ContainsReferences(type))
        {
            return false;
        }

        var fields = MeasureFields(type);
        if (fields is null)
        {
            return false;
        }

        measure = (StructReflection.SizeOf(type), fields.Count == 0 ? 1 : fields.Max(field => field.Alignment));
        return true;
    }

    /// <summary>
    ///     Measures the primitive types, whose size and alignment are the same on every platform the runtime supports (except for pointers).
    /// </summary>
    private static bool TryMeasurePrimitive(Type type, out (int Size, int Alignment) measure)
    {
        switch (Type.GetTypeCode(type))
        {
            case TypeCode.Boolean:
            case TypeCode.Byte:
            case TypeCode.SByte:
                measure = (1, 1);
                return true;
            case TypeCode.Char:
            case TypeCode.Int16:
            case TypeCode.UInt16:
                measure = (2, 2);
                return true;
            case TypeCode.Int32:
            case TypeCode.UInt32:
            case TypeCode.Single:
                measure = (4, 4);
                return true;
            case TypeCode.Int64:
            case TypeCode.UInt64:
            case TypeCode.Double:
                measure = (8, 8);
                return true;
            case TypeCode.Decimal:
                measure = (16, 8);
                return true;
            default:
                measure = default;
                return false;
        }
    }

    /// <summary>
    ///     The end of the last field if the fields lie in declaration order, each at the next offset its alignment allows.
    /// </summary>
    private static int SequentialEnd(List<(int Size, int Alignment)> fields)
    {
        var offset = 0;
        foreach (var field in fields)
        {
            offset = AlignUp(offset, field.Alignment) + field.Size;
        }

        return offset;
    }

    /// <summary>
    ///     Rounds a value up to the next multiple of an alignment.
    /// </summary>
    private static int AlignUp(int value, int alignment)
    {
        return (value + alignment - 1) / alignment * alignment;
    }
}

/// <summary>
///     The <see cref="StructLayoutInfo"/> record
///     describes how much memory a struct occupies and how much it could occupy if its fields were declared in a different order.
/// </summary>
/// <param name="ActualSize">The size of the struct in bytes as the runtime lays it out.</param>
/// <param name="OptimalSize">The smallest size reachable by only reordering the fields.</param>
/// <param name="Alignment">The alignment of the struct in bytes.</param>
internal sealed record StructLayoutInfo(int ActualSize, int OptimalSize, int Alignment)
{
    /// <summary>
    ///     The bytes every instance would save by declaring its fields from the largest to the smallest alignment.
    /// </summary>
    public int ReorderSavings => ActualSize - OptimalSize;
}

/// <summary>
///     Reflection helpers about structs that the entity browser and the layout analysis share.
/// </summary>
internal static class StructReflection
{
    /// <summary>
    ///     Selects every field of an instance, including private ones and the backing fields of properties.
    /// </summary>
    public const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly MethodInfo SizeOfMethod = typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!;

    /// <summary>
    ///     Asks the runtime for the size of a type, which <see cref="Unsafe.SizeOf{T}"/> only answers for a type known at compile time.
    /// </summary>
    /// <param name="type">The type, which must not be an open generic type.</param>
    /// <returns>The size in bytes as the runtime lays it out.</returns>
    public static int SizeOf(Type type)
    {
        return (int)SizeOfMethod.MakeGenericMethod(type).Invoke(null, null)!;
    }
}
