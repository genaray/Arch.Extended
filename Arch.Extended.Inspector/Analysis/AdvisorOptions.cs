using Arch.Extended.Inspector.Cache;

namespace Arch.Extended.Inspector.Analysis;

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
