using System.Collections.Concurrent;
using Arch.Extended.Sample.Simulation.Systems;
using Arch.System;

namespace Arch.Extended.Sample.Simulation;

/// <summary>
///     The <see cref="SystemTiming"/> record
///     is how long one system took, ready to be shown.
/// </summary>
/// <param name="Name">The name of the system.</param>
/// <param name="Milliseconds">The smoothed milliseconds the system takes per frame.</param>
/// <param name="RunsAlone">If the system runs alone, or may run at the same time as others.</param>
public readonly record struct SystemTiming(string Name, double Milliseconds, bool RunsAlone);

/// <summary>
///     The <see cref="SystemProfiler"/> class
///     is told by a <see cref="Group{T}"/> how long each of its systems took, and keeps a smoothed time per frame for each of them.
/// </summary>
/// <remarks>
///     This is what an <see cref="ISystemObserver{T}"/> is for. A <see cref="ParallelGroup{T}"/> reports from several threads at once, so the profiler has to be thread-safe.
///     A system reports once per phase, the three reports of a frame are added up and <see cref="EndFrame"/> turns them into the smoothed time.
/// </remarks>
public sealed class SystemProfiler : ISystemObserver<FrameInput>
{
    private const double Smoothing = 0.05;

    private readonly ConcurrentDictionary<ISystem<FrameInput>, Measurement> _measurements = new();
    private readonly Measurement _wall = new();

    /// <inheritdoc />
    public void OnSystemExecuted(ISystem<FrameInput> system, SystemPhase phase, TimeSpan elapsed)
    {
        _measurements.GetOrAdd(system, static _ => new Measurement()).Add(elapsed.TotalMilliseconds);
    }

    /// <summary>
    ///     Finishes the frame: what the systems reported since the last call becomes their time of this frame.
    /// </summary>
    /// <param name="wallTime">How long the whole group took, from the first system starting to the last one being done.</param>
    public void EndFrame(TimeSpan wallTime)
    {
        _wall.Add(wallTime.TotalMilliseconds);
        _wall.EndFrame(Smoothing);

        foreach (var measurement in _measurements.Values)
        {
            measurement.EndFrame(Smoothing);
        }
    }

    /// <summary>
    ///     The smoothed time the whole group takes per frame, in milliseconds.
    /// </summary>
    public double WallMilliseconds => _wall.Milliseconds;

    /// <summary>
    ///     The smoothed time all systems take per frame added up, in milliseconds. It is more than <see cref="WallMilliseconds"/> by what systems do at the same time.
    /// </summary>
    public double TotalMilliseconds => _measurements.Values.Sum(measurement => measurement.Milliseconds);

    /// <summary>
    ///     Looks up how long a system takes.
    /// </summary>
    /// <param name="system">The system.</param>
    /// <returns>The smoothed milliseconds per frame, zero if the system has not run yet.</returns>
    public double GetMilliseconds(ISystem<FrameInput> system)
    {
        return _measurements.TryGetValue(system, out var measurement) ? measurement.Milliseconds : 0;
    }

    /// <summary>
    ///     The time a system took in the current frame and the smoothed time over the last frames.
    /// </summary>
    private sealed class Measurement
    {
        private readonly object _lock = new();
        private double _frameMilliseconds;
        private bool _hasValue;

        public double Milliseconds { get; private set; }

        public void Add(double milliseconds)
        {
            lock (_lock)
            {
                _frameMilliseconds += milliseconds;
            }
        }

        public void EndFrame(double smoothing)
        {
            lock (_lock)
            {
                Milliseconds = _hasValue ? Milliseconds + ((_frameMilliseconds - Milliseconds) * smoothing) : _frameMilliseconds;
                _hasValue = true;
                _frameMilliseconds = 0;
            }
        }
    }
}
