using System.Globalization;
using Arch.Extended.Inspector.Analysis;
using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="SystemAdvisor"/> class
///     runs a set of <see cref="ISystemRule"/>s over the systems and what was measured of them.
/// </summary>
/// <remarks>
///     <see cref="Analyze"/> wraps the structure (<see cref="SystemNode"/>) and the measurements (<see cref="SystemTiming"/>) into a <see cref="SystemAdvisorContext"/>,
///     lets every rule look at it, and sorts the <see cref="Finding"/>s. The rules of the built-in set follow below this class in this file, each one is a small check against the thresholds
///     of the <see cref="SystemAdvisorOptions"/>: <see cref="ExclusiveSystemRule"/>, <see cref="DominantSystemRule"/>, <see cref="UnstableSystemRule"/>, <see cref="AllocatingSystemRule"/> and <see cref="StructuralChangesRule"/>.
///     A custom <see cref="ISystemRule"/> is added by creating the advisor with <see cref="SystemAdvisor(IEnumerable{ISystemRule})"/>.
/// </remarks>
public sealed class SystemAdvisor
{
    private readonly IReadOnlyList<ISystemRule> _rules;

    /// <summary>
    ///     Creates a new <see cref="SystemAdvisor"/> with custom rules.
    /// </summary>
    /// <param name="rules">The rules to run.</param>
    public SystemAdvisor(IEnumerable<ISystemRule> rules)
    {
        _rules = rules.ToArray();
    }

    /// <summary>
    ///     Creates a <see cref="SystemAdvisor"/> with all built-in rules.
    /// </summary>
    /// <param name="options">The thresholds, or <c>null</c> for the defaults.</param>
    /// <returns>The new <see cref="SystemAdvisor"/>.</returns>
    public static SystemAdvisor CreateDefault(SystemAdvisorOptions? options = null)
    {
        options ??= new SystemAdvisorOptions();

        return new SystemAdvisor(new ISystemRule[]
        {
            new ExclusiveSystemRule(),
            new DominantSystemRule(options),
            new UnstableSystemRule(options),
            new AllocatingSystemRule(options),
            new StructuralChangesRule(options)
        });
    }

    /// <summary>
    ///     Checks the systems against all rules.
    /// </summary>
    /// <param name="root">The structure of the systems.</param>
    /// <param name="timings">What was measured, or <c>null</c> if nothing was.</param>
    /// <returns>The <see cref="Finding"/>s, warnings first, then ordered by rule and subject.</returns>
    public IReadOnlyList<Finding> Analyze(SystemNode root, IReadOnlyList<SystemTiming>? timings = null)
    {
        var context = new SystemAdvisorContext(root, timings ?? Array.Empty<SystemTiming>());

        return _rules
            .SelectMany(rule => rule.Evaluate(context))
            .OrderByDescending(finding => finding.Severity)
            .ThenBy(finding => finding.RuleId, StringComparer.Ordinal)
            .ThenBy(finding => finding.Subject, StringComparer.Ordinal)
            .ToArray();
    }
}

/// <summary>
///     The <see cref="SystemAdvisorOptions"/> class
///     holds the thresholds of the rules of the <see cref="SystemAdvisor"/>.
/// </summary>
public sealed class SystemAdvisorOptions
{
    /// <summary>
    ///     How often a system has to run before rules look at its timings.
    /// </summary>
    public int MinSamples { get; set; } = 10;

    /// <summary>
    ///     The share of all measured system time from which a single system is reported as dominant.
    ///     It has to be above one half, otherwise the heavier one of two evenly loaded systems would always be reported.
    /// </summary>
    public double DominanceRatio { get; set; } = 0.6;

    /// <summary>
    ///     A system is reported as unstable if its 99th percentile is this many times its median.
    /// </summary>
    public double SpikeRatio { get; set; } = 5;

    /// <summary>
    ///     Spikes shorter than this are not worth a report.
    /// </summary>
    public TimeSpan MinSpike { get; set; } = TimeSpan.FromMilliseconds(0.5);

    /// <summary>
    ///     How many bytes a system has to allocate per update on average before the advisor mentions it. The default is 1 KiB.
    ///     A system that allocates a little every frame fills the young generation, and every collection is a pause for the whole game.
    /// </summary>
    public long MinAllocationBytes { get; set; } = 1024;

