namespace Arch.Extended.Inspector.Prometheus;

/// <summary>
///     The <see cref="MetricType"/> enum
///     names the kinds of metrics the <see cref="PrometheusExporter"/> understands.
/// </summary>
public enum MetricType
{
    /// <summary>
    ///     A value that goes up and down.
    /// </summary>
    Gauge = 0,

    /// <summary>
    ///     A value that only goes up. Prometheus calculates its rate.
    /// </summary>
    Counter = 1,

    /// <summary>
    ///     The distribution of measured values, for example durations.
    /// </summary>
    Histogram = 2
}

/// <summary>
///     The <see cref="MetricSample"/> record
///     is the value of a gauge or a counter for one combination of labels.
/// </summary>
/// <param name="Labels">The labels, ordered by name.</param>
/// <param name="Value">The value.</param>
public sealed record MetricSample(IReadOnlyList<KeyValuePair<string, string>> Labels, double Value);

/// <summary>
///     The <see cref="HistogramSample"/> record
///     is the distribution of a histogram for one combination of labels.
/// </summary>
/// <param name="Labels">The labels, ordered by name.</param>
/// <param name="Bounds">The upper bound of every bucket, in ascending order.</param>
/// <param name="CumulativeCounts">How many values were at most as large as each bound, followed by the count of all values.</param>
/// <param name="Sum">The sum of all values.</param>
/// <param name="Count">The amount of values.</param>
public sealed record HistogramSample(
    IReadOnlyList<KeyValuePair<string, string>> Labels,
    IReadOnlyList<double> Bounds,
    IReadOnlyList<long> CumulativeCounts,
    double Sum,
    long Count);

/// <summary>
///     The <see cref="MetricFamily"/> record
///     is a metric as Prometheus knows it, with everything measured of it.
/// </summary>
/// <param name="Name">The Prometheus name, for example <c>arch_world_memory_allocated_bytes</c>.</param>
/// <param name="SourceName">The name of the instrument, for example <c>arch.world.memory.allocated</c>, which OpenTelemetry and dotnet-counters use.</param>
/// <param name="Type">The <see cref="MetricType"/>.</param>
/// <param name="Unit">The unit of the instrument, for example <c>By</c>.</param>
/// <param name="Description">What it measures.</param>
/// <param name="Samples">The values of a gauge or counter, one per combination of labels.</param>
/// <param name="Histograms">The distributions of a histogram, one per combination of labels.</param>
public sealed record MetricFamily(
    string Name,
    string SourceName,
    MetricType Type,
    string Unit,
    string Description,
    IReadOnlyList<MetricSample> Samples,
    IReadOnlyList<HistogramSample> Histograms);
