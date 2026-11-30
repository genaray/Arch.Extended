using Microsoft.CodeAnalysis;
using static Arch.System.SourceGenerator.TemplateText;

namespace Arch.System.SourceGenerator;

/// <summary>
///     The <see cref="SystemTemplates"/> class
///     holds the template of the generated file of a type and the templates of the members that let a type derived from <c>BaseSystem</c> run its queries.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="Render"/> is the last step of the generator and writes one file per type that has at least one valid query. The file looks like this:
///     </para>
///     <code>
///     // &lt;auto-generated/&gt;
///     #nullable enable
///
///     namespace My.Namespace                 // left out for the global namespace
///     {
///         partial class Outer                // one partial declaration per type the type is nested in
///         {
///             partial class MySystem
///             {
///                 ...members of each query, see QueryTemplates...
///                 ...members of the system...
///             }
///         }
///     }
///     </code>
///     <para>
///         The members are written in the order the queries were declared in, which <see cref="QueryParser.ParseSystems"/> makes independent of the order the compiler hands out the files in.
///         The members of the system, which only exist for types derived from <c>BaseSystem</c>, follow the members of all queries. Which of them are written depends on <see cref="SystemInfo"/>, in this order:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <c>RunQueries(SystemPhase phase, in TData data)</c> calls the queries that run automatically, see <see cref="QueryModel.AutoRun"/>, ordered by
///                 <see cref="QueryModel.Order"/> inside of a <c>switch</c> over the phase. It is <c>protected virtual</c> so derived systems can extend it,
///                 <c>protected override</c> if a base class has queries as well, which are run first through <c>base.RunQueries</c>, and <c>private</c> for sealed types.
///                 Only queries that need nothing but the phase data can run automatically, see <see cref="QueryModel.CanRunWith"/>.
///             </description>
///         </item>
///         <item>
///             <description>
///                 One <c>override</c> of <c>BeforeUpdate</c>, <c>Update</c> and <c>AfterUpdate</c> for every phase that has automatic queries and is not overridden by hand.
///                 It only forwards to <c>RunQueries</c>, so the phase methods are one place to start from, also for derived systems.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <c>DescribeAccess(ComponentAccess access)</c> declares which components the queries read and write, so a parallel group knows which systems may run at the same time.
///                 A component taken by <c>ref</c> is written, everything else is read, and a component that is written is not reported as read as well.
///                 Queries which can touch more than their parameters declare the system as exclusive, see <see cref="RequiresExclusiveAccess"/>.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <c>PrepareQueries()</c> resolves the cached query of every sequential query method. A group calls it on one thread before systems run at the same time,
///                 since the cache is filled lazily and must not be filled by several threads at once.
///             </description>
///         </item>
///     </list>
///     <para>
///         Both <c>DescribeAccess</c> and <c>PrepareQueries</c> are left out if a phase method was written by hand: the generator then does not know what the system really does,
///         and the inherited <c>BaseSystem</c> versions, which make the system exclusive, stay in charge.
///     </para>
/// </remarks>
internal static class SystemTemplates
{
    private static readonly QueryPhase[] Phases = { QueryPhase.BeforeUpdate, QueryPhase.Update, QueryPhase.AfterUpdate };

    /// <summary>
    ///     Writes the source of one type.
    /// </summary>
    /// <param name="system">The <see cref="SystemModel"/> of the type.</param>
    /// <returns>The source code.</returns>
    public static string Render(SystemModel system)
    {
        var queries = system.Queries.ToList();
        var uniqueNames = CreateUniqueNames(queries);

        var members = new List<string>();
        for (var index = 0; index < queries.Count; index++)
        {
            members.Add(QueryTemplates.Query(queries[index], uniqueNames[index]));
        }

        if (system.Type.System is { } info)
        {
            members.AddRange(SystemMembers(queries, uniqueNames, info));
        }

        var declaration = Paragraphs(members);
        foreach (var scope in system.Type.Scopes.Reverse())
        {
            declaration = Block($"partial {scope.Declaration}", declaration);
        }

        if (system.Type.Namespace is not null)
        {
            declaration = Block($"namespace {system.Type.Namespace}", declaration);
        }

        return Clean($$"""
            // <auto-generated/>
            #nullable enable

            {{declaration}}

            """);
    }

    /// <summary>
    ///     Gives every query a name for its fields and types, overloaded methods get a number.
    ///     The first method keeps its name, the second one becomes <c>Name2</c>, so adding an overload does not rename the members of existing queries.
    /// </summary>
    private static List<string> CreateUniqueNames(List<QueryModel> queries)
    {
        var counts = new Dictionary<string, int>();
        var names = new List<string>(queries.Count);
        foreach (var query in queries)
        {
            counts.TryGetValue(query.MethodName, out var count);
            counts[query.MethodName] = count + 1;
            names.Add(count == 0 ? query.MethodName : $"{query.MethodName}{count + 1}");
        }

        return names;
    }

