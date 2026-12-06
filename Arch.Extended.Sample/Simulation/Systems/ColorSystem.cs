using Arch.Core;
using Arch.System;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="ColorSystem"/> class
///     colors the moving particles by their speed, from cool blue to glowing orange.
/// </summary>
/// <remarks>
///     <para>
///         This system has nothing but a query method, so the source generator also writes what the system reads and writes: the velocity and the tint.
///         A <see cref="ParallelGroup{T}"/> uses that to run it at the same time as <see cref="SpeedStatisticsSystem"/> and <see cref="CentroidSystem"/>, which read other things or the same.
///         Reading together is no conflict, only writing is.
///     </para>
///     <para>
///         The colors come from a <see cref="HeatPalette"/>, a table in unmanaged memory from Arch.LowLevel. The system owns it and frees it in <see cref="Dispose"/>.
///         The query excludes particles with a <see cref="Lifetime"/>, whose color the <see cref="LifetimeSystem"/> decides.
///     </para>
/// </remarks>
[UpdateAfter(typeof(BounceSystem))]
public sealed partial class ColorSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private readonly HeatPalette _palette = new();

    /// <summary>
    ///     Initializes a new instance of the <see cref="ColorSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    public ColorSystem(World world) : base(world)
    {
    }

    /// <inheritdoc />
    public string Name => "COLOR";

    /// <inheritdoc />
    public override void Dispose()
    {
        _palette.Dispose();
        base.Dispose();
    }

    /// <summary>
    ///     Colors one particle by its speed.
    /// </summary>
    [Query]
    [None<Lifetime>]
    private void Colorize(in Velocity velocity, ref Tint tint)
    {
        var heat = velocity.Value.Length() / (SimulationSettings.TopSpeed * 0.35f);
        tint.Value = HeatPalette.Lookup(_palette.Colors, heat);
    }
}
