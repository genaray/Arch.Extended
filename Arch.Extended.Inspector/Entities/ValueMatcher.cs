using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Arch.Core;

namespace Arch.Extended.Inspector.Entities;

/// <summary>
///     The <see cref="ValueMatcher"/> class
///     checks a <see cref="ValueFilter"/> against the entities of one archetype.
/// </summary>
/// <remarks>
///     Reading a field of every entity by reflection would be slow, so the access is compiled once per filter and type.
///     Filtering by values still reads every entity it has to look at, which is why <see cref="EntityQuery.MaxScanned"/> exists.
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
