using System.Diagnostics;
using Arch.Core;
using Arch.System;
using BenchmarkDotNet.Attributes;
using Schedulers;

namespace Arch.Extended.Benchmarks;

/// <summary>
///     Measures how fast a <see cref="ParallelGroup{T}"/> runs a frame of systems that keep a core busy for a fixed time,
///     for systems that partly wait for each other, tiny systems and systems that are independent.
/// </summary>
/// <remarks>
///     The systems spin instead of sleeping, so a job of the scheduler really occupies a thread like a system that does work.
///     Only the construction of the group and <see cref="ISystem{T}.Update"/> are used, so the same file runs against every way a group schedules its systems.
/// </remarks>
[MemoryDiagnoser]
public class ParallelGroupBenchmarks
{
    private struct Input { }
    private struct Position { }
    private struct Velocity { }
    private struct Health { }
    private struct Mesh { }
    private struct Sound { }

    /// <summary>
    ///     A system that spins for a fixed time and declares what it touches.
    /// </summary>
    private sealed class SpinSystem : ISystem<float>, IParallelSystem
    {
        private readonly long _ticks;
        private readonly Type[] _reads;
        private readonly Type[] _writes;

        /// <summary>
        ///     Creates a system.
        /// </summary>
        /// <param name="microseconds">How long <see cref="Update"/> keeps the thread busy.</param>
        /// <param name="reads">The components it reads.</param>
        /// <param name="writes">The components it writes.</param>
        public SpinSystem(double microseconds, Type[] reads, Type[] writes)
        {
            _ticks = (long)(microseconds * Stopwatch.Frequency / 1_000_000);
            _reads = reads;
            _writes = writes;
        }

        /// <inheritdoc />
        public void Initialize() { }

        /// <inheritdoc />
        public void BeforeUpdate(in float t) { }

        /// <inheritdoc />
        public void Update(in float t)
        {
            var end = Stopwatch.GetTimestamp() + _ticks;
            while (Stopwatch.GetTimestamp() < end)
            {
            }
        }

        /// <inheritdoc />
        public void AfterUpdate(in float t) { }

        /// <inheritdoc />
        public void Dispose() { }

        /// <inheritdoc />
        public void DescribeAccess(ComponentAccess access)
        {
            foreach (var type in _reads)
            {
                access.Read(type);
            }

            foreach (var type in _writes)
            {
                access.Write(type);
            }
        }

        /// <inheritdoc />
        public void PrepareQueries() { }
    }

    private JobScheduler _scheduler = null!;
    private ParallelGroup<float> _mixed = null!;
    private ParallelGroup<float> _tiny = null!;
    private ParallelGroup<float> _independent = null!;

    /// <summary>
    ///     Assigns the shared job scheduler and builds the three groups.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        _scheduler = new JobScheduler();
        World.SharedJobScheduler = _scheduler;

        _mixed = CreateMixed();
        _tiny = CreateTiny();
        _independent = CreateIndependent();
    }

    /// <summary>
    ///     Releases the shared job scheduler.
    /// </summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        World.SharedJobScheduler = null;
        _scheduler.Dispose();
    }

    /// <summary>
    ///     Twelve systems of 0.2 to 2 ms with a partial chain and some branches: the fast and the slow systems conflict in a way that
    ///     leaves some of them free to start before the slowest system of an earlier step is done.
    /// </summary>
    [Benchmark]
    public void MixedConflicts()
    {
        var delta = 0.016f;
        _mixed.Update(in delta);
    }

    /// <summary>
    ///     Twenty-five systems of 30 microseconds, where the scheduling overhead is as large as the work.
    /// </summary>
    [Benchmark]
    public void TinySystems()
    {
        var delta = 0.016f;
        _tiny.Update(in delta);
    }

    /// <summary>
    ///     Twelve systems of 0.5 ms that do not conflict at all.
    /// </summary>
    [Benchmark]
    public void IndependentSystems()
    {
        var delta = 0.016f;
        _independent.Update(in delta);
    }

    private static Type[] Types(params Type[] types) => types;

    private static ParallelGroup<float> CreateMixed()
    {
        return new ParallelGroup<float>("Mixed",
            new SpinSystem(300, Types(), Types(typeof(Input))),
            new SpinSystem(2000, Types(typeof(Input)), Types(typeof(Velocity))),
            new SpinSystem(1500, Types(typeof(Input)), Types(typeof(Health))),
            new SpinSystem(400, Types(typeof(Health)), Types()),
            new SpinSystem(800, Types(typeof(Velocity)), Types(typeof(Position))),
            new SpinSystem(1200, Types(), Types(typeof(Sound))),
            new SpinSystem(500, Types(typeof(Velocity), typeof(Position)), Types()),
            new SpinSystem(300, Types(typeof(Input)), Types()),
            new SpinSystem(200, Types(), Types(typeof(Mesh))),
            new SpinSystem(600, Types(typeof(Mesh), typeof(Health)), Types()),
            new SpinSystem(1500, Types(typeof(Velocity), typeof(Position), typeof(Sound)), Types()),
            new SpinSystem(250, Types(), Types(typeof(Input), typeof(Mesh))));
    }

    private static ParallelGroup<float> CreateTiny()
    {
        var components = new[] { typeof(Input), typeof(Position), typeof(Velocity), typeof(Health), typeof(Mesh), typeof(Sound) };
        var systems = new ISystem<float>[25];
        for (var index = 0; index < systems.Length; index++)
        {
            var reads = index % 4 == 0 ? Types(components[(index + 1) % components.Length]) : Types();
            systems[index] = new SpinSystem(30, reads, Types(components[index % components.Length]));
        }

        return new ParallelGroup<float>("Tiny", systems);
    }

    private static ParallelGroup<float> CreateIndependent()
    {
        var systems = new ISystem<float>[12];
        for (var index = 0; index < systems.Length; index++)
        {
            systems[index] = new SpinSystem(500, Types(), Types());
        }

        return new ParallelGroup<float>("Independent", systems);
    }
}
