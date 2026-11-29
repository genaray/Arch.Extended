namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="WorldMetricsOptions"/> class
///     configures which <see cref="WorldMetrics"/> are published.
/// </summary>
public sealed class WorldMetricsOptions
{
    /// <summary>
    ///     How many archetypes are published as their own series, ordered by allocated memory. Zero disables them.
    ///     Every archetype is a label value, so keep this low to protect the metrics backend from high cardinality.
    /// </summary>
    public int MaxArchetypeSeries { get; set; } = 16;

    /// <summary>
    ///     How many component types are published as their own series, ordered by allocated memory. Zero disables them.
    /// </summary>
    public int MaxComponentSeries { get; set; } = 16;
}
