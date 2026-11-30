using System.Reflection;
using System.Text;

namespace Arch.System;

/// <summary>
///     The <see cref="SystemOrdering{T}"/> struct
///     is a small builder to state in which order a system runs relative to others inside a <see cref="Group{T}"/>.
///     The ordering is resolved once, during <see cref="Group{T}.Initialize"/>.
/// </summary>
/// <remarks>
///     <b>How the pieces fit together.</b> Every call to <see cref="After{TOther}"/> or <see cref="Before{TOther}"/> hands the group an <see cref="OrderConstraint"/>.
///     The <see cref="UpdateAfterAttribute"/> and <see cref="UpdateBeforeAttribute"/> on a system type produce the same constraints, read by <see cref="SystemSorter"/>.
///     When the group resolves its order it passes all of them to <see cref="SystemSorter.Sort"/>, which returns the new order of the systems.
/// </remarks>
/// <example>
///     <code>group.Order&lt;MovementSystem&gt;().After&lt;InputSystem&gt;().Before&lt;RenderSystem&gt;();</code>
/// </example>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public readonly struct SystemOrdering<T>
{
    private readonly Group<T> _group;
    private readonly Type _system;

    internal SystemOrdering(Group<T> group, Type system)
    {
        _group = group;
        _system = system;
    }

    /// <summary>
    ///     Makes the system run after all systems of the passed type.
    /// </summary>
    /// <typeparam name="TOther">The type of the systems it runs after.</typeparam>
    /// <returns>The same <see cref="SystemOrdering{T}"/>.</returns>
    public SystemOrdering<T> After<TOther>() where TOther : ISystem<T>
    {
        return After(typeof(TOther));
    }

    /// <summary>
    ///     Makes the system run after all systems of the passed type.
    /// </summary>
    /// <param name="other">The type of the systems it runs after.</param>
    /// <returns>The same <see cref="SystemOrdering{T}"/>.</returns>
    public SystemOrdering<T> After(Type other)
    {
        _group.AddConstraint(new OrderConstraint(other, _system));
        return this;
    }

    /// <summary>
    ///     Makes the system run before all systems of the passed type.
    /// </summary>
    /// <typeparam name="TOther">The type of the systems it runs before.</typeparam>
    /// <returns>The same <see cref="SystemOrdering{T}"/>.</returns>
    public SystemOrdering<T> Before<TOther>() where TOther : ISystem<T>
    {
        return Before(typeof(TOther));
    }

    /// <summary>
    ///     Makes the system run before all systems of the passed type.
    /// </summary>
    /// <param name="other">The type of the systems it runs before.</param>
    /// <returns>The same <see cref="SystemOrdering{T}"/>.</returns>
    public SystemOrdering<T> Before(Type other)
    {
        _group.AddConstraint(new OrderConstraint(_system, other));
        return this;
    }
}


/// <summary>
///     The <see cref="OrderConstraint"/> struct
///     states that all systems of one type must run before all systems of another type.
/// </summary>
internal readonly struct OrderConstraint
{
    /// <summary>
    ///     The type of the systems that run first.
    /// </summary>
    public readonly Type First;

    /// <summary>
    ///     The type of the systems that run afterwards.
    /// </summary>
    public readonly Type Second;

    /// <summary>
    ///     Creates a new <see cref="OrderConstraint"/>.
    /// </summary>
    /// <param name="first">The type of the systems that run first.</param>
    /// <param name="second">The type of the systems that run afterwards.</param>
    public OrderConstraint(Type first, Type second)
    {
        First = first;
        Second = second;
    }

    /// <summary>
    ///     Checks if this constraint says that a system has to run before another one.
    ///     Derived systems count as the type they derive from.
    /// </summary>
    /// <param name="first">The type of the system that would run first.</param>
    /// <param name="second">The type of the system that would run afterwards.</param>
    /// <returns>True if <paramref name="first"/> has to run before <paramref name="second"/>.</returns>
    public bool Requires(Type first, Type second)
    {
        return First.IsAssignableFrom(first) && Second.IsAssignableFrom(second);
    }
}

