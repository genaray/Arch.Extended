using System.Collections.Concurrent;
using System.Reflection;
using Arch.Core;

namespace Arch.Extended.Inspector.Entities;

/// <summary>
///     The <see cref="ComponentField"/> record
///     is a field of a component that a <see cref="ValueFilter"/> can look at.
/// </summary>
/// <param name="Path">The field, for fields of nested structs with dots, for example <c>Vector2.X</c>.</param>
/// <param name="Type">The type of the field written the way it is in code.</param>
/// <param name="Kind">What the field is: <see cref="ValueKind.Number"/>, <see cref="ValueKind.Boolean"/>, <see cref="ValueKind.Enum"/> or <see cref="ValueKind.Text"/>.</param>
public sealed record ComponentField(string Path, string Type, ValueKind Kind);

/// <summary>
///     The <see cref="ComponentFields"/> class
///     lists the fields of a component type that can be filtered by, which are the numbers, booleans, enums and texts, also inside of nested structs.
/// </summary>
/// <remarks>
///     It only reads the type, never a value, so it can run on any thread. It relies on reflection and does not work with trimming or AOT.
/// </remarks>
public static class ComponentFields
{
    /// <summary>
    ///     How many levels of nested structs are looked into.
    /// </summary>
    public const int MaxDepth = 3;

    private static readonly ConcurrentDictionary<Type, ComponentField[]> Cache = new();

    /// <summary>
    ///     Lists the fields of a component type.
    /// </summary>
    /// <param name="type">The component <see cref="Type"/>.</param>
    /// <returns>The fields in the order they are declared.</returns>
    public static IReadOnlyList<ComponentField> Of(Type type)
    {
        return Cache.GetOrAdd(type, key =>
        {
            var fields = new List<ComponentField>();
            Collect(key, string.Empty, 0, fields);
            return fields.ToArray();
        });
    }

    /// <summary>
    ///     Finds a field by its path, where every part is a field name or the name of a property.
    /// </summary>
    /// <param name="type">The component <see cref="Type"/>.</param>
    /// <param name="path">The path, for example <c>Vector2.X</c>.</param>
    /// <returns>The <see cref="FieldInfo"/>s from the outside in, <c>null</c> if the path does not exist.</returns>
    internal static FieldInfo[]? Resolve(Type type, string path)
    {
        var parts = path.Split('.');
        var chain = new FieldInfo[parts.Length];
        var current = type;

        for (var index = 0; index < parts.Length; index++)
        {
            var field = Members(current).FirstOrDefault(candidate => DisplayName(candidate) == parts[index] || candidate.Name == parts[index]);
            if (field is null)
            {
                return null;
            }

            chain[index] = field;
            current = field.FieldType;
        }

        return chain;
    }

    /// <summary>
    ///     The kind of value a type is for filtering, <c>null</c> if it can not be filtered by.
    /// </summary>
    internal static ValueKind? KindOf(Type type)
    {
        if (type == typeof(bool))
        {
            return ValueKind.Boolean;
        }

        if (type.IsEnum)
        {
            return ValueKind.Enum;
        }

        if (type == typeof(string))
        {
            return ValueKind.Text;
        }

        var numeric = type.IsPrimitive && type != typeof(char) && type != typeof(IntPtr) && type != typeof(UIntPtr);
        return numeric || type == typeof(decimal) ? ValueKind.Number : null;
    }

    /// <summary>
    ///     Finds the component of an archetype with a given full type name.
    /// </summary>
    /// <param name="archetype">The <see cref="Archetype"/>.</param>
    /// <param name="fullName">The name as returned by <see cref="FullNameOf"/>.</param>
    /// <returns>The <see cref="ComponentType"/>, <c>null</c> if the archetype does not have it.</returns>
    internal static ComponentType? FindComponent(Archetype archetype, string fullName)
    {
        foreach (var component in archetype.Signature.Components)
        {
            if (FullNameOf(component.Type) == fullName)
            {
                return component;
            }
        }

        return null;
    }

    /// <summary>
    ///     The name that identifies a component type in queries and filters: the full name, or the plain name for types that have none (generic parameters).
    /// </summary>
    internal static string FullNameOf(Type type)
    {
        return type.FullName ?? type.Name;
    }

    /// <summary>
    ///     Adds the filterable fields of a type, descending into nested structs until <see cref="MaxDepth"/> is reached.
    /// </summary>
    /// <param name="type">The type to look at.</param>
    /// <param name="prefix">The path of <paramref name="type"/> inside of the component, empty for the component itself.</param>
    /// <param name="depth">How many structs were entered so far.</param>
    /// <param name="fields">Receives the fields.</param>
    private static void Collect(Type type, string prefix, int depth, List<ComponentField> fields)
    {
        foreach (var field in Members(type))
        {
            var path = prefix.Length == 0 ? DisplayName(field) : $"{prefix}.{DisplayName(field)}";
            var kind = KindOf(field.FieldType);

            if (kind is { } known)
            {
                fields.Add(new ComponentField(path, ObjectInspector.FriendlyName(field.FieldType), known));
            }
            else if (IsStruct(field.FieldType) && depth + 1 < MaxDepth)
            {
                Collect(field.FieldType, path, depth + 1, fields);
            }
        }
    }

    /// <summary>
    ///     Whether a type is a user defined struct, which has fields to look into.
    /// </summary>
    private static bool IsStruct(Type type)
    {
        return type.IsValueType && !type.IsPrimitive && !type.IsEnum && !type.IsPointer;
    }

    /// <summary>
    ///     The instance fields of a type, including private ones and backing fields of properties, without pointers which can not be read by reflection.
    /// </summary>
    private static IEnumerable<FieldInfo> Members(Type type)
    {
        return type.GetFields(StructReflection.InstanceFields).Where(field => !field.FieldType.IsPointer);
    }

    /// <summary>
    ///     Properties of a struct are stored in fields called <c>&lt;Name&gt;k__BackingField</c>, which nobody wants to type.
    /// </summary>
    internal static string DisplayName(FieldInfo field)
    {
        var name = field.Name;
        return name.StartsWith("<", StringComparison.Ordinal) && name.IndexOf('>') > 1 ? name.Substring(1, name.IndexOf('>') - 1) : name;
    }
}