    /// <summary>
    ///     How many bytes per update make the finding a warning instead of a hint. The default is 16 KiB.
    /// </summary>
    public long WarnAllocationBytes { get; set; } = 16 * 1024;

    /// <summary>
    ///     How many entities a system has to create, destroy or move per update on average before the advisor mentions it. The default is 100.
    /// </summary>
    public long MinChangesPerUpdate { get; set; } = 100;

    /// <summary>
    ///     How many changes per update make the finding a warning instead of a hint. The default is 2000.
    /// </summary>
    public long WarnChangesPerUpdate { get; set; } = 2000;
}

/// <summary>
///     The <see cref="SystemAdvisorContext"/> record
///     is everything an <see cref="ISystemRule"/> gets to look at.
/// </summary>
/// <param name="Root">The structure of the systems.</param>
/// <param name="Timings">What was measured, empty if nothing was.</param>
public sealed record SystemAdvisorContext(SystemNode Root, IReadOnlyList<SystemTiming> Timings)
{
    /// <summary>
    ///     The names of all groups. A group contains its systems and so has their time, allocations and changes, so rules leave groups out to not report the same thing twice.
    /// </summary>
    internal HashSet<string> GroupNames()
    {
        return new HashSet<string>(
            Root.Flatten().Where(node => node.Kind != SystemKind.System).Select(node => node.Name),
            StringComparer.Ordinal);
    }
}

/// <summary>
///     The <see cref="ISystemRule"/> interface
///     is implemented by every check of the <see cref="SystemAdvisor"/>.
/// </summary>
public interface ISystemRule
{
    /// <summary>
    ///     A stable id of the rule.
    /// </summary>
    string Id { get; }

    /// <summary>
    ///     Looks for problems in the systems.
    /// </summary>
    /// <param name="context">The <see cref="SystemAdvisorContext"/> to check.</param>
    /// <returns>All <see cref="Finding"/>s, none if the systems are fine.</returns>
    IEnumerable<Finding> Evaluate(SystemAdvisorContext context);
}

/// <summary>
///     The <see cref="ExclusiveSystemRule"/> class
///     reports systems inside a parallel group which did not declare what they touch.
///     Such a system runs alone, nothing else runs while it does.
/// </summary>
public sealed class ExclusiveSystemRule : ISystemRule
{
    /// <inheritdoc />
    public string Id => "ARCH-SYSTEM-EXCLUSIVE";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(SystemAdvisorContext context)
    {
        foreach (var node in context.Root.Flatten().Where(node => node.BlocksParallelism))
        {
            yield return new Finding(
                Id,
                FindingSeverity.Info,
                node.Name,
                $"{node.Name} sits in a parallel group but does not declare what it touches, so it runs alone and nothing else runs next to it.",
                node.Kind == SystemKind.System
                    ? "Implement the system with [Query] methods, which declare their access automatically, or override DescribeAccess to declare it."
                    : "Groups always run alone inside a parallel group. Put its systems directly into the parallel group instead.");
        }
    }
}

