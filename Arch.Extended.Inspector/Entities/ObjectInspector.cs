using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using Arch.Extended.Inspector.Layout;

namespace Arch.Extended.Inspector.Entities;

/// <summary>
///     The <see cref="ObjectInspector"/> class
///     turns the value of a component into an <see cref="InspectedValue"/> tree by reflection.
/// </summary>
/// <remarks>
///     Structs are opened up to a limit, because that is what components are made of. References to other objects, for example a texture, are named but never looked into:
///     reading an engine object by reflection is slow, can have side effects and has no end. The inspector is meant for debugging, it is not cheap and must not run every frame for every entity.
///     It relies on reflection and does not work with trimming or AOT.
///     How it fits together: <see cref="Inspect(string, object?)"/> looks at the runtime type of a value and picks the matching <see cref="ValueKind"/>. Structs and collections call it again for
///     their fields or items, one level deeper, until <see cref="MaxDepth"/> or <see cref="MaxItems"/> stop it. The result is a tree of <see cref="InspectedValue"/>s.
/// </remarks>
internal static class ObjectInspector
{
    /// <summary>
    ///     How many levels of structs are opened.
    /// </summary>
    public const int MaxDepth = 5;

    /// <summary>
    ///     How many items of a collection are shown.
    /// </summary>
    public const int MaxItems = 16;

    /// <summary>
    ///     How many characters of a text are shown.
    /// </summary>
    public const int MaxTextLength = 200;

    private const int MaxSummaryFields = 4;

    private static readonly ConcurrentDictionary<Type, FieldInfo[]> Fields = new();

    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(bool)] = "bool", [typeof(byte)] = "byte", [typeof(sbyte)] = "sbyte", [typeof(short)] = "short", [typeof(ushort)] = "ushort",
        [typeof(int)] = "int", [typeof(uint)] = "uint", [typeof(long)] = "long", [typeof(ulong)] = "ulong", [typeof(float)] = "float",
        [typeof(double)] = "double", [typeof(decimal)] = "decimal", [typeof(char)] = "char", [typeof(string)] = "string", [typeof(object)] = "object"
    };

    /// <summary>
    ///     Inspects a value.
    /// </summary>
    /// <param name="name">The name to give it.</param>
    /// <param name="value">The value, a struct is expected to be boxed.</param>
    /// <returns>The <see cref="InspectedValue"/>.</returns>
    public static InspectedValue Inspect(string name, object? value)
    {
        return Inspect(name, value, 0);
    }

    /// <summary>
    ///     Inspects a value at a depth of the tree, picking the <see cref="ValueKind"/> by its runtime type.
    /// </summary>
    /// <param name="name">The name to give it.</param>
    /// <param name="value">The value.</param>
    /// <param name="depth">How many structs were opened to get here.</param>
    /// <param name="declaredType">The type of the field or item that holds the value, used to describe a <c>null</c>.</param>
    private static InspectedValue Inspect(string name, object? value, int depth, Type? declaredType = null)
    {
        if (value is null)
        {
            // A null has no type of its own, the type the field was declared with is what the reader wants to know.
            return new InspectedValue(name, declaredType is null ? "null" : FriendlyName(declaredType), ValueKind.Null, "null");
        }

        var type = value.GetType();
        var typeName = FriendlyName(type);

        return value switch
        {
            bool flag => new InspectedValue(name, typeName, ValueKind.Boolean, flag ? "true" : "false"),
            string text => Text(name, typeName, text),
            char character => new InspectedValue(name, typeName, ValueKind.Text, $"'{character}'"),
            Enum member => new InspectedValue(name, typeName, ValueKind.Enum, $"{member} ({Convert.ToInt64(member, CultureInfo.InvariantCulture)})"),
            IntPtr pointer => new InspectedValue(name, typeName, ValueKind.Number, $"0x{pointer.ToInt64():X}"),
            UIntPtr pointer => new InspectedValue(name, typeName, ValueKind.Number, $"0x{pointer.ToUInt64():X}"),
            _ when type.IsPrimitive || value is decimal => new InspectedValue(name, typeName, ValueKind.Number, FormatNumber(value)),
            DateTime or DateTimeOffset or TimeSpan or Guid => new InspectedValue(name, typeName, ValueKind.Text, Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty),
            Array array => Collection(name, typeName, array, depth, type.GetElementType()),
            IList list => Collection(name, typeName, list, depth, null),
            _ when type.IsValueType => Struct(name, typeName, type, value, depth),
            _ => new InspectedValue(name, typeName, ValueKind.Reference, typeName)
        };
    }

    /// <summary>
    ///     Describes a string, cut to <see cref="MaxTextLength"/> characters.
    /// </summary>
    private static InspectedValue Text(string name, string typeName, string text)
    {
        var truncated = text.Length > MaxTextLength;
        return new InspectedValue(name, typeName, ValueKind.Text, truncated ? text.Substring(0, MaxTextLength) + "…" : text, null, truncated);
    }

    /// <summary>
    ///     Describes an array or list with its first <see cref="MaxItems"/> items. Enumerates only that far, so a huge or endless collection does not matter.
    /// </summary>
    /// <param name="name">The name to give it.</param>
    /// <param name="typeName">The type of the collection written the way it is in code.</param>
    /// <param name="items">The items.</param>
    /// <param name="depth">How many structs were opened to get here.</param>
    /// <param name="itemType">The element type of an array, used to describe <c>null</c> items. <c>null</c> for lists.</param>
    private static InspectedValue Collection(string name, string typeName, IEnumerable items, int depth, Type? itemType)
    {
        var count = items is ICollection collection ? collection.Count : -1;
        var children = new List<InspectedValue>();
        var truncated = false;
        var index = 0;

        foreach (var item in items)
        {
            if (index == MaxItems)
            {
                truncated = true;
                break;
            }

            children.Add(Inspect($"[{index}]", item, depth + 1, itemType));
            index++;
        }

        return new InspectedValue(name, typeName, ValueKind.Collection, count >= 0 ? $"{count} items" : $"{children.Count}+ items", children, truncated);
    }

    /// <summary>
    ///     Describes a struct by its fields, or by an ellipsis if <see cref="MaxDepth"/> is reached.
    /// </summary>
    private static InspectedValue Struct(string name, string typeName, Type type, object value, int depth)
    {
        if (depth >= MaxDepth)
        {
            return new InspectedValue(name, typeName, ValueKind.Struct, "…", null, true);
        }

        var children = new List<InspectedValue>();
        foreach (var field in FieldsOf(type))
        {
            children.Add(field.FieldType.IsPointer
                ? new InspectedValue(ComponentFields.DisplayName(field), FriendlyName(field.FieldType), ValueKind.Number, "pointer")
                : Inspect(ComponentFields.DisplayName(field), field.GetValue(value), depth + 1, field.FieldType));
        }

        return new InspectedValue(name, typeName, ValueKind.Struct, Summarize(children), children);
    }

    /// <summary>
    ///     A short text for a struct that fits into one line, for example <c>{ X: 1, Y: 2 }</c>.
    /// </summary>
    private static string Summarize(List<InspectedValue> fields)
    {
        if (fields.Count == 0)
        {
            return "{ }";
        }

        var builder = new StringBuilder("{ ");
        for (var index = 0; index < Math.Min(fields.Count, MaxSummaryFields); index++)
        {
            builder.Append(index == 0 ? string.Empty : ", ").Append(fields[index].Name).Append(": ").Append(fields[index].Kind is ValueKind.Struct or ValueKind.Collection ? "…" : fields[index].Text);
        }

        return builder.Append(fields.Count > MaxSummaryFields ? ", … }" : " }").ToString();
    }

    /// <summary>
    ///     The instance fields of a struct type, cached per type because reflection is slow.
    /// </summary>
    private static FieldInfo[] FieldsOf(Type type)
    {
        return Fields.GetOrAdd(type, key => key.GetFields(StructReflection.InstanceFields));
    }

    /// <summary>
    ///     Formats a number culture independently, floating point numbers in the shortest form that reads back to the same value.
    /// </summary>
    private static string FormatNumber(object value)
    {
        return value switch
        {
            float single => single.ToString("R", CultureInfo.InvariantCulture),
            double number => number.ToString("R", CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty
        };
    }

    /// <summary>
    ///     Writes a type the way it is written in code, <c>List&lt;int&gt;</c> and not <c>List`1</c>.
    /// </summary>
    /// <param name="type">The <see cref="Type"/>.</param>
    /// <returns>The name.</returns>
    public static string FriendlyName(Type type)
    {
        if (Keywords.TryGetValue(type, out var keyword))
        {
            return keyword;
        }

        if (type.IsArray)
        {
            return $"{FriendlyName(type.GetElementType()!)}[]";
        }

        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var name = type.Name.Substring(0, type.Name.IndexOf('`'));
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(FriendlyName))}>";
    }
}

