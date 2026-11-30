using System.Collections.Concurrent;
using System.Text;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended;

/// <summary>
///     The frame profiler is told by a group how long each system took and sums it up until a report is created.
///     A parallel group reports from several threads at once, so it only uses thread-safe collections.
/// </summary>
public sealed class FrameProfiler : ISystemObserver<GameTime>
{
    private readonly ConcurrentDictionary<Type, double> _milliseconds = new();

    /// <inheritdoc />
    public void OnSystemExecuted(ISystem<GameTime> system, SystemPhase phase, TimeSpan elapsed)
    {
        var milliseconds = elapsed.TotalMilliseconds;
        _milliseconds.AddOrUpdate(system.GetType(), static (_, added) => added, static (_, total, added) => total + added, milliseconds);
    }

    /// <summary>
    ///     Creates a report of the time each system took since the last report and starts over.
    /// </summary>
    /// <returns>The report, for example <c>MovementSystem 1.2 ms | ColorSystem 0.4 ms</c>.</returns>
    public string CreateReport()
    {
        var report = new StringBuilder();
        foreach (var (system, milliseconds) in _milliseconds.OrderByDescending(entry => entry.Value))
        {
            report.Append(report.Length == 0 ? string.Empty : " | ").Append($"{system.Name} {milliseconds:F1} ms");
        }

        _milliseconds.Clear();
        return report.ToString();
    }
}
