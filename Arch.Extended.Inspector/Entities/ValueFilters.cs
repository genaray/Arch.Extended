using System.Collections.Concurrent;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Arch.Core;
using Arch.Extended.Inspector.Layout;

namespace Arch.Extended.Inspector.Entities;

/// <summary>
///     The <see cref="ValueFilter"/> record
///     is a condition on one field of a component, for example <c>Position.X &gt; 500</c>.
/// </summary>
/// <param name="Component">The full type name of the component.</param>
/// <param name="Path">The field, for nested structs with dots, for example <c>Vector2.X</c>.</param>
/// <param name="Operator">One of <c>==</c>, <c>!=</c>, <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c> and for texts also <c>contains</c>.</param>
/// <param name="Value">What to compare with. A number, <c>true</c> or <c>false</c>, the name of an enum member, or a text.</param>
public sealed record ValueFilter(string Component, string Path, string Operator, string Value);

/// <summary>
///     The <see cref="ValueFilterException"/> class
///     is thrown if a <see cref="ValueFilter"/> does not make sense, for example because the component has no such field.
///     The message says what is wrong in words the person who wrote the filter can act on.
/// </summary>
public sealed class ValueFilterException : ArgumentException
{
    /// <summary>
    ///     Creates a new <see cref="ValueFilterException"/>.
    /// </summary>
    /// <param name="message">What is wrong.</param>
    public ValueFilterException(string message)
        : base(message)
    {
    }
}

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
internal static class ComponentFields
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
    ///     Properties of a struct are stored in fields called <c>&lt;Name&gt;k__BackingField</c>, which nobody wants to type.
    /// </summary>
    internal static string DisplayName(FieldInfo field)
    {
        var name = field.Name;
        return name.StartsWith("<", StringComparison.Ordinal) && name.IndexOf('>') > 1 ? name.Substring(1, name.IndexOf('>') - 1) : name;
    }
}

/// <summary>
///     The <see cref="ValueMatcher"/> class
///     checks a <see cref="ValueFilter"/> against the entities of one archetype.
/// </summary>
/// <remarks>
///     Reading a field of every entity by reflection would be slow, so the access is compiled once per filter and type.
///     Filtering by values still reads every entity it has to look at, which is why <see cref="EntityQuery.MaxScanned"/> exists.
///     How it fits together: <see cref="Create"/> resolves the component and the field path of a <see cref="ValueFilter"/> for one archetype, checks the operator and the value
///     against the kind of the field and compiles the test. The <see cref="EntityBrowser"/> then asks <see cref="ArrayOf"/> for the component array of each chunk and <see cref="Matches"/> for each entity.
/// </remarks>
internal sealed class ValueMatcher
{
    private const string Equal = "==";
    private const string Contains = "contains";

    private static readonly string[] OrderOperators = { "<", "<=", ">", ">=" };
    private static readonly string[] EqualityOperators = { Equal, "!=" };

    private readonly ComponentType _component;
    private readonly Func<Array, int, bool> _test;

    private ValueMatcher(ComponentType component, Func<Array, int, bool> test)
    {
        _component = component;
        _test = test;
    }

    /// <summary>
    ///     The values of one component in a chunk as an array, so a whole chunk is checked with one lookup.
    /// </summary>
    public Array ArrayOf(ref Chunk chunk)
    {
        return chunk.GetArray(_component);
    }

    /// <summary>
    ///     Checks the value of one entity in an array that <see cref="ArrayOf"/> returned.
    /// </summary>
    public bool Matches(Array array, int index)
    {
        return _test(array, index);
    }

    /// <summary>
    ///     Prepares a filter for an archetype.
    /// </summary>
    /// <param name="filter">The <see cref="ValueFilter"/>.</param>
    /// <param name="archetype">The <see cref="Archetype"/>.</param>
    /// <returns>The <see cref="ValueMatcher"/>, or <c>null</c> if the archetype has no such component, so none of its entities can match.</returns>
    /// <exception cref="ValueFilterException">If the filter does not make sense for the component.</exception>
    public static ValueMatcher? Create(ValueFilter filter, Archetype archetype)
    {
        if (ComponentFields.FindComponent(archetype, filter.Component) is not { } componentType)
        {
            return null;
        }

        var chain = ComponentFields.Resolve(componentType.Type, filter.Path)
                    ?? throw new ValueFilterException($"{componentType.Type.Name} has no field '{filter.Path}'.");
        var fieldType = chain[^1].FieldType;
        var kind = ComponentFields.KindOf(fieldType)
                   ?? throw new ValueFilterException($"'{filter.Path}' is a {ObjectInspector.FriendlyName(fieldType)}, which can not be compared. Pick a number, a boolean, an enum or a text.");

        return new ValueMatcher(componentType, Build(componentType.Type, chain, kind, fieldType, filter));
    }

