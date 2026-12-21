using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Checks that structural change detection treats project and assembly references alike.
/// </summary>
[TestFixture]
internal class CrossProjectTest
{
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void ExternalHelper_OnlyTheAttributeDeterminesStructuralChange(bool projectReference, bool marked)
    {
        var library = GeneratorHarness.CreateCompilation($$"""
            using Arch.Core;

            public static class External
            {
                {{(marked ? "[StructuralChange]" : "")}}
                public static void Change(World world, Entity entity) => world.Destroy(entity);
            }
            """, "Helpers");

        // A project reference can expose the helper's syntax tree to the consumer. A DLL reference cannot.
        using var image = new MemoryStream();
        var emit = library.Emit(image);
        Assert.That(emit.Success, Is.True, string.Join("\n", emit.Diagnostics));
        MetadataReference reference = projectReference
            ? library.ToMetadataReference()
            : MetadataReference.CreateFromImage(image.ToArray());

        var consumer = GeneratorHarness.CreateCompilation("""
            using Arch.Core;
            using Arch.System;

            public struct A { public int Value; }

            public partial class Caller : BaseSystem<World, float>
            {
                public Caller(World world) : base(world) { }

                [Query]
                public void Run(in Entity entity, ref A a) => Help(entity);

                private void Help(Entity entity) => External.Change(World, entity);
            }

            public partial class Unrelated : BaseSystem<World, float>
            {
                public Unrelated(World world) : base(world) { }

                [Query]
                public void Tick(ref A a) { a.Value++; }
            }
            """, "Consumer").AddReferences(reference);
        var result = GeneratorHarness.Run(consumer);

        Assert.That(result.GeneratorDiagnostics.Select(d => d.Id), Is.EqualTo(marked ? new[] { "ARCHSYS008" } : Array.Empty<string>()),
            string.Join("\n", result.GeneratorDiagnostics));
        if (marked)
        {
            Assert.That(result.GeneratorDiagnostics[0].Severity, Is.EqualTo(DiagnosticSeverity.Warning));
        }

        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        var caller = result.GeneratedSources["Caller.g.cs"];
        Assert.That(caller, Does.Contain("RunQuery("));
        Assert.That(caller.Contains("access.RequireExclusive();"), Is.EqualTo(marked));
        Assert.That(result.GeneratedSources["Unrelated.g.cs"],
            Does.Contain("TickQuery(").And.Not.Contain("access.RequireExclusive();"));
    }
}
