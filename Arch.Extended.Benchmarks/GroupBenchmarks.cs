using Arch.System;
using BenchmarkDotNet.Attributes;

namespace Arch.Extended.Benchmarks;

/// <summary>
///     Measures the pure dispatch cost of a <see cref="Group{T}"/>, without any work inside the systems.
/// </summary>
[MemoryDiagnoser]
public class GroupBenchmarks
{
    /// <summary>
    ///     A system that does nothing, so that only the dispatch of the group is measured.
    /// </summary>
    private sealed class EmptySystem : ISystem<float>
    {
        /// <inheritdoc />
        public void Initialize() { }

        /// <inheritdoc />
        public void BeforeUpdate(in float t) { }

        /// <inheritdoc />
        public void Update(in float t) { }

        /// <inheritdoc />
        public void AfterUpdate(in float t) { }

        /// <inheritdoc />
        public void Dispose() { }
    }

    private Group<float> _group = null!;

    /// <summary>
    ///     How many systems the group holds.
    /// </summary>
    [Params(1, 10, 100)]
    public int SystemCount { get; set; }

    /// <summary>
    ///     Creates and initializes a group with <see cref="SystemCount"/> empty systems.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        var systems = new ISystem<float>[SystemCount];
        for (var index = 0; index < systems.Length; index++)
        {
            systems[index] = new EmptySystem();
        }

        _group = new Group<float>("Benchmark", systems);
        _group.Initialize();
    }

    /// <summary>
    ///     Runs the three phases of a frame, as a game loop does.
    /// </summary>
    [Benchmark]
    public void FullFrame()
    {
        var delta = 0.016f;
        _group.BeforeUpdate(in delta);
        _group.Update(in delta);
        _group.AfterUpdate(in delta);
    }
}
