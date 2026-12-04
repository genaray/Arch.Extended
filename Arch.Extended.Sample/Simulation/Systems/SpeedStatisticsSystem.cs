using Arch.Core;
using Arch.System;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="SpeedStatisticsSystem"/> class
///     measures how fast the moving particles are on average.
/// </summary>
/// <remarks>
///     <para>
///         It only reads the <see cref="Velocity"/>, so it can run at the same time as every system that does not write it, for example the <see cref="CentroidSystem"/>, which reads the positions,
///         and the <see cref="ColorSystem"/>. A <see cref="ParallelGroup{T}"/> works that out on its own from what the generated code says the system reads. Nothing here is thread-safe,
///         and nothing has to be: the system is the only one that touches its fields while the group runs, and the numbers are read after the group is done.
///     </para>
///     <para>
///         The system adds up the speeds of all frames since the average was last taken. That way it does not need to know where a frame begins and ends, which a system that is only a query method could not.
///     </para>
/// </remarks>
[UpdateAfter(typeof(BounceSystem))]
public sealed partial class SpeedStatisticsSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private double _sumOfSpeeds;
    private long _sampleCount;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SpeedStatisticsSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public SpeedStatisticsSystem(World world) : base(world)
    {
    }

    /// <inheritdoc />
    public string Name => "SPEED STATISTICS";

    /// <summary>
    ///     Returns the average speed of the particles since the last call and starts a new measurement.
    ///     Call it while no system runs.
    /// </summary>
    /// <returns>The average speed in pixels per second, zero if nothing was measured.</returns>
    public float TakeAverageSpeed()
    {
        var average = _sampleCount == 0 ? 0f : (float)(_sumOfSpeeds / _sampleCount);
        _sumOfSpeeds = 0;
        _sampleCount = 0;
        return average;
    }

    /// <summary>
    ///     Adds the speed of one particle to the measurement.
    /// </summary>
    [Query]
    private void Sample(in Velocity velocity)
    {
        _sumOfSpeeds += velocity.Value.Length();
        _sampleCount++;
    }
}
