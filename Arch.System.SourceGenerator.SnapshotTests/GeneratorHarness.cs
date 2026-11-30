using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Compiles source code in memory and runs the <see cref="QueryGenerator"/> on it.
/// </summary>
internal static class GeneratorHarness
{
    /// <summary>
    ///     What running the generator on a source produced.
    /// </summary>
    /// <param name="GeneratorDiagnostics">The diagnostics the generator reported.</param>
    /// <param name="CompilationErrors">The errors of the compilation including the generated code.</param>
    /// <param name="GeneratedSources">The generated files, by their name.</param>
    internal sealed record Result(
        ImmutableArray<Diagnostic> GeneratorDiagnostics,
        ImmutableArray<Diagnostic> CompilationErrors,
        IReadOnlyDictionary<string, string> GeneratedSources);

    public static CSharpCompilation CreateCompilation(string source, string assemblyName)
    {
        var syntaxTree = CSharpSyntaxTree.ParseText(source, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview));

        var baseAssemblyPath = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var systemAssemblies = Directory.GetFiles(baseAssemblyPath)
            .Where(x => !x.EndsWith("Native.dll"))
            .Where(x =>
            {
                var filename = Path.GetFileName(x);
                return filename.StartsWith("System") || filename is "mscorlib.dll" or "netstandard.dll";
            });

        var references = new List<string>
        {
            typeof(Arch.Core.World).Assembly.Location,
            typeof(QueryAttribute).Assembly.Location,
            typeof(CommunityToolkit.HighPerformance.ArrayExtensions).Assembly.Location
        };
        references.AddRange(systemAssemblies);

        return CSharpCompilation.Create(assemblyName, new[] { syntaxTree },
            references.Select(r => MetadataReference.CreateFromFile(r)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    public static Result Run(string source, string assemblyName = "TestAssembly")
    {
        return Run(CreateCompilation(source, assemblyName));
    }

    public static Result Run(CSharpCompilation compilation)
    {
        // The generated code has to be parsed with the options of the source, otherwise the language versions differ.
        var parseOptions = (CSharpParseOptions)compilation.SyntaxTrees.First().Options;
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new[] { new QueryGenerator().AsSourceGenerator() }, parseOptions: parseOptions);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var outputCompilation, out var diagnostics);

        var errors = outputCompilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();

        var sources = driver.GetRunResult().GeneratedTrees.ToDictionary(tree => Path.GetFileName(tree.FilePath), tree => tree.GetText().ToString());
        return new Result(diagnostics, errors, sources);
    }
}