    /// <summary>
    ///     The members of a system in the order they are written, members that are not needed are left out.
    /// </summary>
    private static IEnumerable<string> SystemMembers(List<QueryModel> queries, List<string> uniqueNames, SystemInfo info)
    {
        var automatic = queries.Where(query => query.AutoRun && query.CanRunWith(info.DataType)).ToList();

        yield return RunQueries(automatic, info);

        foreach (var phase in Phases)
        {
            if (!info.Overrides(phase) && automatic.Any(query => query.Phase == phase))
            {
                yield return PhaseOverride(phase, info);
            }
        }

        if (!info.OverridesAnyPhase)
        {
            yield return DescribeAccess(queries, info);
            yield return PrepareQueries(queries, uniqueNames, info);
        }
    }

    /// <summary>
    ///     <c>RunQueries</c>, which first lets the base type run its queries and then runs the automatic queries of each phase.
    /// </summary>
    private static string RunQueries(List<QueryModel> automatic, SystemInfo info)
    {
        var baseCall = info.BaseHasQueries ? "base.RunQueries(phase, in data);" : "";

        return $$"""
            {{RunQueriesModifier(info)}} void RunQueries(global::Arch.System.SystemPhase phase, in {{info.DataType}} data)
            {
                {{baseCall}}
                {{PhaseSwitch(automatic).Indent(4)}}
            }
            """;
    }

    /// <summary>
    ///     The <c>switch</c> over the phase, with the queries of each phase ordered by <see cref="QueryModel.Order"/>. Nothing if no query runs automatically.
    /// </summary>
    private static string PhaseSwitch(List<QueryModel> automatic)
    {
        var phases = Phases.Where(phase => automatic.Any(query => query.Phase == phase)).ToList();
        if (phases.Count == 0)
        {
            return "";
        }

        var cases = string.Join("\n", phases.Select(phase => PhaseCase(phase, automatic.Where(query => query.Phase == phase).OrderBy(query => query.Order))));

        return $$"""
            switch (phase)
            {
                {{cases.Indent(4)}}
            }
            """;
    }

    /// <summary>
    ///     The <c>case</c> of one phase, which calls its queries.
    /// </summary>
    private static string PhaseCase(QueryPhase phase, IEnumerable<QueryModel> queries)
    {
        var calls = string.Join("\n", queries.Select(QueryCall));

        return $$"""
            case global::Arch.System.SystemPhase.{{phase}}:
                {{calls.Indent(4)}}
                break;
            """;
    }

    /// <summary>
    ///     The override of a phase method that forwards to <c>RunQueries</c>.
    /// </summary>
    private static string PhaseOverride(QueryPhase phase, SystemInfo info)
    {
        return $$"""
            {{QueryTemplates.AggressiveInlining}}
            public override void {{phase}}(in {{info.DataType}} data)
            {
                RunQueries(global::Arch.System.SystemPhase.{{phase}}, in data);
            }
            """;
    }

    /// <summary>
    ///     <c>DescribeAccess</c>, which declares every component of the queries once: written ones first, then the ones that are only read.
    /// </summary>
    private static string DescribeAccess(List<QueryModel> queries, SystemInfo info)
    {
        var baseCall = info.BaseHasQueries ? "base.DescribeAccess(access);" : "";
        var calls = AccessCalls(queries);

        return $$"""
            public override void DescribeAccess(global::Arch.System.ComponentAccess access)
            {
                {{baseCall}}
                {{calls.Indent(4)}}
            }
            """;
    }

    /// <summary>
    ///     The calls that declare the components of all queries, followed by the request for exclusive access if a query needs it.
    /// </summary>
    private static string AccessCalls(List<QueryModel> queries)
    {
        var writes = new List<string>();
        var reads = new List<string>();
        foreach (var component in queries.SelectMany(query => query.ComponentParameters))
        {
            var target = component.RefKind == RefKind.Ref ? writes : reads;
            if (!target.Contains(component.ClrType))
            {
                target.Add(component.ClrType);
            }
        }

        var calls = writes.Select(type => $"access.Write<{type}>();")
            .Concat(reads.Where(type => !writes.Contains(type)).Select(type => $"access.Read<{type}>();"))
            .ToList();

        if (queries.Any(RequiresExclusiveAccess))
        {
            calls.Add("access.RequireExclusive();");
        }

        return string.Join("\n", calls);
    }

    /// <summary>
    ///     Parallel queries use the shared job scheduler, which must only be used from the main thread.
    ///     A query without components can only work through the world or the instance, which is not known and therefore treated as touching everything.
    ///     A query that changes the structure of the world itself must not run next to anything else.
    /// </summary>
    private static bool RequiresExclusiveAccess(QueryModel query)
    {
        return query.IsParallel || query.MakesStructuralChanges || !query.ComponentParameters.Any();
    }

