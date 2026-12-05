using System.Collections;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Arch.System.SourceGenerator;

// The models are plain records of strings, numbers and EquatableArrays. They hold no symbols or syntax, which lets the incremental
// generator compare two runs by value and skip the generation of every type whose models did not change.
// They are ordered like the flow: a SystemModel holds a TypeModel and the QueryModels, a QueryModel holds its ParameterModels.

/// <summary>
///     The <see cref="SystemModel"/> record
///     bundles everything that is generated into one file, which are all query methods of one type.
/// </summary>
/// <param name="Type">The type containing the query methods.</param>
/// <param name="Queries">The query methods which are generated, in the order they were declared in. Methods with errors are not part of it.</param>
/// <param name="Diagnostics">All problems found with the type and its methods.</param>
internal sealed record SystemModel(TypeModel Type, EquatableArray<QueryModel> Queries, EquatableArray<DiagnosticModel> Diagnostics);

/// <summary>
///     The <see cref="QueryMethodModel"/> record
///     is what the parser finds for one query method, before the methods of a type are put together to a <see cref="SystemModel"/>.
/// </summary>
/// <param name="Type">The type containing the method.</param>
/// <param name="Query">The query method.</param>
/// <param name="Diagnostics">The problems found with the method.</param>
internal sealed record QueryMethodModel(TypeModel Type, QueryModel Query, EquatableArray<DiagnosticModel> Diagnostics);

/// <summary>
///     The <see cref="TypeModel"/> record
///     describes the type that contains query methods, enough to write a partial declaration of it.
/// </summary>
/// <param name="Namespace">The namespace, <see langword="null"/> for the global namespace.</param>
/// <param name="Scopes">The declarations of the type and all types it is nested in, outermost first.</param>
/// <param name="IsPartial">If every declaration of the type and of the types around it is partial.</param>
/// <param name="System">What is known about the type as a system, <see langword="null"/> if it does not derive from <c>BaseSystem</c>.</param>
internal sealed record TypeModel(string? Namespace, EquatableArray<TypeScope> Scopes, bool IsPartial, SystemInfo? System)
{
    /// <summary>
    ///     Identifies the type, used to collect the query methods of all partial declarations.
    /// </summary>
    public string Key => $"{Namespace}|{TypeName}";

    /// <summary>
    ///     The name of the type including the types around it, for example <c>Outer.Inner&lt;T&gt;</c>.
    /// </summary>
    public string TypeName => string.Join(".", Scopes.Select(scope => scope.Name));

    /// <summary>
    ///     The name of the type as it is written in a message.
    /// </summary>
    public string DisplayName => Namespace is null ? TypeName : $"{Namespace}.{TypeName}";

    /// <summary>
    ///     A name for the generated file.
    /// </summary>
    public string HintName => $"{DisplayName.Replace('<', '{').Replace('>', '}').Replace(",", "_").Replace(" ", string.Empty)}.g.cs";
}

/// <summary>
///     The <see cref="TypeScope"/> record
///     is the declaration of one type, without its members.
/// </summary>
/// <param name="Keyword">What kind of type it is, for example <c>class</c> or <c>record struct</c>.</param>
/// <param name="Name">The name including its type parameters, for example <c>Inner&lt;T&gt;</c>.</param>
internal sealed record TypeScope(string Keyword, string Name)
{
    /// <summary>
    ///     The declaration as it is written in code.
    /// </summary>
    public string Declaration => $"{Keyword} {Name}";
}

/// <summary>
///     The <see cref="SystemInfo"/> record
///     describes what a type that derives from <c>BaseSystem</c> looks like, which decides what is generated for it.
/// </summary>
/// <param name="DataType">The fully qualified type the system passes to its phases, the second type argument of <c>BaseSystem</c>.</param>
/// <param name="IsSealed">If the type is sealed.</param>
/// <param name="OverridesBeforeUpdate">If the type or one of its bases overrides <c>BeforeUpdate</c>, ignoring generated code.</param>
/// <param name="OverridesUpdate">If the type or one of its bases overrides <c>Update</c>, ignoring generated code.</param>
/// <param name="OverridesAfterUpdate">If the type or one of its bases overrides <c>AfterUpdate</c>, ignoring generated code.</param>
/// <param name="BaseHasQueries">If a base type between this type and <c>BaseSystem</c> has query methods, and therefore generated members this type has to extend.</param>
internal sealed record SystemInfo(
    string DataType,
    bool IsSealed,
    bool OverridesBeforeUpdate,
    bool OverridesUpdate,
    bool OverridesAfterUpdate,
    bool BaseHasQueries)
{
    /// <summary>
    ///     If any phase method was written by hand, so the system does something the generator can not know about.
    /// </summary>
    public bool OverridesAnyPhase => OverridesBeforeUpdate || OverridesUpdate || OverridesAfterUpdate;

    /// <summary>
    ///     If a phase method was written by hand, the generated code does not override it.
    /// </summary>
    /// <param name="phase">The phase.</param>
    /// <returns>True if the phase method is overridden by hand.</returns>
    public bool Overrides(QueryPhase phase)
    {
        return phase switch
        {
            QueryPhase.BeforeUpdate => OverridesBeforeUpdate,
            QueryPhase.Update => OverridesUpdate,
            _ => OverridesAfterUpdate
        };
    }
}

