using System.Diagnostics;
using Arch.Core;
using Arch.Extended.Inspector.Analysis;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="WorldMonitor"/> class
///     keeps a current <see cref="WorldReport"/> of one world and publishes it for readers on other threads, for example a metrics exporter or a dashboard.
/// </summary>
/// <remarks>
///     <see cref="Refresh"/> and <see cref="RefreshIfDue"/> read the world and must be called from the thread that updates it, for example once per frame.
///     <see cref="Latest"/> can be read from any thread.
/// </remarks>
public sealed class WorldMonitor
{
    private readonly World _world;
    private readonly WorldAdvisor _advisor;
    private readonly long _intervalTicks;

    private WorldReport? _latest;
    private long _lastRefresh;

    /// <summary>
    ///     Creates a new <see cref="WorldMonitor"/>.
    /// </summary>
    /// <param name="world">The <see cref="World"/> to monitor.</param>
    /// <param name="refreshInterval">How often <see cref="RefreshIfDue"/> refreshes, defaults to one second.</param>
    /// <param name="advisor">The <see cref="WorldAdvisor"/>, or <c>null</c> for the default one.</param>
    public WorldMonitor(World world, TimeSpan? refreshInterval = null, WorldAdvisor? advisor = null)
    {
        _world = world;
        _advisor = advisor ?? WorldAdvisor.CreateDefault();
        _intervalTicks = (long)((refreshInterval ?? TimeSpan.FromSeconds(1)).TotalSeconds * Stopwatch.Frequency);
        WorldId = world.Id;
    }

    /// <summary>
    ///     The id of the monitored world.
    /// </summary>
    public int WorldId { get; }

    /// <summary>
    ///     The report of the last refresh, <c>null</c> until the first one happened.
    /// </summary>
    public WorldReport? Latest => Volatile.Read(ref _latest);

    /// <summary>
    ///     Takes a new snapshot, analyzes it and publishes the result.
    /// </summary>
    /// <returns>The new <see cref="WorldReport"/>.</returns>
    public WorldReport Refresh()
    {
        var snapshot = WorldSnapshotter.Capture(_world);
        var previous = Latest?.Snapshot;
        var churn = previous is null ? null : WorldChurn.Between(previous, snapshot);
        var report = new WorldReport(snapshot, churn, _advisor.Analyze(snapshot, churn));

        Volatile.Write(ref _latest, report);
        _lastRefresh = Stopwatch.GetTimestamp();
        return report;
    }

    /// <summary>
    ///     Calls <see cref="Refresh"/> if the refresh interval has passed since the last refresh. Cheap to call every frame.
    /// </summary>
    /// <returns><c>true</c> if it refreshed.</returns>
    public bool RefreshIfDue()
    {
        if (Latest is not null && Stopwatch.GetTimestamp() - _lastRefresh < _intervalTicks)
        {
            return false;
        }

        Refresh();
        return true;
    }
}
