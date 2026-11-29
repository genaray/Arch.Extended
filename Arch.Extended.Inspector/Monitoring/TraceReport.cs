using Arch.Extended.Inspector.Tracing;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="TraceReport"/> record
///     bundles a <see cref="TraceAnalysis"/> with the spans it was made of, for example to draw them on a timeline.
/// </summary>
/// <param name="Analysis">The <see cref="TraceAnalysis"/>.</param>
/// <param name="Events">The spans that ended in the window, ordered by their start.</param>
/// <param name="WindowStart">The start of the window as timestamp.</param>
/// <param name="WindowEnd">The end of the window as timestamp.</param>
public sealed record TraceReport(TraceAnalysis Analysis, IReadOnlyList<TraceEvent> Events, long WindowStart, long WindowEnd);