/// <summary>
///     The <see cref="DominantSystemRule"/> class
///     reports a single system that takes most of the time of all measured systems, which is where optimizing pays off.
/// </summary>
public sealed class DominantSystemRule : ISystemRule
{
    private readonly SystemAdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="DominantSystemRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="SystemAdvisorOptions"/>.</param>
    public DominantSystemRule(SystemAdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-SYSTEM-DOMINANT";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(SystemAdvisorContext context)
    {
        var groupNames = context.GroupNames();

        var systems = context.Timings
            .Where(timing => timing.Phase == SystemPhase.Update && timing.Count >= _options.MinSamples && !groupNames.Contains(timing.Name))
            .ToArray();

        var total = systems.Sum(timing => timing.Total.Ticks);
        if (systems.Length < 2 || total == 0)
        {
            yield break;
        }

        var heaviest = systems.OrderByDescending(timing => timing.Total).First();
        var share = (double)heaviest.Total.Ticks / total;
        if (share < _options.DominanceRatio)
        {
            yield break;
        }

        yield return new Finding(
            Id,
            FindingSeverity.Info,
            heaviest.Name,
            $"{heaviest.Name} takes {(share * 100).ToString("0", CultureInfo.InvariantCulture)}% of the measured system time, {heaviest.Mean.TotalMilliseconds:0.###} ms per update on average.",
            "Start optimizing here, everything else together takes less. Check its working set and memory layout with the world advisor.");
    }
}

/// <summary>
///     The <see cref="UnstableSystemRule"/> class
///     reports systems whose slowest updates are far slower than their typical ones, which shows as stutter.
/// </summary>
public sealed class UnstableSystemRule : ISystemRule
{
    private readonly SystemAdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="UnstableSystemRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="SystemAdvisorOptions"/>.</param>
    public UnstableSystemRule(SystemAdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-SYSTEM-UNSTABLE";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(SystemAdvisorContext context)
    {
        foreach (var timing in context.Timings)
        {
            if (timing.Phase != SystemPhase.Update
                || timing.Count < _options.MinSamples
                || timing.P99 < _options.MinSpike
                || timing.P50 <= TimeSpan.Zero
                || timing.P99.Ticks < timing.P50.Ticks * _options.SpikeRatio)
            {
                continue;
            }

            yield return new Finding(
                Id,
                FindingSeverity.Warning,
                timing.Name,
                $"{timing.Name} usually takes {timing.P50.TotalMilliseconds:0.###} ms, but one in a hundred updates takes {timing.P99.TotalMilliseconds:0.###} ms or more.",
                "Look for what only happens sometimes: garbage collections from allocations, structural changes such as spawning, or work that is done in bursts.");
        }
    }
}

/// <summary>
///     The <see cref="AllocatingSystemRule"/> class
///     reports systems that allocate memory on every update, which the garbage collector has to clean up later, and a collection stops the game.
/// </summary>
public sealed class AllocatingSystemRule : ISystemRule
{
    private readonly SystemAdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="AllocatingSystemRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="SystemAdvisorOptions"/>.</param>
    public AllocatingSystemRule(SystemAdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-SYSTEM-ALLOCATES";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(SystemAdvisorContext context)
    {
        var groupNames = context.GroupNames();

        foreach (var timing in context.Timings)
        {
            if (timing.Phase != SystemPhase.Update
                || timing.Runs.Measured < _options.MinSamples
                || timing.Runs.AllocatedMean < _options.MinAllocationBytes
                || groupNames.Contains(timing.Name))
            {
                continue;
            }

            var mean = (long)timing.Runs.AllocatedMean;
            var collections = timing.Runs.RunsWithCollection > 0
                ? $" The garbage collector ran during {timing.Runs.RunsWithCollection.ToString(CultureInfo.InvariantCulture)} of its {timing.Runs.Measured.ToString(CultureInfo.InvariantCulture)} updates."
                : string.Empty;

            yield return new Finding(
                Id,
                mean >= _options.WarnAllocationBytes ? FindingSeverity.Warning : FindingSeverity.Info,
                timing.Name,
                $"{timing.Name} allocates {ByteFormatter.Format(mean)} per update on average, {ByteFormatter.Format(timing.Runs.AllocatedMax)} at most.{collections}",
                "Look for new, LINQ, string building, boxing, lambdas that capture variables and foreach over interfaces in the update. Reuse buffers or keep them in fields.");
        }
    }
}

/// <summary>
///     The <see cref="StructuralChangesRule"/> class
///     reports systems that create, destroy or move many entities on every update. Each change copies the components of an entity between chunks,
///     which costs far more than reading or writing them.
/// </summary>
public sealed class StructuralChangesRule : ISystemRule
{
    private readonly SystemAdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="StructuralChangesRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="SystemAdvisorOptions"/>.</param>
    public StructuralChangesRule(SystemAdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-SYSTEM-CHURN";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(SystemAdvisorContext context)
    {
        var groupNames = context.GroupNames();

        foreach (var timing in context.Timings)
        {
            if (timing.Phase != SystemPhase.Update
                || timing.Runs.Measured < _options.MinSamples
                || timing.Runs.ChangesMean < _options.MinChangesPerUpdate
                || groupNames.Contains(timing.Name))
            {
                continue;
            }

            var mean = timing.Runs.ChangesMean;
            yield return new Finding(
                Id,
                mean >= _options.WarnChangesPerUpdate ? FindingSeverity.Warning : FindingSeverity.Info,
                timing.Name,
                $"{timing.Name} creates, destroys or moves {mean.ToString("N0", CultureInfo.InvariantCulture)} entities per update on average.",
                "Create and destroy entities in bulk (World.Create with a span, Destroy with a query) instead of one by one, and avoid adding or removing components every frame: use a field to switch behavior on and off.");
        }
    }
}
