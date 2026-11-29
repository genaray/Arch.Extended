using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Arch.System.SourceGenerator;

/// <summary>
///     Generates the query methods of methods marked with <c>[Query]</c> and the members that run them as part of a system.
/// </summary>
/// <remarks>
///     <para>
///         The generator is an incremental pipeline. It collects the symbols into small models and generates the code from nothing but those models:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <b>Collect</b>: <see cref="QueryParser.IsCandidate"/> picks methods with a query attribute by syntax alone, which is cheap enough to run for every node.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <b>Parse</b>: <see cref="QueryParser"/> reads each candidate, with the type around it, into the models of <c>Model.cs</c> and groups them into one <see cref="SystemModel"/> per type.
///                 The models hold no symbols or syntax, so the compiler can compare two runs by value and does not generate the files of types whose model did not change.
///                 Problems are stored in the models as <see cref="DiagnosticModel"/>s, and methods with errors are not part of them, so one broken method does not stop the others from being generated.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <b>Report</b>: the diagnostics of a <see cref="SystemModel"/> are reported, see <see cref="Descriptors"/>.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <b>Generate</b>: <see cref="SystemTemplates"/> writes one file per type, with <see cref="QueryTemplates"/> for the queries and the members that make a <c>BaseSystem</c> run them.
///             </description>
///         </item>
///     </list>
///     <para>
///         The generator keeps no state, since several instances can run at the same time during parallel builds.
///     </para>
/// </remarks>
[Generator]
public class QueryGenerator : IIncrementalGenerator
{
    /// <inheritdoc cref="IIncrementalGenerator.Initialize"/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // 1. Collect the methods that might be queries and 2. parse them and their types into models.
        var systems = context.SyntaxProvider
            .CreateSyntaxProvider(QueryParser.IsCandidate, QueryParser.ParseMethod)
            .Where(static method => method is not null)
            .Select(static (method, _) => method!)
            .Collect()
            .Select(static (methods, _) => QueryParser.ParseSystems(methods))
            .SelectMany(static (systems, _) => systems);

        // 3. Report the diagnostics and 4. generate the source of each type.
        context.RegisterSourceOutput(systems, static (productionContext, system) =>
        {
            ReportDiagnostics(productionContext, system);
            GenerateSource(productionContext, system);
        });
    }

    /// <summary>
    ///     Reports the problems found with a type and its query methods.
    /// </summary>
    /// <param name="context">The <see cref="SourceProductionContext"/>.</param>
    /// <param name="system">The <see cref="SystemModel"/> of the type.</param>
    private static void ReportDiagnostics(SourceProductionContext context, SystemModel system)
    {
        foreach (var diagnostic in system.Diagnostics)
        {
            var location = diagnostic.Location?.ToLocation();
            context.ReportDiagnostic(Diagnostic.Create(Descriptors.Get(diagnostic.Id), location, diagnostic.Arguments.Cast<object>().ToArray()));
        }
    }

    /// <summary>
    ///     Adds the generated file of a type, if it has any valid query.
    /// </summary>
    /// <param name="context">The <see cref="SourceProductionContext"/>.</param>
    /// <param name="system">The <see cref="SystemModel"/> of the type.</param>
    private static void GenerateSource(SourceProductionContext context, SystemModel system)
    {
        if (system.Queries.Count == 0)
        {
            return;
        }

        context.AddSource(system.Type.HintName, SourceText.From(SystemTemplates.Render(system), Encoding.UTF8));
    }
}
