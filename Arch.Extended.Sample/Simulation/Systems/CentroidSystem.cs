using Arch.Core;
using Arch.System;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="CentroidSystem"/> class
///     finds the center of all particles, the average of their positions.
/// </summary>
/// <remarks>
///     It only reads the <see cref="Position"/>, and runs at the same time as the <see cref="SpeedStatisticsSystem"/> and the <see cref="ColorSystem"/>, see there.
///     It works like the speed statistics: it adds up until somebody takes the result.
/// </remarks>
[UpdateAfter(typeof(BounceSystem))]
public sealed partial class CentroidSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private double _sumX;
    private double _sumY;
    private long _sampleCount;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CentroidSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public CentroidSystem(World world) : base(world)
    {
    }

    /// <inheritdoc />
    public string Name => "CENTROID";

    /// <summary>
    ///     Returns the center of the particles since the last call and starts a new measurement.
    ///     Call it while no system runs.
    /// </summary>
    /// <returns>The center in pixels, zero if nothing was measured.</returns>
    public Vector2 TakeCentroid()
    {
        var center = _sampleCount == 0 ? Vector2.Zero : new Vector2((float)(_sumX / _sampleCount), (float)(_sumY / _sampleCount));
        _sumX = 0;
        _sumY = 0;
        _sampleCount = 0;
        return center;
    }

    /// <summary>
    ///     Adds the position of one particle to the measurement.
    /// </summary>
    [Query]
    private void Sample(in Position position)
    {
        _sumX += position.Value.X;
        _sumY += position.Value.Y;
        _sampleCount++;
    }
}