    /// <summary>
    ///     <c>PrepareQueries</c>, which resolves the cached query of every sequential query method. Parallel queries have no cache.
    ///     Nothing if there is nothing to prepare, also not by a base type.
    /// </summary>
    private static string PrepareQueries(List<QueryModel> queries, List<string> uniqueNames, SystemInfo info)
    {
        var prepared = Enumerable.Range(0, queries.Count)
            .Where(index => !queries[index].IsParallel)
            .Select(index => $"{QueryTemplates.CacheField(uniqueNames[index])}.Get(World, in {QueryTemplates.DescriptionField(uniqueNames[index])}).GetArchetypeIterator();")
            .ToList();

        if (prepared.Count == 0 && !info.BaseHasQueries)
        {
            return "";
        }

        var baseCall = info.BaseHasQueries ? "base.PrepareQueries();" : "";
        var calls = string.Join("\n", prepared);

        return $$"""
            public override void PrepareQueries()
            {
                {{baseCall}}
                {{calls.Indent(4)}}
            }
            """;
    }

    /// <summary>
    ///     The accessibility of <c>RunQueries</c>: derived systems extend it if the base type has queries, otherwise only a type that can be derived from lets them.
    /// </summary>
    private static string RunQueriesModifier(SystemInfo info)
    {
        if (info.BaseHasQueries)
        {
            return "protected override";
        }

        return info.IsSealed ? "private" : "protected virtual";
    }

    /// <summary>
    ///     The call of a generated query method inside of <c>RunQueries</c>, which passes the world and the phase data as the data parameters ask for it.
    /// </summary>
    private static string QueryCall(QueryModel query)
    {
        var data = query.DataParameters.Select(parameter => parameter.RefKind == RefKind.In ? "in data" : "data");
        return $"{query.MethodName}Query({string.Join(", ", new[] { "World" }.Concat(data))});";
    }
}

/// <summary>
///     The <see cref="TemplateText"/> class
///     has the helpers the templates share, which put the pieces of the generated code together.
/// </summary>
/// <remarks>
///     A hole of a template is written at the column the code it fills in has, and the template is written with the indentation of the code it generates.
///     A hole that has several lines is passed through <see cref="Indent"/> with that column, so the lines it adds are in line with the first one.
///     A hole which has nothing to add, like the <c>base</c> call of a type without a base type that has queries, is an empty text and leaves a line of whitespace.
///     <see cref="Clean"/> removes those lines once the whole file is written. Because of that, blank lines of a template have to be empty.
/// </remarks>
internal static class TemplateText
{
    /// <summary>
    ///     Indents all lines but the first one, which is already at the right column in the template. Empty lines stay empty.
    ///     The text may come from a template that was saved with Windows line endings, they are turned into <c>\n</c> first: a <c>\r</c> would make a blank line look like a line with text.
    /// </summary>
    /// <param name="text">The text with one or more lines.</param>
    /// <param name="spaces">The amount of spaces to put in front of the lines.</param>
    /// <returns>The indented text.</returns>
    public static string Indent(this string text, int spaces)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var padding = new string(' ', spaces);
        for (var index = 1; index < lines.Length; index++)
        {
            if (lines[index].Length > 0)
            {
                lines[index] = padding + lines[index];
            }
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    ///     Puts the parts together with an empty line in between, parts that are empty are left out.
    /// </summary>
    /// <param name="parts">The parts.</param>
    /// <returns>The joined text.</returns>
    public static string Paragraphs(IEnumerable<string> parts)
    {
        return string.Join("\n\n", parts.Where(part => part.Length > 0));
    }

    /// <inheritdoc cref="Paragraphs(IEnumerable{string})"/>
    public static string Paragraphs(params string[] parts)
    {
        return Paragraphs((IEnumerable<string>)parts);
    }

    /// <summary>
    ///     Wraps the body in a header followed by braces, for example a namespace or a type.
    /// </summary>
    /// <param name="header">The line in front of the opening brace.</param>
    /// <param name="body">The text between the braces.</param>
    /// <returns>The block.</returns>
    public static string Block(string header, string body)
    {
        return $$"""
            {{header}}
            {
                {{body.Indent(4)}}
            }
            """;
    }

    /// <summary>
    ///     Finishes a generated file: uses the line endings of a line feed, regardless of the ones the source of the templates has,
    ///     and removes the lines that only hold whitespace, which are the holes that had nothing to add.
    /// </summary>
    /// <param name="source">The generated file.</param>
    /// <returns>The final source code.</returns>
    public static string Clean(string source)
    {
        var lines = source.Replace("\r\n", "\n").Split('\n');
        return string.Join("\n", lines.Where(line => line.Length == 0 || line.Trim().Length > 0));
    }
}
