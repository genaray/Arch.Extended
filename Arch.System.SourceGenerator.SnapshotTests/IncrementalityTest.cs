using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Tests that the generator only does work again when something it generates from changed, which keeps the IDE responsive while typing.
///     A source that was not generated again is the same instance as in the previous run.
/// </summary>
[TestFixture]
internal class IncrementalityTest
{
    private const string Source = """
        using Arch.Core;
        using Arch.System;

        public struct A { public int Value; }

        public partial class Mover : BaseSystem<World, float>
        {
            public Mover(World world) : base(world) { }

            [Query]
            public void Move(ref A a) { a.Value++; }
        }
        """;

    private static (GeneratorDriver Driver, CSharpCompilation Compilation, SourceText Text) First()
    {
        var compilation = GeneratorHarness.CreateCompilation(Source, "Incremental");
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new QueryGenerator());
        driver = driver.RunGenerators(compilation);
        return (driver, compilation, GeneratedText(driver));
    }

    private static SourceText GeneratedText(GeneratorDriver driver)
    {
        return driver.GetRunResult().Results.Single().GeneratedSources.Single().SourceText;
    }

    [Test]
    public void UnrelatedChange_DoesNotGenerateAgain()
    {
        var (driver, compilation, first) = First();

        var changed = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("public class Unrelated { public void Method() { } }", (CSharpParseOptions)compilation.SyntaxTrees.Single().Options));
        driver = driver.RunGenerators(changed);

        Assert.That(GeneratedText(driver), Is.SameAs(first));
    }

    [Test]
    public void ChangedMethodBody_DoesNotGenerateAgain()
    {
        var (driver, compilation, first) = First();

        var tree = compilation.SyntaxTrees.Single();
        var newTree = CSharpSyntaxTree.ParseText(Source.Replace("a.Value++;", "a.Value += 2; a.Value -= 1;"), (CSharpParseOptions)tree.Options);
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(tree, newTree));

        Assert.That(GeneratedText(driver), Is.SameAs(first));
    }

    [Test]
    public void ChangedSignature_GeneratesAgain()
    {
        var (driver, compilation, first) = First();

        var tree = compilation.SyntaxTrees.Single();
        var newTree = CSharpSyntaxTree.ParseText(Source.Replace("ref A a", "in A a"), (CSharpParseOptions)tree.Options);
        driver = driver.RunGenerators(compilation.ReplaceSyntaxTree(tree, newTree));

        Assert.That(GeneratedText(driver), Is.Not.SameAs(first));
    }
}
