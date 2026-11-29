namespace Arch.Extended.Inspector.Entities;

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
