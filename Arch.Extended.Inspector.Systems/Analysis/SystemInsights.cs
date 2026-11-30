using Arch.Extended.Inspector.Cache;
using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="SystemInsights"/> class
///     joins the structure of the systems, what they measured and the memory layout of the world to <see cref="SystemInsight"/>s.
/// </summary>
public static class SystemInsights
{
    private const double NanosecondsPerTick = 100d;
    private const double BytesPerGigabyte = 1e9;

    /// <summary>
    ///     Computes an insight for every system that declared what it touches and ran at least once.
    /// </summary>
    /// <param name="root">The <see cref="SystemNode"/> describing the systems.</param>
    /// <param name="timings">The <see cref="SystemTiming"/>s measured by a <see cref="SystemProfiler{T}"/>.</param>
    /// <param name="snapshot">The <see cref="WorldSnapshot"/> the systems work on.</param>
    /// <param name="estimator">The <see cref="QueryMemoryEstimator"/>, or <c>null</c> for the default one.</param>
    /// <returns>The insights, the slowest system per entity first.</returns>
    public static IReadOnlyList<SystemInsight> Compute(
        SystemNode root,
        IReadOnlyList<SystemTiming> timings,
        WorldSnapshot snapshot,
        QueryMemoryEstimator? estimator = null)
    {
        estimator ??= new QueryMemoryEstimator();
        var updates = timings
            .Where(timing => timing.Phase == SystemPhase.Update && timing.Count > 0)
            .GroupBy(timing => timing.Name)
            .ToDictionary(group => group.Key, group => group.First());

        var insights = new List<SystemInsight>();
        foreach (var node in root.Flatten())
        {
            var insight = TryCompute(node, updates, snapshot, estimator);
            if (insight is not null)
            {
                insights.Add(insight);
            }
        }

        return insights.OrderByDescending(insight => insight.NanosecondsPerEntity).ToArray();
    }

    /// <summary>
    ///     Computes the insight of one node, <c>null</c> if it is not a plain system, did not declare what it touches, did not run, or no entity has the components it touches.
    /// </summary>
    private static SystemInsight? TryCompute(
        SystemNode node,
        IReadOnlyDictionary<string, SystemTiming> updates,
        WorldSnapshot snapshot,
        QueryMemoryEstimator estimator)
    {
        if (node.Kind != SystemKind.System || node.Access is null || node.Access.IsExclusive)
        {
            return null;
        }

        var touched = node.Access.Touched;
        if (touched.Count == 0 || !updates.TryGetValue(node.Name, out var timing) || timing.Mean <= TimeSpan.Zero)
        {
            return null;
        }

        var estimate = estimator.Estimate(snapshot, new ComponentFilter(all: touched), touched);
        if (estimate.MatchedEntityCount == 0)
        {
            return null;
        }

        return new SystemInsight(
            node.Name,
            estimate.MatchedEntityCount,
            estimate.TotalBytes,
            estimate.Level,
            timing.Mean,
            timing.Mean.Ticks * NanosecondsPerTick / estimate.MatchedEntityCount,
            estimate.TotalBytes / timing.Mean.TotalSeconds / BytesPerGigabyte);
    }
}

/// <summary>
///     The <see cref="SystemInsight"/> record
///     puts the time a system takes into relation to the data it works on.
/// </summary>
/// <remarks>
///     It assumes that the system touches every entity which has all the components it declared exactly once per update.
///     A system with several queries or with <c>Any</c> and <c>None</c> filters is therefore only approximated.
/// </remarks>
/// <param name="Name">The name of the system.</param>
/// <param name="Entities">The amount of entities that have all declared components.</param>
/// <param name="BytesTouched">The bytes of the declared components of those entities.</param>
/// <param name="WorkingSet">The smallest <see cref="CacheLevel"/> that holds <see cref="BytesTouched"/>.</param>
/// <param name="Mean">The average duration of the update.</param>
/// <param name="NanosecondsPerEntity">How long the system spends per entity on average. The fairest number to compare systems and versions of a system.</param>
/// <param name="GigabytesPerSecond">How fast the data is processed, in 10^9 bytes per second.</param>
public sealed record SystemInsight(
    string Name,
    long Entities,
    long BytesTouched,
    CacheLevel WorkingSet,
    TimeSpan Mean,
    double NanosecondsPerEntity,
    double GigabytesPerSecond);