/// <summary>
///     The <see cref="QueryModel"/> record
///     describes one method marked with the query attribute.
/// </summary>
/// <param name="MethodName">The name of the method.</param>
/// <param name="IsStatic">If the method is static.</param>
/// <param name="IsParallel">If the query runs on several threads.</param>
/// <param name="IsStructural">If the query method may add, remove and destroy entities while it iterates, which makes the generated code iterate with a <c>StructuralPass</c>.</param>
/// <param name="Phase">The phase in which a generated system runs the query.</param>
/// <param name="Order">The order inside of the phase.</param>
/// <param name="AutoRun">If a generated system runs the query on its own.</param>
/// <param name="Parameters">All parameters of the method, in order.</param>
/// <param name="All">The component types an entity needs, from the parameters and the all attributes.</param>
/// <param name="Any">The component types of which an entity needs at least one.</param>
/// <param name="None">The component types an entity must not have.</param>
/// <param name="Exclusive">The component types an entity has exclusively.</param>
/// <param name="MakesStructuralChanges">If the method, or a method it calls, changes the structure of the world directly.</param>
/// <param name="Location">Where the method is declared.</param>
internal sealed record QueryModel(
    string MethodName,
    bool IsStatic,
    bool IsParallel,
    bool IsStructural,
    QueryPhase Phase,
    int Order,
    bool AutoRun,
    EquatableArray<ParameterModel> Parameters,
    EquatableArray<string> All,
    EquatableArray<string> Any,
    EquatableArray<string> None,
    EquatableArray<string> Exclusive,
    bool MakesStructuralChanges,
    LocationInfo? Location)
{
    /// <summary>
    ///     The parameters that are passed in from the outside.
    /// </summary>
    public IEnumerable<ParameterModel> DataParameters => Parameters.Where(parameter => parameter.Role == ParameterRole.Data);

    /// <summary>
    ///     The parameters which are components of the iterated entity.
    /// </summary>
    public IEnumerable<ParameterModel> ComponentParameters => Parameters.Where(parameter => parameter.Role == ParameterRole.Component);

    /// <summary>
    ///     The components the method writes to, which are the ones passed by <c>ref</c>.
    ///     A structural query carries their last values over to the new row of an entity the method moved, the others can not have changed.
    /// </summary>
    public IEnumerable<ParameterModel> CarriedComponentParameters => ComponentParameters.Where(parameter => parameter.RefKind == RefKind.Ref);

    /// <summary>
    ///     The parameter which receives the command buffer of the system, if there is one.
    /// </summary>
    public ParameterModel? BufferParameter => Parameters.FirstOrDefault(parameter => parameter.Role == ParameterRole.Buffer);

    /// <summary>
    ///     The parameter which receives the iterated entity, if there is one.
    /// </summary>
    public ParameterModel? EntityParameter => Parameters.FirstOrDefault(parameter => parameter.Role == ParameterRole.Entity);

    /// <summary>
    ///     Identifies methods that would generate the same query method, because they share a name and their data parameters.
    /// </summary>
    public string SignatureKey => $"{MethodName}({string.Join(",", DataParameters.Select(parameter => parameter.Modifier + parameter.DisplayType))})";

    /// <summary>
    ///     Checks if a generated system can run this query, which needs it to ask for nothing but the data the system passes to every phase.
    /// </summary>
    /// <param name="dataType">The type the system passes to its phase methods.</param>
    /// <returns>True if the query can be called with the phase data.</returns>
    public bool CanRunWith(string dataType)
    {
        return DataParameters.All(parameter => parameter.RefKind is RefKind.None or RefKind.In && parameter.DisplayType == dataType);
    }
}

/// <summary>
///     The phase of a system a query runs in, mirrors <c>Arch.System.SystemPhase</c> which this assembly can not reference.
/// </summary>
internal enum QueryPhase
{
    /// <summary>
    ///     Before the main update of the system.
    /// </summary>
    BeforeUpdate = 0,

    /// <summary>
    ///     The main update of the system.
    /// </summary>
    Update = 1,

    /// <summary>
    ///     After the main update of the system.
    /// </summary>
    AfterUpdate = 2
}

/// <summary>
///     The <see cref="ParameterModel"/> record
///     describes one parameter of a query method.
/// </summary>
/// <param name="Name">The name as it can be written in code, keywords are escaped.</param>
/// <param name="DisplayType">The fully qualified type including nullable annotations, used where the type is written in a signature.</param>
/// <param name="ClrType">The fully qualified type without nullable annotations, used in <c>typeof</c> and generic arguments.</param>
/// <param name="RefKind">How the parameter is passed.</param>
/// <param name="Role">What the parameter stands for.</param>
internal sealed record ParameterModel(string Name, string DisplayType, string ClrType, RefKind RefKind, ParameterRole Role)
{
    /// <summary>
    ///     The modifier in front of the parameter, including a trailing space if there is one.
    /// </summary>
    public string Modifier => RefKind switch
    {
        RefKind.Ref => "ref ",
        RefKind.In => "in ",
        RefKind.Out => "out ",
        _ => string.Empty
    };