    /// <summary>
    ///     Compiles the test for a filter: reads the field of the entity at an index of a component array and compares it.
    /// </summary>
    /// <exception cref="ValueFilterException">If the operator or the value does not fit the kind of the field.</exception>
    private static Func<Array, int, bool> Build(Type component, FieldInfo[] chain, ValueKind kind, Type fieldType, ValueFilter filter)
    {
        var op = filter.Operator;
        var array = Expression.Parameter(typeof(Array), "array");
        var index = Expression.Parameter(typeof(int), "index");

        Expression value = Expression.ArrayAccess(Expression.Convert(array, component.MakeArrayType()), index);
        foreach (var field in chain)
        {
            value = Expression.Field(value, field);
        }

        switch (kind)
        {
            case ValueKind.Number:
                Require(op, OrderOperators.Concat(EqualityOperators), filter);
                var number = ParseNumber(filter.Value, filter);
                return Compile<double>(Expression.Convert(value, typeof(double)), array, index, operand => CompareNumbers(operand, op, number));

            case ValueKind.Boolean:
                Require(op, EqualityOperators, filter);
                if (!bool.TryParse(filter.Value, out var flag))
                {
                    throw new ValueFilterException($"'{filter.Value}' is not true or false.");
                }

                return Compile<bool>(value, array, index, operand => (operand == flag) == (op == Equal));

            case ValueKind.Enum:
                Require(op, EqualityOperators, filter);
                var expected = ParseEnum(fieldType, filter.Value);
                return Compile<long>(Expression.Convert(Expression.Convert(value, Enum.GetUnderlyingType(fieldType)), typeof(long)),
                    array, index, operand => (operand == expected) == (op == Equal));

            default:
                Require(op, EqualityOperators.Append(Contains), filter);
                var text = filter.Value;
                return Compile<string?>(value, array, index, operand => CompareText(operand ?? string.Empty, op, text));
        }
    }

    /// <summary>
    ///     Compiles the read of a field into a delegate and wraps it with the comparison, so the expression tree is only built once.
    /// </summary>
    private static Func<Array, int, bool> Compile<T>(Expression read, ParameterExpression array, ParameterExpression index, Func<T, bool> test)
    {
        var reader = Expression.Lambda<Func<Array, int, T>>(read, array, index).Compile();
        return (items, position) => test(reader(items, position));
    }

    /// <summary>
    ///     Throws if an operator is not allowed for a kind of field.
    /// </summary>
    private static void Require(string op, IEnumerable<string> allowed, ValueFilter filter)
    {
        if (!allowed.Contains(op))
        {
            throw new ValueFilterException($"'{op}' does not work with {filter.Path}. Use {string.Join(", ", allowed)}.");
        }
    }

    /// <summary>
    ///     Reads the number of a filter independent of the culture.
    /// </summary>
    private static double ParseNumber(string text, ValueFilter filter)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        throw new ValueFilterException($"'{text}' is not a number, which {filter.Path} needs.");
    }

    /// <summary>
    ///     Reads the name or number of an enum member of a filter, ignoring case.
    /// </summary>
    private static long ParseEnum(Type type, string text)
    {
        try
        {
            return Convert.ToInt64(Enum.Parse(type, text, true), CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is ArgumentException or OverflowException)
        {
            throw new ValueFilterException($"'{text}' is not a member of {ObjectInspector.FriendlyName(type)}. Known: {string.Join(", ", Enum.GetNames(type))}.");
        }
    }

    /// <summary>
    ///     Applies a comparison operator to numbers.
    /// </summary>
    private static bool CompareNumbers(double value, string op, double expected)
    {
        return op switch
        {
            "<" => value < expected,
            "<=" => value <= expected,
            ">" => value > expected,
            ">=" => value >= expected,
            Equal => value == expected,
            _ => value != expected
        };
    }

    /// <summary>
    ///     Applies <c>contains</c> (ignoring case), <c>==</c> or <c>!=</c> to texts.
    /// </summary>
    private static bool CompareText(string value, string op, string expected)
    {
        return op switch
        {
            Contains => value.Contains(expected, StringComparison.OrdinalIgnoreCase),
            Equal => string.Equals(value, expected, StringComparison.Ordinal),
            _ => !string.Equals(value, expected, StringComparison.Ordinal)
        };
    }
}
