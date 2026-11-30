using Arch.Extended.Inspector.Analysis.Rules;
using Arch.Extended.Inspector.Cache;

namespace Arch.Extended.Inspector.Analysis;

/// <summary>
///     The <see cref="WorldAdvisor"/> class
///     runs a set of <see cref="IAdvisorRule"/>s over a <see cref="WorldSnapshot"/> and reports what could be improved.
/// </summary>
/// <remarks>
///     <para>
///         How it fits together: <see cref="CreateDefault"/> builds the advisor with the built-in rules (see <c>WorldAdvisorRules.cs</c>), each one configured by <see cref="AdvisorOptions"/>.
///         <see cref="Analyze"/> wraps a <see cref="WorldSnapshot"/> and, if known, the <see cref="WorldChurn"/> into an <see cref="AdvisorContext"/>,
///         lets every rule look at it and returns their <see cref="Finding"/>s, the most severe first.
///     </para>
///     <para>
///         The advisor only reads the snapshot, so it can run on any thread. The <see cref="Monitoring.WorldMonitor"/> runs it after every refresh.
///     </para>
/// </remarks>
public sealed class WorldAdvisor
{
    private readonly IReadOnlyList<IAdvisorRule> _rules;

    /// <summary>
    ///     Creates a new <see cref="WorldAdvisor"/> with custom rules.
    /// </summary>
    /// <param name="rules">The rules to run.</param>
    public WorldAdvisor(IEnumerable<IAdvisorRule> rules)
    {
        _rules = rules.ToArray();
    }

    /// <summary>
    ///     Creates a <see cref="WorldAdvisor"/> with all built-in rules.
    /// </summary>
    /// <param name="options">The thresholds, or <c>null</c> for the defaults.</param>
    /// <returns>The new <see cref="WorldAdvisor"/>.</returns>
    public static WorldAdvisor CreateDefault(AdvisorOptions? options = null)
    {
        options ??= new AdvisorOptions();

        return new WorldAdvisor(new IAdvisorRule[]
        {
            new LargeComponentRule(options),
            new FieldPaddingRule(options),
            new ManagedComponentRule(options),
            new EmptyArchetypeRule(options),
            new SparseArchetypeRule(options),
            new ExcessChunksRule(options),
            new TinyArchetypesRule(options),
            new ChunkSizeRule(options),
            new StructuralChurnRule(options)
        });
    }

    /// <summary>
    ///     Checks a snapshot against all rules.
    /// </summary>
    /// <param name="snapshot">The <see cref="WorldSnapshot"/>.</param>
    /// <param name="churn">What changed since the previous snapshot, if known.</param>
    /// <returns>The <see cref="Finding"/>s, warnings first, then ordered by rule and subject.</returns>
    public IReadOnlyList<Finding> Analyze(WorldSnapshot snapshot, WorldChurn? churn = null)
    {
        var context = new AdvisorContext(snapshot, churn);

        return _rules
            .SelectMany(rule => rule.Evaluate(context))
            .OrderByDescending(finding => finding.Severity)
            .ThenBy(finding => finding.RuleId, StringComparer.Ordinal)
            .ThenBy(finding => finding.Subject, StringComparer.Ordinal)
            .ToArray();
    }
}

/// <summary>
///     The <see cref="IAdvisorRule"/> interface
///     is implemented by every check of the <see cref="WorldAdvisor"/>.
///     A rule only reads the context, so it can run on any thread.
/// </summary>
public interface IAdvisorRule
{
    /// <summary>
    ///     A stable id of the rule, for example to suppress it in tooling.
    /// </summary>
    string Id { get; }

    /// <summary>
    ///     Looks for problems in a world.
    /// </summary>
    /// <param name="context">The <see cref="AdvisorContext"/> to check.</param>
    /// <returns>All <see cref="Finding"/>s, none if the world is fine.</returns>
    IEnumerable<Finding> Evaluate(AdvisorContext context);
}

/// <summary>
///     The <see cref="AdvisorContext"/> record
///     is everything an <see cref="IAdvisorRule"/> gets to look at.
/// </summary>
/// <param name="Snapshot">The current <see cref="WorldSnapshot"/>.</param>
/// <param name="Churn">What changed since the previous snapshot, <c>null</c> if there is none.</param>
public sealed record AdvisorContext(WorldSnapshot Snapshot, WorldChurn? Churn = null);

/// <summary>
///     The <see cref="Finding"/> record
///     is one observation of the <see cref="WorldAdvisor"/>, including evidence and a suggested fix.
/// </summary>
/// <param name="RuleId">The stable id of the rule that raised it.</param>
/// <param name="Severity">The <see cref="FindingSeverity"/>.</param>
/// <param name="Subject">What it is about, for example a component name.</param>
/// <param name="Message">What was observed, including the numbers behind it.</param>
/// <param name="Suggestion">What to do about it.</param>
public sealed record Finding(string RuleId, FindingSeverity Severity, string Subject, string Message, string Suggestion);

/// <summary>
///     The <see cref="FindingSeverity"/> enum
///     states how much a <see cref="Finding"/> is worth acting on.
/// </summary>
public enum FindingSeverity
{
    /// <summary>
    ///     Good to know, but likely harmless.
    /// </summary>
    Info = 0,

    /// <summary>
    ///     Costs memory or performance in a measurable way.
    /// </summary>
    Warning = 1
}

/// <summary>
///     The <see cref="AdvisorOptions"/> class
///     holds the thresholds the rules of the <see cref="WorldAdvisor"/> use. The defaults suit most games.
/// </summary>
public sealed class AdvisorOptions
{
    /// <summary>
    ///     Components larger than this many bytes are reported. Defaults to one cache line.
    /// </summary>
    public int LargeComponentBytes { get; set; } = 64;

    /// <summary>
    ///     Components that would shrink by at least this many bytes per instance when reordering their fields are reported.
    /// </summary>
    public int MinReorderSavingsBytes { get; set; } = 4;

    /// <summary>
    ///     Components with references used by at least this many entities are reported as warning instead of info.
    /// </summary>
    public long ManagedComponentWarningEntityCount { get; set; } = 10_000;

    /// <summary>
    ///     Archetypes using less than this share of their allocated memory are reported as sparse.
    /// </summary>
    public double SparseFillRatio { get; set; } = 0.25;

    /// <summary>
    ///     Structural changes per second from which churn is reported. Ten times as much is reported as warning.
    /// </summary>
    public double StructuralChangesPerSecond { get; set; } = 10_000;

    /// <summary>
    ///     The caches chunk sizes are judged against.
    /// </summary>
    public CacheTopology Topology { get; set; } = CacheTopology.Default;

    /// <summary>
    ///     Memory that is wasted or recoverable beyond this many bytes turns an info into a warning.
    /// </summary>
    public long SignificantBytes { get; set; } = 64 * 1024;

    /// <summary>
    ///     How many chunks an archetype has to hold more than its entities need before <c>ARCH-EXCESS-CHUNKS</c> mentions it. The default is 2.
    /// </summary>
    public int ExcessChunks { get; set; } = 2;

    /// <summary>
    ///     Below how many entities an archetype counts as tiny. The default is 16.
    /// </summary>
    public int TinyArchetypeEntities { get; set; } = 16;

    /// <summary>
    ///     How many tiny archetypes the world has to have before <c>ARCH-TINY-ARCHETYPES</c> mentions them. The default is 8.
    /// </summary>
    public int MinTinyArchetypes { get; set; } = 8;
}
