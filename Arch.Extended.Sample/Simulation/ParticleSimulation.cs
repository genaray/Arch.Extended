using Arch.Core;
using Arch.Extended.Sample.Simulation.Systems;
using System.Diagnostics;
using Arch.System;
using Microsoft.Xna.Framework;
using Schedulers;

namespace Arch.Extended.Sample.Simulation;

/// <summary>
///     The <see cref="ParticleSimulation"/> class
///     is the whole particle world without anything to look at: the <see cref="World"/>, its systems and the order they run in.
///     It knows nothing about MonoGame's window, so the same code runs in the game and in the headless benchmark.
/// </summary>
/// <remarks>
///     The systems are put into a <see cref="ParallelGroup{T}"/>. A group runs the three phases of its systems, and a parallel one finds out from what the systems say they read and write
///     which of them may run at the same time. Here the order of the frame is fixed by <see cref="UpdateAfterAttribute"/> and by what systems touch, see <see cref="DescribePlan"/>.
///     <see cref="ColorSystem"/>, <see cref="SpeedStatisticsSystem"/> and <see cref="CentroidSystem"/> are the ones that do: none of them writes what another reads.
///     A <see cref="SystemProfiler"/> is set as the observer of the group and tells how long each system took, and how long the whole group took, which is less than all systems added up.
/// </remarks>
public sealed class ParticleSimulation : IDisposable
{
    private static readonly QueryDescription AllParticles = new QueryDescription().WithAll<Position>();
    private static readonly QueryDescription FrozenParticles = new QueryDescription().WithAll<Frozen>();
    private static readonly QueryDescription BurstParticles = new QueryDescription().WithAll<Lifetime>();

    private readonly JobScheduler _jobScheduler;
    private readonly int _seed;
    private ParticleSpawner _spawner = null!;
    private MovementSystem _movement = null!;
    private SpeedStatisticsSystem _speedStatistics = null!;
    private CentroidSystem _centroid = null!;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParticleSimulation"/> class.
    /// </summary>
    /// <param name="initialParticles">How many ambient particles to start with.</param>
    /// <param name="area">The area the particles are spread over.</param>
    /// <param name="seed">The seed of the randomness, the same seed makes the same simulation.</param>
    public ParticleSimulation(int initialParticles, Rectangle area, int seed)
    {
        // The parallel queries and the parallel group run on the shared job scheduler.
        _jobScheduler = new JobScheduler();
        World.SharedJobScheduler = _jobScheduler;
        _seed = seed;

        BuildWorld(World.Create());
        _spawner.SpawnAmbient(initialParticles, area);
    }

    /// <summary>
    ///     The <see cref="World"/> holding all particles.
    /// </summary>
    public World World { get; private set; } = null!;

    /// <summary>
    ///     The group that runs the systems.
    /// </summary>
    public ParallelGroup<FrameInput> Systems { get; private set; } = null!;

    /// <summary>
    ///     The scheduler the parallel work runs on.
    /// </summary>
    public JobScheduler JobScheduler => _jobScheduler;

    /// <summary>
    ///     Tells how long the systems take.
    /// </summary>
    public SystemProfiler Profiler { get; } = new();

    /// <summary>
    ///     How the particles are moved, see <see cref="MovementMode"/>.
    /// </summary>
    public MovementMode MovementMode
    {
        get => _movement.Mode;
        set => _movement.Mode = value;
    }

    /// <summary>
    ///     If the movement is switched off. A disabled system is skipped by its group until it is enabled again, everything else keeps running.
    /// </summary>
    public bool IsPaused
    {
        get => !_movement.Enabled;
        set => _movement.Enabled = !value;
    }

    /// <summary>
    ///     The amount of particles that exist.
    /// </summary>
    public int ParticleCount => World.CountEntities(in AllParticles);

    /// <summary>
    ///     The amount of particles that are frozen.
    /// </summary>
    public int FrozenCount => World.CountEntities(in FrozenParticles);

    /// <summary>
    ///     The amount of short lived particles of a burst.
    /// </summary>
    public int BurstCount => World.CountEntities(in BurstParticles);

    /// <summary>
    ///     Runs all systems for one frame.
    /// </summary>
    /// <param name="input">What is known about the frame.</param>
    public void Update(in FrameInput input)
    {
        var start = Stopwatch.GetTimestamp();
        Systems.BeforeUpdate(in input);
        Systems.Update(in input);
        Systems.AfterUpdate(in input);
        Profiler.EndFrame(Stopwatch.GetElapsedTime(start));
    }

    /// <summary>
    ///     Asks the statistics systems what they found out since the last time. Call it while no system runs.
    /// </summary>
    /// <returns>The <see cref="ParticleStatistics"/>.</returns>
    public ParticleStatistics TakeStatistics()
    {
        return new ParticleStatistics(_speedStatistics.TakeAverageSpeed(), _centroid.TakeCentroid());
    }

    /// <summary>
    ///     Lists how long each system takes, in the order they are in the group, and if it runs alone or may run at the same time as others.
    /// </summary>
    /// <returns>The timings.</returns>
    public IReadOnlyList<SystemTiming> GetTimings()
    {
        return Systems.GetSchedule()
            .Select(entry => new SystemTiming(((ISimulationSystem)entry.System).Name, Profiler.GetMilliseconds(entry.System), entry.RunsAlone))
            .ToList();
    }

    /// <summary>
    ///     Describes which systems run at the same time and which wait for which, as worked out from what they say they read and write.
    /// </summary>
    /// <returns>The description.</returns>
    public string DescribePlan()
    {
        return Systems.DescribePlan();
    }

    /// <summary>
    ///     Removes all particles and creates the initial ones again.
    /// </summary>
    /// <param name="particles">How many ambient particles to create.</param>
    /// <param name="area">The area they are spread over.</param>
    public void Reset(int particles, Rectangle area)
    {
        World.Clear();
        _spawner.SpawnAmbient(particles, area);
    }

    /// <summary>
    ///     Continues the simulation in another world, for example one that was loaded from a file. The old world and the old systems are disposed.
    /// </summary>
    /// <param name="world">The new world.</param>
    public void ReplaceWorld(World world)
    {
        DisposeWorld();
        BuildWorld(world);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeWorld();
        _jobScheduler.Dispose();
    }

    /// <summary>
    ///     Creates the systems for a world. Systems belong to one world, so a new world gets new systems.
    /// </summary>
    private void BuildWorld(World world)
    {
        World = world;
        _spawner = new ParticleSpawner(world, new Random(_seed));
        _movement = new MovementSystem(world);
        _speedStatistics = new SpeedStatisticsSystem(world);
        _centroid = new CentroidSystem(world);

        // The order they are added in is the order they run in, as far as the attributes of the systems and what they touch do not say otherwise.
        Systems = new ParallelGroup<FrameInput>(
            "Particles",
            new PopulationSystem(world, _spawner),
            new EmitterSystem(world, _spawner),
            new FreezeSystem(world),
            new ForceSystem(world),
            _movement,
            new BounceSystem(world),
            new ColorSystem(world),
            _speedStatistics,
            _centroid,
            new LifetimeSystem(world))
        {
            Observer = Profiler
        };
        Systems.Initialize();
    }

    private void DisposeWorld()
    {
        Systems.Dispose();
        World.Destroy(World);
    }
}
