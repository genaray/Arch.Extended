using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="SystemTree"/> class
///     describes the structure of a <see cref="Group{T}"/> as <see cref="SystemNode"/>s.
/// </summary>
/// <remarks>
///     <see cref="Describe{T}"/> walks the group and its nested groups. Every system becomes a <see cref="SystemNode"/> with its <see cref="SystemKind"/>, and,
///     if it implements <see cref="IParallelSystem"/>, the components it declared as <see cref="SystemAccess"/>. The nodes are plain data: they do not reference the systems,
///     so the advisors and the dashboard can read them from any thread.
/// </remarks>
public static class SystemTree
{
    /// <summary>
    ///     Describes a group and everything inside of it. Does not run any system.
    /// </summary>
    /// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
    /// <param name="root">The <see cref="Group{T}"/>.</param>
    /// <returns>The <see cref="SystemNode"/> of the group.</returns>
    public static SystemNode Describe<T>(Group<T> root)
    {
        return DescribeSystem(root, parentIsParallel: false);
    }

    /// <summary>
    ///     Describes a system and, if it is a group, its children recursively.
    /// </summary>
    private static SystemNode DescribeSystem<T>(ISystem<T> system, bool parentIsParallel)
    {
        var access = DescribeAccess(system);
        var children = system is Group<T> group
            ? DescribeChildren(group)
            : Array.Empty<SystemNode>();

        return new SystemNode(
            SystemNames.Of(system),
            system.GetType(),
            KindOf(system),
            system is not IToggleableSystem toggleable || toggleable.Enabled,
            access,
            parentIsParallel && (access is null || access.IsExclusive),
            children);
    }

    /// <summary>
    ///     Describes the systems of a group. Children of a parallel group are marked if they would block it.
    /// </summary>
    private static SystemNode[] DescribeChildren<T>(Group<T> group)
    {
        var parentIsParallel = group is ParallelGroup<T>;
        return group.Select(system => DescribeSystem(system, parentIsParallel)).ToArray();
    }

    /// <summary>
    ///     Maps a system to its <see cref="SystemKind"/>. The order of the patterns matters, because the group types derive from <see cref="Group{T}"/>.
    /// </summary>
    private static SystemKind KindOf<T>(ISystem<T> system)
    {
        return system switch
        {
            ParallelGroup<T> => SystemKind.ParallelGroup,
            FixedStepGroup<T> => SystemKind.FixedStepGroup,
            Group<T> => SystemKind.Group,
            _ => SystemKind.System
        };
    }

    /// <summary>
    ///     Asks a system what it touches, <c>null</c> if it does not implement <see cref="IParallelSystem"/>.
    /// </summary>
    private static SystemAccess? DescribeAccess<T>(ISystem<T> system)
    {
        if (system is not IParallelSystem parallelSystem)
        {
            return null;
        }

        var access = new ComponentAccess();
        parallelSystem.DescribeAccess(access);
        return new SystemAccess(access.Reads.ToArray(), access.Writes.ToArray(), access.IsExclusive);
    }
}

/// <summary>
///     The <see cref="SystemNode"/> record
///     describes one system or group and everything inside of it.
/// </summary>
/// <param name="Name">The name, see <see cref="SystemNames"/>.</param>
/// <param name="SystemType">The type of the system or group.</param>
/// <param name="Kind">The <see cref="SystemKind"/>.</param>
/// <param name="Enabled">If it takes part in the update.</param>
/// <param name="Access">What it declared to touch, <c>null</c> if it can not say, which is the case for groups and systems without <c>IParallelSystem</c>.</param>
/// <param name="BlocksParallelism">If it sits in a parallel group but has to run alone, because it did not declare what it touches.</param>
/// <param name="Children">The systems of a group, in the order they run.</param>
public sealed record SystemNode(
    string Name,
    Type SystemType,
    SystemKind Kind,
    bool Enabled,
    SystemAccess? Access,
    bool BlocksParallelism,
    IReadOnlyList<SystemNode> Children)
{
    /// <summary>
    ///     Enumerates this node and all nodes below it, parents before their children.
    /// </summary>
    /// <returns>All nodes.</returns>
    public IEnumerable<SystemNode> Flatten()
    {
        yield return this;

        foreach (var child in Children)
        {
            foreach (var node in child.Flatten())
            {
                yield return node;
            }
        }
    }
}

/// <summary>
///     The <see cref="SystemKind"/> enum
///     tells what a <see cref="SystemNode"/> is.
/// </summary>
public enum SystemKind
{
    /// <summary>
    ///     A single system.
    /// </summary>
    System = 0,

    /// <summary>
    ///     A group which runs its systems one after another.
    /// </summary>
    Group = 1,

    /// <summary>
    ///     A group which runs systems that do not conflict at the same time.
    /// </summary>
    ParallelGroup = 2,

    /// <summary>
    ///     A group which runs its systems in fixed time steps.
    /// </summary>
    FixedStepGroup = 3
}

/// <summary>
///     The <see cref="SystemAccess"/> record
///     lists the components a system declared to read and write.
/// </summary>
/// <param name="Reads">The components the system reads.</param>
/// <param name="Writes">The components the system writes.</param>
/// <param name="IsExclusive">If the system did not declare what it touches and therefore has to be treated as touching everything.</param>
public sealed record SystemAccess(IReadOnlyList<Type> Reads, IReadOnlyList<Type> Writes, bool IsExclusive)
{
    /// <summary>
    ///     All components the system touches, read or written.
    /// </summary>
    public IReadOnlyList<Type> Touched => Reads.Concat(Writes).Distinct().ToArray();
}
