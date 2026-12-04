using Arch.Core;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Tests that the generator reports clear diagnostics for query methods it can not handle, instead of generating broken code.
/// </summary>
[TestFixture]
internal class DiagnosticsTest
{
    private const string Header = """
        using Arch.Buffer;
        using Arch.Core;
        using Arch.Core.Extensions;
        using Arch.System;

        public struct A { public int Value; }
        public struct B { public int Value; }

        """;

    private static GeneratorHarness.Result Run(string systemSource) => GeneratorHarness.Run(Header + systemSource);

    private static void AssertSingleDiagnostic(GeneratorHarness.Result result, string id, DiagnosticSeverity severity)
    {
        Assert.That(result.GeneratorDiagnostics.Select(d => d.Id), Is.EqualTo(new[] { id }), string.Join("\n", result.GeneratorDiagnostics));
        Assert.That(result.GeneratorDiagnostics[0].Severity, Is.EqualTo(severity));
    }

    [Test]
    public void ValidSystem_HasNoDiagnosticsAndCompiles()
    {
        var result = Run("""
            public partial class Mover : BaseSystem<World, float>
            {
                public Mover(World world) : base(world) { }

                [Query]
                public void Move([Data] in float time, ref A a, in B b) { a.Value++; }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty);
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        Assert.That(result.GeneratedSources.Keys, Is.EqualTo(new[] { "Mover.g.cs" }));
    }

    [Test]
    public void NotPartial_IsAnError_AndNothingIsGenerated()
    {
        var result = Run("""
            public class Plain
            {
                [Query]
                public void Move(ref A a) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS001", DiagnosticSeverity.Error);
        Assert.That(result.GeneratedSources, Is.Empty);
        Assert.That(result.GeneratorDiagnostics[0].GetMessage(), Does.Contain("Plain").And.Contain("Move"));
    }

    [Test]
    public void NestedInNotPartialType_IsAnError()
    {
        var result = Run("""
            public class Outer
            {
                public partial class Inner
                {
                    [Query]
                    public void Move(ref A a) { }
                }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS001", DiagnosticSeverity.Error);
    }

    [Test]
    public void OutComponent_IsAnError()
    {
        var result = Run("""
            public partial class Broken
            {
                [Query]
                public void Move(out A a) { a = default; }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS002", DiagnosticSeverity.Error);
    }

    [Test]
    public void RefEntity_IsAnError()
    {
        var result = Run("""
            public partial class Broken
            {
                [Query]
                public void Move(ref Entity entity, ref A a) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS002", DiagnosticSeverity.Error);
    }

    [Test]
    public void ParallelInstanceMethod_IsAnError()
    {
        var result = Run("""
            public partial class Broken
            {
                [Query(Parallel = true)]
                public void Move(ref A a) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS003", DiagnosticSeverity.Error);
    }

    [Test]
    public void ParallelDataByReference_IsAnError()
    {
        var result = Run("""
            public partial class Broken
            {
                [Query(Parallel = true)]
                public static void Move([Data] ref int count, ref A a) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS004", DiagnosticSeverity.Error);
    }

    [Test]
    public void SameGeneratedSignature_IsAnError_AndTheFirstMethodIsStillGenerated()
    {
        var result = Run("""
            public partial class Broken
            {
                [Query]
                public void Move(ref A a) { }

                [Query]
                public void Move(ref B b) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS005", DiagnosticSeverity.Error);
        Assert.That(result.GeneratedSources["Broken.g.cs"], Does.Contain("MoveQuery"));
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
    }

    [Test]
    public void DataThatDoesNotMatchTheSystem_IsAWarning_AndTheCodeStillCompiles()
    {
        var result = Run("""
            public partial class Warned : BaseSystem<World, float>
            {
                public Warned(World world) : base(world) { }

                [Query]
                public void Count([Data] ref int count, ref A a) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS006", DiagnosticSeverity.Warning);
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        Assert.That(result.GeneratedSources["Warned.g.cs"], Does.Contain("CountQuery").And.Not.Contain("CountQuery(World)"));
    }

    [Test]
    public void ManualQuery_DoesNotWarn()
    {
        var result = Run("""
            public partial class Quiet : BaseSystem<World, float>
            {
                public Quiet(World world) : base(world) { }

                [Query(AutoRun = false)]
                public void Count([Data] ref int count, ref A a) { }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty);
    }

    [Test]
    public void ParameterNamedWorld_IsAnError()
    {
        var result = Run("""
            public partial class Broken
            {
                [Query]
                public void Move(ref A world) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS007", DiagnosticSeverity.Error);
    }

    [Test]
    public void OtherAttributesNamedQuery_AreIgnored()
    {
        var result = Run("""
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public class QueryAttribute : System.Attribute { }

            public class NotOurs
            {
                [Query]
                public void Move(ref A a) { }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty);
        Assert.That(result.GeneratedSources, Is.Empty);
    }

    [Test]
    public void GenericAttributes_AreCollected()
    {
        var result = Run("""
            public partial class Filtered
            {
                [Query]
                [All<A>, Any<B>]
                public void Run() { }
            }
            """);

        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        Assert.That(result.GeneratedSources["Filtered.g.cs"], Does.Contain("typeof(global::A)").And.Contain("typeof(global::B)"));
    }

    [Test]
    public void SeveralFilterAttributes_AreAllUsed()
    {
        var result = Run("""
            public partial class Filtered
            {
                [Query]
                [All<A>, All<B>]
                public void Run() { }
            }
            """);

        Assert.That(result.GeneratedSources["Filtered.g.cs"], Does.Contain("new global::Arch.Core.Signature(typeof(global::A), typeof(global::B))"));
    }

    [Test]
    public void DirectStructuralChange_Warns_AndMakesTheSystemExclusive()
    {
        var result = Run("""
            public partial class Killer : BaseSystem<World, float>
            {
                public Killer(World world) : base(world) { }

                [Query]
                public void Kill(in Entity entity, ref A a) { World.Destroy(entity); }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS008", DiagnosticSeverity.Warning);
        Assert.That(result.GeneratorDiagnostics[0].GetMessage(), Does.Contain("Kill").And.Contain("Destroy"));
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        Assert.That(result.GeneratedSources["Killer.g.cs"], Does.Contain("access.RequireExclusive();"));
    }

    [Test]
    public void EntityExtensionStructuralChange_Warns()
    {
        var result = Run("""
            public partial class Adder : BaseSystem<World, float>
            {
                public Adder(World world) : base(world) { }

                [Query]
                public void Add(in Entity entity, ref A a) { entity.Add<B>(); }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS008", DiagnosticSeverity.Warning);
    }

    [Test]
    public void StructuralChangeInHelperMethod_Warns()
    {
        var result = Run("""
            public partial class Helping : BaseSystem<World, float>
            {
                public Helping(World world) : base(world) { }

                [Query]
                public void Run(in Entity entity, ref A a) { Outer(entity); }

                private void Outer(Entity entity) => Inner(entity);

                private void Inner(Entity entity) => World.Remove<A>(entity);
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS008", DiagnosticSeverity.Warning);
        Assert.That(result.GeneratedSources["Helping.g.cs"], Does.Contain("access.RequireExclusive();"));
    }

    [Test]
    public void ReadOnlyWorldCalls_DoNotWarn()
    {
        var result = Run("""
            public partial class Reading : BaseSystem<World, float>
            {
                public Reading(World world) : base(world) { }

                [Query]
                public void Run(in Entity entity, ref A a) { var has = World.Has<B>(entity); World.Get<A>(entity).Value++; }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty);
    }

    [Test]
    public void CommandBufferParameter_IsProvidedByTheSystem_AndDoesNotMakeItExclusive()
    {
        var result = Run("""
            public partial class Recording : BaseSystem<World, float>
            {
                public Recording(World world) : base(world) { }

                [Query]
                public void Kill(in Entity entity, in A a, CommandBuffer buffer) { buffer.Destroy(in entity); }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty);
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        var source = result.GeneratedSources["Recording.g.cs"];
        Assert.That(source, Does.Contain("this.CommandBuffer").And.Contain("this.FlushCommands();").And.Not.Contain("RequireExclusive"));
        Assert.That(source, Does.Contain("public void KillQuery(global::Arch.Core.World world)"));
    }

    [Test]
    public void CommandBufferParameter_PassedByReference_IsAnError()
    {
        var result = Run("""
            public partial class Broken : BaseSystem<World, float>
            {
                public Broken(World world) : base(world) { }

                [Query]
                public void Kill(in A a, ref CommandBuffer buffer) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS002", DiagnosticSeverity.Error);
    }

    [Test]
    public void CommandBufferParameter_OutsideOfSystems_IsPassedInLikeData()
    {
        var result = Run("""
            public partial class Plain
            {
                [Query]
                public void Kill(in Entity entity, in A a, CommandBuffer buffer) { }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty);
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        Assert.That(result.GeneratedSources["Plain.g.cs"], Does.Contain("KillQuery(global::Arch.Core.World world, global::Arch.Buffer.CommandBuffer buffer)"));
    }

    /// <summary>
    ///     The structural queries generate code for the structural pass of Arch, which the released Arch package does not have yet.
    ///     Tests that compile it are skipped when Arch comes from the package, run them with <c>-p:ArchSource=local</c>.
    /// </summary>
    private static void IgnoreWithoutStructuralPass()
    {
        if (typeof(World).Assembly.GetType("Arch.Core.StructuralPass") is null)
        {
            Assert.Ignore("The referenced Arch has no StructuralPass, use -p:ArchSource=local.");
        }
    }

    [Test]
    public void StructuralQuery_DoesNotWarn_AndMakesTheSystemExclusive()
    {
        IgnoreWithoutStructuralPass();
        var result = Run("""
            public partial class Killer : BaseSystem<World, float>
            {
                public Killer(World world) : base(world) { }

                [Query, StructuralChange]
                public void Kill(in Entity entity, ref A a) { World.Destroy(entity); }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty, string.Join("\n", result.GeneratorDiagnostics));
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));

        var source = result.GeneratedSources["Killer.g.cs"];
        Assert.That(source, Does.Contain("BeginStructuralPass").And.Contain("__chunk.Rows<global::A>()"));
        Assert.That(source, Does.Contain("var entity = global::System.Runtime.CompilerServices.Unsafe.Add(ref __entities, __index);"));
        Assert.That(source, Does.Contain("access.RequireExclusive();"));
    }

    [Test]
    public void StructuralQuery_CarriesOnlyTheComponentsItWritesTo()
    {
        IgnoreWithoutStructuralPass();
        var result = Run("""
            public partial class Mixed : BaseSystem<World, float>
            {
                public Mixed(World world) : base(world) { }

                [Query, StructuralChange]
                public void Both(in Entity entity, ref A a, in B b) { World.Add(entity, 1); }

                [Query, StructuralChange]
                public void ReadOnly(in Entity entity, in A a, in B b) { World.Add(entity, 1); }
            }
            """);

        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));

        var source = result.GeneratedSources["Mixed.g.cs"];
        Assert.That(source, Does.Contain("__chunk.Rows<global::A>()"));
        Assert.That(source, Does.Contain("__chunk.Rows()"));
    }

    [Test]
    public void StructuralQuery_WithMoreWrittenComponentsThanGenericRowsExist_PassesTheirTypes()
    {
        IgnoreWithoutStructuralPass();
        var components = string.Join("\n", Enumerable.Range(0, 11).Select(index => $"public struct C{index} {{ public int Value; }}"));
        var parameters = string.Join(", ", Enumerable.Range(0, 11).Select(index => $"ref C{index} c{index}"));
        var result = Run($$"""
            {{components}}

            public partial class Wide : BaseSystem<World, float>
            {
                public Wide(World world) : base(world) { }

                [Query, StructuralChange]
                public void Run(in Entity entity, {{parameters}}) { World.Add(entity, 1); }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty, string.Join("\n", result.GeneratorDiagnostics));
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
        Assert.That(result.GeneratedSources["Wide.g.cs"], Does.Contain("__chunk.Rows(Run_CarriedTypes)").And.Contain("global::Arch.Core.Component<global::C10>.ComponentType"));
    }

    [Test]
    public void StructuralQuery_WithDataAndBuffer_PassesThemToTheChunkMethod()
    {
        IgnoreWithoutStructuralPass();
        var result = Run("""
            public partial class Buffered : BaseSystem<World, float>
            {
                public Buffered(World world) : base(world) { }

                [Query, StructuralChange]
                public void Run([Data] in float time, in Entity entity, ref A a, CommandBuffer buffer) { World.Add(entity, 1); }
            }
            """);

        Assert.That(result.GeneratorDiagnostics, Is.Empty, string.Join("\n", result.GeneratorDiagnostics));
        Assert.That(result.CompilationErrors, Is.Empty, string.Join("\n", result.CompilationErrors));
    }

    [Test]
    public void ParallelStructuralQuery_IsAnError_AndNothingIsGenerated()
    {
        var result = Run("""
            public partial class Both : BaseSystem<World, float>
            {
                public Both(World world) : base(world) { }

                [Query(Parallel = true), StructuralChange]
                public static void Run(ref A a) { }
            }
            """);

        AssertSingleDiagnostic(result, "ARCHSYS009", DiagnosticSeverity.Error);
        Assert.That(result.GeneratedSources, Is.Empty);
    }
}