/// <summary>
///     The <see cref="SystemSorter"/> class
///     brings systems into an order that satisfies all <see cref="OrderConstraint"/>s.
///     Whenever several systems could run next, the one that was added first runs first, so the result is deterministic.
///     It is a topological sort that picks the lowest index every time, which costs quadratic time in the amount of systems, in return for keeping the added order as far as possible.
///     That is fine since it only runs when systems or orderings change, never while updating.
/// </summary>
internal static class SystemSorter
{
    /// <summary>
    ///     Reads the <see cref="UpdateAfterAttribute"/>s and <see cref="UpdateBeforeAttribute"/>s of a system type and appends them as constraints.
    /// </summary>
    /// <param name="systemType">The type of the system.</param>
    /// <param name="constraints">The list the found <see cref="OrderConstraint"/>s are appended to.</param>
    public static void AppendAttributeConstraints(Type systemType, List<OrderConstraint> constraints)
    {
        foreach (var attribute in systemType.GetCustomAttributes<UpdateAfterAttribute>(false))
        {
            constraints.Add(new OrderConstraint(attribute.SystemType, systemType));
        }

        foreach (var attribute in systemType.GetCustomAttributes<UpdateBeforeAttribute>(false))
        {
            constraints.Add(new OrderConstraint(systemType, attribute.SystemType));
        }
    }

    /// <summary>
    ///     Calculates the order in which systems have to run.
    /// </summary>
    /// <param name="groupName">The name of the group, used in the error message.</param>
    /// <param name="systemTypes">The types of the systems, in the order they were added.</param>
    /// <param name="constraints">The <see cref="OrderConstraint"/>s to satisfy.</param>
    /// <returns>The indices into <paramref name="systemTypes"/>, in the order the systems have to run.</returns>
    /// <exception cref="InvalidOperationException">If the constraints contradict each other.</exception>
    public static int[] Sort(string groupName, IReadOnlyList<Type> systemTypes, IReadOnlyList<OrderConstraint> constraints)
    {
        var count = systemTypes.Count;
        var (successors, incoming) = BuildGraph(systemTypes, constraints);

        var order = new int[count];
        var placed = new bool[count];
        for (var position = 0; position < count; position++)
        {
            var next = FindFirstWithoutPredecessors(placed, incoming);
            if (next < 0)
            {
                throw new InvalidOperationException(DescribeCycle(groupName, systemTypes, placed));
            }

            placed[next] = true;
            order[position] = next;

            var following = successors[next];
            if (following is null)
            {
                continue;
            }

            foreach (var successor in following)
            {
                incoming[successor]--;
            }
        }

        return order;
    }

    /// <summary>
    ///     Turns the constraints, which are stated for types, into edges between the systems they apply to.
    /// </summary>
    /// <returns>For every system the systems that have to run after it, and for every system how many have to run before it.</returns>
    private static (List<int>?[] Successors, int[] Incoming) BuildGraph(IReadOnlyList<Type> systemTypes, IReadOnlyList<OrderConstraint> constraints)
    {
        var count = systemTypes.Count;
        var successors = new List<int>?[count];
        var incoming = new int[count];

        foreach (var constraint in constraints)
        {
            for (var first = 0; first < count; first++)
            {
                for (var second = 0; second < count; second++)
                {
                    if (first == second || !constraint.Requires(systemTypes[first], systemTypes[second]))
                    {
                        continue;
                    }

                    (successors[first] ??= new List<int>()).Add(second);
                    incoming[second]++;
                }
            }
        }

        return (successors, incoming);
    }

    /// <summary>
    ///     Finds the system that was added first of all that are not placed and wait for no other system.
    /// </summary>
    /// <returns>The index of the system, or -1 if every remaining system waits for another one, which means the constraints contain a cycle.</returns>
    private static int FindFirstWithoutPredecessors(bool[] placed, int[] incoming)
    {
        for (var index = 0; index < placed.Length; index++)
        {
            if (!placed[index] && incoming[index] == 0)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    ///     Writes the error message of a cycle, which names the systems that could not be placed.
    /// </summary>
    private static string DescribeCycle(string groupName, IReadOnlyList<Type> systemTypes, bool[] placed)
    {
        var builder = new StringBuilder($"The system ordering of group '{groupName}' contains a cycle involving: ");
        var separator = string.Empty;
        for (var index = 0; index < systemTypes.Count; index++)
        {
            if (placed[index])
            {
                continue;
            }

            builder.Append(separator).Append(systemTypes[index].Name);
            separator = ", ";
        }

        return builder.ToString();
    }
}
