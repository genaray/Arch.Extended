namespace Arch.Extended.Inspector.Layout;

/// <summary>
///     The <see cref="StructLayoutAnalyzer"/> class
///     inspects the memory layout of component structs, for example to find padding that field reordering would remove.
/// </summary>
/// <remarks>
///     It relies on reflection and is therefore not meant for trimmed or AOT builds.
///     Structs with references, explicit layouts or any layout it can not reproduce exactly are reported as not analyzable.
/// </remarks>
public static class StructLayoutAnalyzer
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
    private static List<TypeMeasure>? MeasureFields(Type type)
    {
        var measures = new List<TypeMeasure>();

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
    /// </summary>
    private static bool TryMeasure(Type type, out TypeMeasure measure)
    {
        if (type.IsEnum)
        {
            return TryMeasure(Enum.GetUnderlyingType(type), out measure);
        }

        if (type.IsPointer || type == typeof(IntPtr) || type == typeof(UIntPtr))
        {
            measure = new TypeMeasure(IntPtr.Size, IntPtr.Size);
            return true;
        }

        if (TryMeasurePrimitive(type, out measure))
        {
            return true;
        }

        return TryMeasureStruct(type, out measure);
    }

    /// <summary>
    ///     Measures the primitive types, whose size and alignment are the same on every platform the runtime supports (except for pointers).
    /// </summary>
    private static bool TryMeasurePrimitive(Type type, out TypeMeasure measure)
    {
        switch (Type.GetTypeCode(type))
        {
            case TypeCode.Boolean:
            case TypeCode.Byte:
            case TypeCode.SByte:
                measure = new TypeMeasure(1, 1);
                return true;
            case TypeCode.Char:
            case TypeCode.Int16:
            case TypeCode.UInt16:
                measure = new TypeMeasure(2, 2);
                return true;
            case TypeCode.Int32:
            case TypeCode.UInt32:
            case TypeCode.Single:
                measure = new TypeMeasure(4, 4);
                return true;
            case TypeCode.Int64:
            case TypeCode.UInt64:
            case TypeCode.Double:
                measure = new TypeMeasure(8, 8);
                return true;
            case TypeCode.Decimal:
                measure = new TypeMeasure(16, 8);
                return true;
            default:
                measure = default;
                return false;
        }
    }

    /// <summary>
    ///     Measures a struct by its runtime size and the largest alignment of its fields.
    /// </summary>
    private static bool TryMeasureStruct(Type type, out TypeMeasure measure)
    {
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

        var alignment = fields.Count == 0 ? 1 : fields.Max(field => field.Alignment);
        measure = new TypeMeasure(StructReflection.SizeOf(type), alignment);
        return true;
    }

    /// <summary>
    ///     The end of the last field if the fields lie in declaration order, each at the next offset its alignment allows.
    /// </summary>
    private static int SequentialEnd(List<TypeMeasure> fields)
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

    /// <summary>
    ///     The size and the alignment of a type, both in bytes.
    /// </summary>
    private readonly struct TypeMeasure
    {
        public TypeMeasure(int size, int alignment)
        {
            Size = size;
            Alignment = alignment;
        }

        public int Size { get; }

        public int Alignment { get; }
    }
}