/// <summary>
///     The <see cref="ValueKind"/> enum
///     tells what an <see cref="InspectedValue"/> is, so a viewer can show it the right way.
/// </summary>
public enum ValueKind
{
    /// <summary>
    ///     A reference that points nowhere.
    /// </summary>
    Null = 0,

    /// <summary>
    ///     A <see cref="bool"/>.
    /// </summary>
    Boolean = 1,

    /// <summary>
    ///     An integer or floating point number.
    /// </summary>
    Number = 2,

    /// <summary>
    ///     A string, a character or another value that is written as text, such as a date.
    /// </summary>
    Text = 3,

    /// <summary>
    ///     A member of an enumeration.
    /// </summary>
    Enum = 4,

    /// <summary>
    ///     A struct, its fields are the children.
    /// </summary>
    Struct = 5,

    /// <summary>
    ///     An array or a list, its items are the children.
    /// </summary>
    Collection = 6,

    /// <summary>
    ///     A reference to an object, which is not looked into.
    /// </summary>
    Reference = 7
}

/// <summary>
///     The <see cref="InspectedValue"/> record
///     is a value as it is shown to a person: its name, type, a text for it, and the parts it is made of.
/// </summary>
/// <param name="Name">The name of the field, or the index of a collection item.</param>
/// <param name="Type">The type, written the way it is in code, for example <c>float</c> or <c>List&lt;int&gt;</c>.</param>
/// <param name="Kind">The <see cref="ValueKind"/>.</param>
/// <param name="Text">The value as text, for a struct a short summary of its fields.</param>
/// <param name="Children">The fields of a struct or the items of a collection, <c>null</c> for anything else.</param>
/// <param name="Truncated">If something was left out, because it was too deep or too long.</param>
public sealed record InspectedValue(
    string Name,
    string Type,
    ValueKind Kind,
    string Text,
    IReadOnlyList<InspectedValue>? Children = null,
    bool Truncated = false);
