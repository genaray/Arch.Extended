using Arch.Core;

namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="ComponentFilter"/> class
///     selects archetypes of a <see cref="WorldSnapshot"/> the same way an Arch query does.
/// </summary>
public sealed class ComponentFilter
{
    private static readonly Type[] NoTypes = Array.Empty<Type>();

    /// <summary>
    ///     Creates a new <see cref="ComponentFilter"/>.
    /// </summary>
    /// <param name="all">Archetypes must have all of these components.</param>
    /// <param name="any">Archetypes must have at least one of these components, if any are given.</param>
    /// <param name="none">Archetypes must have none of these components.</param>
    /// <param name="exclusive">Archetypes must have exactly these components, if any are given.</param>
    public ComponentFilter(
        IReadOnlyCollection<Type>? all = null,
        IReadOnlyCollection<Type>? any = null,
        IReadOnlyCollection<Type>? none = null,
        IReadOnlyCollection<Type>? exclusive = null)
    {
        All = all ?? NoTypes;
        Any = any ?? NoTypes;
        None = none ?? NoTypes;
        Exclusive = exclusive ?? NoTypes;
    }

    /// <summary>
    ///     Archetypes must have all of these components.
    /// </summary>
    public IReadOnlyCollection<Type> All { get; }

    /// <summary>
    ///     Archetypes must have at least one of these components, if any are given.
    /// </summary>
    public IReadOnlyCollection<Type> Any { get; }

    /// <summary>
    ///     Archetypes must have none of these components.
    /// </summary>
    public IReadOnlyCollection<Type> None { get; }

    /// <summary>
    ///     Archetypes must have exactly these components, if any are given.
    /// </summary>
    public IReadOnlyCollection<Type> Exclusive { get; }

    /// <summary>
    ///     Creates a <see cref="ComponentFilter"/> from an Arch <see cref="QueryDescription"/>.
    /// </summary>
    /// <param name="query">The <see cref="QueryDescription"/>.</param>
    /// <returns>The equivalent <see cref="ComponentFilter"/>.</returns>
    public static ComponentFilter From(in QueryDescription query)
    {
        return new ComponentFilter(
            ToTypes(query.All),
            ToTypes(query.Any),
            ToTypes(query.None),
            ToTypes(query.Exclusive));
    }

    /// <summary>
    ///     Checks if an archetype is selected by the filter.
    /// </summary>
    /// <param name="archetype">The <see cref="ArchetypeSnapshot"/>.</param>
    /// <returns><c>true</c> if it matches.</returns>
    public bool Matches(ArchetypeSnapshot archetype)
    {
        if (Exclusive.Count > 0)
        {
            // Exclusive archetypes have exactly the given components, so counting them is enough after checking that each is there.
            return archetype.Components.Count == Exclusive.Count && HasAll(archetype, Exclusive);
        }

        return HasAll(archetype, All) && HasAnyIfRequired(archetype, Any) && HasNone(archetype, None);
    }

    /// <summary>
    ///     Checks that the archetype has every one of the types.
    /// </summary>
    private static bool HasAll(ArchetypeSnapshot archetype, IReadOnlyCollection<Type> types)
    {
        foreach (var type in types)
        {
            if (!archetype.Has(type))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Checks that the archetype has one of the types, which is no restriction if none are given.
    /// </summary>
    private static bool HasAnyIfRequired(ArchetypeSnapshot archetype, IReadOnlyCollection<Type> types)
    {
        if (types.Count == 0)
        {
            return true;
        }

        foreach (var type in types)
        {
            if (archetype.Has(type))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Checks that the archetype has none of the types.
    /// </summary>
    private static bool HasNone(ArchetypeSnapshot archetype, IReadOnlyCollection<Type> types)
    {
        foreach (var type in types)
        {
            if (archetype.Has(type))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Lists the component types of an Arch signature.
    /// </summary>
    private static Type[] ToTypes(Signature signature)
    {
        var components = signature.Components;
        var types = new Type[components.Length];

        for (var index = 0; index < components.Length; index++)
        {
            types[index] = components[index].Type;
        }

        return types;
    }
}
