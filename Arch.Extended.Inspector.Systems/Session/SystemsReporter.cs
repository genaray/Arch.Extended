using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Cache;
using Arch.Extended.Inspector.Monitoring;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="SystemsReporter"/> class
///     judges what was measured of the systems and bundles it as <see cref="SystemsReport"/>: it relates the systems to the data they work on and runs the <see cref="SystemAdvisor"/>.
/// </summary>
internal sealed class SystemsReporter
{
    private readonly QueryMemoryEstimator _estimator;
    private readonly SystemAdvisor _advisor;

    /// <summary>
    ///     Creates a new <see cref="SystemsReporter"/>.
    /// </summary>
    /// <param name="topology">The caches working sets are judged against, <c>null</c> for <see cref="CacheTopology.Default"/>.</param>
    /// <param name="advisorOptions">The thresholds of the <see cref="SystemAdvisor"/>, <c>null</c> for the defaults.</param>
    public SystemsReporter(CacheTopology? topology, SystemAdvisorOptions? advisorOptions)
    {
        _estimator = new QueryMemoryEstimator(topology);
        _advisor = SystemAdvisor.CreateDefault(advisorOptions);
    }

    /// <summary>
    ///     Creates the <see cref="SystemsReport"/> for one refresh.
    /// </summary>
    /// <param name="roots">The structure of every root group.</param>
    /// <param name="timings">The <see cref="SystemTiming"/>s of all systems.</param>
    /// <param name="snapshot">The <see cref="WorldSnapshot"/> the systems work on.</param>
    /// <param name="spikes">The latest <see cref="SystemSpike"/>s.</param>
    /// <returns>The new <see cref="SystemsReport"/>.</returns>
    public SystemsReport Report(SystemNode[] roots, IReadOnlyList<SystemTiming> timings, WorldSnapshot snapshot, IReadOnlyList<SystemSpike> spikes)
    {
        return new SystemsReport(roots, timings, Insights(roots, timings, snapshot), Advise(roots, timings), spikes);
    }

    /// <summary>
    ///     Relates the systems of all roots to the data they work on, the slowest per entity first.
    /// </summary>
    private IReadOnlyList<SystemInsight> Insights(SystemNode[] roots, IReadOnlyList<SystemTiming> timings, WorldSnapshot snapshot)
    {
        return roots
            .SelectMany(root => SystemInsights.Compute(root, timings, snapshot, _estimator))
            .OrderByDescending(insight => insight.NanosecondsPerEntity)
            .ToArray();
    }

    /// <summary>
    ///     Runs the system advisor for every root, the warnings first. Each root only gets the timings of its own systems,
    ///     otherwise rules that look at all timings would report the same thing once for every root.
    /// </summary>
    private IReadOnlyList<Finding> Advise(SystemNode[] roots, IReadOnlyList<SystemTiming> timings)
    {
        return roots
            .SelectMany(root =>
            {
                var names = new HashSet<string>(root.Flatten().Select(node => node.Name), StringComparer.Ordinal);
                return _advisor.Analyze(root, timings.Where(timing => names.Contains(timing.Name)).ToArray());
            })
            .OrderByDescending(finding => finding.Severity)
            .ToArray();
    }
}
