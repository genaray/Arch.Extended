using Arch.Extended.Inspector.Analysis.Rules;

namespace Arch.Extended.Inspector.Analysis;

/// <summary>
///     The <see cref="WorldAdvisor"/> class
///     runs a set of <see cref="IAdvisorRule"/>s over a <see cref="WorldSnapshot"/> and reports what could be improved.
/// </summary>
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
