using System.Reflection;
using System.Reflection.Emit;
using Arch.Extended.Inspector.Entities;

namespace Arch.Extended.Inspector.Layout;

/// <summary>
///     The <see cref="StructLayoutMapper"/> class
///     finds out how the runtime lays a struct out in memory. It asks the runtime instead of calculating the layout, so it is right for structs that hold references,
///     which the runtime orders as it likes, and for structs with an explicit layout.
/// </summary>
/// <remarks>
///     It reads the address of every field with generated code, and uses reflection. It does not work with trimming or AOT.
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
    ///     Whether a type is a struct that has a layout to ask the runtime for.
    /// </summary>
    private static bool IsMappable(Type type)
    {
        return type.IsValueType && !type.IsPrimitive && !type.IsEnum && !type.IsPointer && !type.ContainsGenericParameters;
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
}
