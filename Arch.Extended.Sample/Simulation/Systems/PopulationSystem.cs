using Arch.Core;
using Arch.System;

namespace Arch.Extended.Sample.Simulation.Systems;

/// <summary>
///     The <see cref="PopulationSystem"/> class
///     adds and removes ambient particles when the user asks for it.
/// </summary>
/// <remarks>
///     Removing particles is a structural query: <c>[StructuralChange]</c> tells the source generator that the method destroys entities while it iterates.
///     The generated query then iterates inside of a structural pass, which makes that safe, instead of a normal query, where it would not be.
/// </remarks>
public sealed partial class PopulationSystem : BaseSystem<World, FrameInput>, ISimulationSystem
{
    private readonly ParticleSpawner _spawner;
    private int _remainingToRemove;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PopulationSystem"/> class.
    /// </summary>
    /// <param name="world">The <see cref="World"/> of the simulation.</param>
    /// <param name="spawner">The <see cref="ParticleSpawner"/> that creates new particles.</param>
    public PopulationSystem(World world, ParticleSpawner spawner) : base(world)
    {
        _spawner = spawner;
    }

    /// <inheritdoc />
    public string Name => "POPULATION";

    /// <inheritdoc />
    public override void Update(in FrameInput input)
    {
        if (input.PopulationChange > 0)
        {
            _spawner.SpawnAmbient(input.PopulationChange, input.Bounds);
        }
        else if (input.PopulationChange < 0)
        {
            _remainingToRemove = -input.PopulationChange;
            DestroyQuery(World);
        }
    }

    /// <summary>
    ///     Destroys ambient particles until as many as were asked for are gone. Called by the generated <c>DestroyQuery</c>, only when it is needed.
    /// </summary>
    [Query(AutoRun = false), StructuralChange]
    [All<Position>, None<Lifetime>]
    private void Destroy(in Entity entity)
    {
        if (_remainingToRemove == 0)
        {
            return;
        }

        _remainingToRemove--;
        World.Destroy(entity);
    }
}