    /// <summary>
    ///     The parameter as it is written in a signature.
    /// </summary>
    public string Declaration => $"{Modifier}{DisplayType} {Name}";
}

/// <summary>
///     What a parameter of a query method stands for.
/// </summary>
internal enum ParameterRole
{
    /// <summary>
    ///     A component of the iterated entity.
    /// </summary>
    Component,

    /// <summary>
    ///     The iterated entity itself.
    /// </summary>
    Entity,

    /// <summary>
    ///     A value that is passed to the query method from the outside, marked with the data attribute.
    /// </summary>
    Data,

    /// <summary>
    ///     The command buffer of the system, which the generated code provides to query methods of systems.
    /// </summary>
    Buffer
}

/// <summary>
///     The <see cref="DiagnosticModel"/> record
///     stores a problem the parser found, so it is reported when the source is generated.
/// </summary>
/// <param name="Id">The id of the <see cref="DiagnosticDescriptor"/>, see <see cref="Descriptors"/>.</param>
/// <param name="Location">Where the problem is.</param>
/// <param name="Arguments">The values filled into the message.</param>
internal sealed record DiagnosticModel(string Id, LocationInfo? Location, EquatableArray<string> Arguments)
{
    /// <summary>
    ///     Creates the <see cref="DiagnosticModel"/> of a problem.
    /// </summary>
    /// <param name="id">The id of the <see cref="DiagnosticDescriptor"/>.</param>
    /// <param name="location">Where the problem is.</param>
    /// <param name="arguments">The values filled into the message of the descriptor.</param>
    /// <returns>The new <see cref="DiagnosticModel"/>.</returns>
    public static DiagnosticModel Create(string id, LocationInfo? location, params string[] arguments)
    {
        return new DiagnosticModel(id, location, arguments.ToEquatableArray());
    }
}

/// <summary>
///     The <see cref="LocationInfo"/> record
///     stores a source location by value, so it can travel through the incremental pipeline without keeping syntax trees alive.
/// </summary>
internal sealed record LocationInfo(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    /// <summary>
    ///     Creates a <see cref="LocationInfo"/> of a <see cref="Location"/>.
    /// </summary>
    /// <param name="location">The <see cref="Location"/>.</param>
    /// <returns>The <see cref="LocationInfo"/>, or <see langword="null"/> if the location is not in source.</returns>
    public static LocationInfo? From(Location location)
    {
        if (location.SourceTree is null)
        {
            return null;
        }

        return new LocationInfo(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span);
    }

    /// <summary>
    ///     Converts this <see cref="LocationInfo"/> back to a <see cref="Location"/>.
    /// </summary>
    /// <returns>The <see cref="Location"/>.</returns>
    public Location ToLocation()
    {
        return Location.Create(FilePath, Span, LineSpan);
    }
}

/// <summary>
///     The <see cref="EquatableArray{T}"/> struct
///     wraps an array and compares it by its content, which the incremental generator needs to notice that nothing changed between two runs.
/// </summary>
/// <typeparam name="T">The element type, which has to be comparable by value.</typeparam>
internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IReadOnlyList<T> where T : IEquatable<T>
{
    private readonly T[]? _items;

    /// <summary>
    ///     Creates a new <see cref="EquatableArray{T}"/>.
    /// </summary>
    /// <param name="items">The elements, the array is not copied.</param>
    public EquatableArray(T[] items)
    {
        _items = items;
    }

    /// <summary>
    ///     The amount of elements.
    /// </summary>
    public int Count => _items?.Length ?? 0;

    /// <inheritdoc />
    public T this[int index] => _items![index];

    /// <inheritdoc />
    public bool Equals(EquatableArray<T> other)
    {
        if (ReferenceEquals(_items, other._items))
        {
            return true;
        }

        if (_items is null || other._items is null || _items.Length != other._items.Length)
        {
            return false;
        }

        for (var index = 0; index < _items.Length; index++)
        {
            if (!_items[index].Equals(other._items[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is EquatableArray<T> other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        if (_items is null)
        {
            return 0;
        }

        var hash = 17;
        foreach (var item in _items)
        {
            hash = unchecked(hash * 31 + item.GetHashCode());
        }

        return hash;
    }

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator()
    {
        return ((IEnumerable<T>)(_items ?? Array.Empty<T>())).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

/// <summary>
///     Creates <see cref="EquatableArray{T}"/>s.
/// </summary>
internal static class EquatableArray
{
    /// <summary>
    ///     Copies a sequence into an <see cref="EquatableArray{T}"/>.
    /// </summary>
    /// <param name="items">The elements.</param>
    /// <typeparam name="T">The element type.</typeparam>
    /// <returns>The new <see cref="EquatableArray{T}"/>.</returns>
    public static EquatableArray<T> ToEquatableArray<T>(this IEnumerable<T> items) where T : IEquatable<T>
    {
        return new EquatableArray<T>(items.ToArray());
    }
}
