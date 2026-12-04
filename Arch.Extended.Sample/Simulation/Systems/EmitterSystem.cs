using Arch.Core;
using Arch.System;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="EmitterSystem"/> class
///     emits a burst of short lived particles at the pointer while the user asks for it.
/// </summary>
/// <remarks>
///     A system does not have to have a query. This one only creates entities, which it does by overriding <see cref="BaseSystem{W, T}.Update"/>.
///     Since the generator can not know what a hand written update does, the system declares that it needs the world for itself and runs alone in a <see cref="ParallelGroup{T}"/>.
/// </remarks>
public sealed class EmitterSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private readonly ParticleSpawner _spawner;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EmitterSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    /// <param name="spawner">The <see cref="ParticleSpawner"/> that creates the particles.</param>
    public EmitterSystem(World world, ParticleSpawner spawner) : base(world)
    {
        _spawner = spawner;
    }

    /// <inheritdoc />
    public string Name => "EMITTER";

    /// <inheritdoc />
    public override void Update(in FrameInput input)
    {
        if (input.Emit)
        {
            _spawner.SpawnBurst(SimulationSettings.BurstSizePerFrame, input.Pointer);
        }
    }
}
