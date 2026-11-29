using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Tests that <see cref="QueryGenerator"/> is thread-safe when invoked concurrently,
///     as happens during parallel builds with multiple projects referencing the same generator.
/// </summary>
[TestFixture]
internal class ConcurrencyTest
{
    private const string SystemSourceA = """
        using Arch.Core;
        using Arch.System;

        namespace TestA;

        public partial class SystemA : BaseSystem<World, int>
        {
            public SystemA(World world) : base(world) { }

            [Query]
            public void MethodA(ref int component) { component++; }

            [Query]
            public void MethodB(ref int component) { component += 2; }
        }
        """;

    private const string SystemSourceB = """
        using Arch.Core;
        using Arch.System;

        namespace TestB;

        public partial class SystemB : BaseSystem<World, int>
        {
            public SystemB(World world) : base(world) { }

            [Query]
            public void MethodC(ref int component) { component += 10; }

            [Query]
            public void MethodD(ref int component) { component += 20; }
        }
        """;

    /// <summary>
    ///     Runs multiple QueryGenerator instances concurrently to reproduce the race conditions
    ///     a generator causes if it keeps its state in static fields.
    /// </summary>
    [Test]
    [Repeat(10)]
    public void ConcurrentGeneratorRuns_ShouldNotThrow()
    {
        var compilationA = GeneratorHarness.CreateCompilation(SystemSourceA, "TestAssemblyA");
        var compilationB = GeneratorHarness.CreateCompilation(SystemSourceB, "TestAssemblyB");

        var exceptions = new global::System.Collections.Concurrent.ConcurrentBag<Exception>();

        Parallel.For(0, 8, i =>
        {
            try
            {
                var compilation = i % 2 == 0 ? compilationA : compilationB;
                var result = GeneratorHarness.Run(compilation);

                // Each run should produce zero generator diagnostics and zero compilation errors
                Assert.That(result.GeneratorDiagnostics, Is.Empty,
                    $"Iteration {i}: Generator diagnostics should be empty.\n{string.Join("\n", result.GeneratorDiagnostics)}");
                Assert.That(result.CompilationErrors, Is.Empty,
                    $"Iteration {i}: Output compilation should have no errors.\n{string.Join("\n", result.CompilationErrors)}");
            }
            catch (Exception ex)
            {
                exceptions.Add(ex);
            }
        });

        if (!exceptions.IsEmpty)
        {
            Assert.Fail(
                $"Concurrent generator runs failed with {exceptions.Count} exception(s):\n" +
                string.Join("\n---\n", exceptions.Select(e => e.ToString())));
        }
    }
}
