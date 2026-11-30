using static Arch.System.SourceGenerator.TemplateText;

namespace Arch.System.SourceGenerator;

/// <summary>
///     The <see cref="QueryTemplates"/> class
///     holds the templates of the code that iterates the chunks of a query and calls the query method for each entity.
/// </summary>
/// <remarks>
///     <para>
///         Every query method gets the members below, named after its unique name, see <see cref="SystemTemplates"/>. The templates are written like the code they generate,
///         the <c>{{holes}}</c> are filled by the small helpers underneath. All queries have a description, which is created once because it never changes.
///     </para>
///     <para>
///         A sequential query additionally has a <c>QueryCache</c> field, which is static if the query method is, and a method that iterates it.
///         The cache looks the query up in the world once, so repeated calls do not search the world again. The method goes through all chunks and, per chunk,
///         resolves the first element of every component array once. Entities are then reached by index with <c>Unsafe.Add</c>,
///         which avoids bounds checks and keeps the loop free of allocations.
///     </para>
///     <para>
///         A parallel query has no cache and instead a job struct that copies the data parameters and runs the same chunk body, because the job
///         runs on other threads and has no access to the instance. The query method is static and hands the job to the world.
///     </para>
///     <para>
///         The commands of a <c>CommandBuffer</c> parameter are played back after the iteration, because the world must not change while it is iterated.
///         <c>FlushCommands</c> skips that while a <c>ParallelGroup</c> runs systems at the same time, the group plays the commands back when nothing else runs.
///     </para>
/// </remarks>
internal static class QueryTemplates
{
    /// <summary>
    ///     The attribute in front of generated query methods and phase overrides, which are small and called once per update.
    /// </summary>
    public const string AggressiveInlining = "[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]";

    /// <summary>
    ///     Writes the members of one query: its description, then its job and method if it is parallel and its cache and method otherwise.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="uniqueName">A name which is unique among all queries of the type, also if methods are overloaded.</param>
    /// <returns>The members, separated by blank lines.</returns>
    public static string Query(QueryModel query, string uniqueName)
    {
        return query.IsParallel
            ? Paragraphs(Description(query, uniqueName), Job(query, uniqueName), ParallelMethod(query, uniqueName))
            : Paragraphs(Description(query, uniqueName), Cache(query, uniqueName), SequentialMethod(query, uniqueName));
    }

    /// <summary>
    ///     The name of the field that stores the cached query of a query method.
    /// </summary>
    /// <param name="uniqueName">The unique name of the query.</param>
    /// <returns>The name of the field.</returns>
    public static string CacheField(string uniqueName) => $"_{uniqueName}_Cache";

    /// <summary>
    ///     The name of the field that stores the <c>QueryDescription</c> of a query.
    /// </summary>
    /// <param name="uniqueName">The unique name of the query.</param>
    /// <returns>The name of the field.</returns>
    public static string DescriptionField(string uniqueName) => $"{uniqueName}_QueryDescription";

    /// <summary>
    ///     The static field that stores what the query asks for, one <c>Signature</c> per kind of filter.
    /// </summary>
    private static string Description(QueryModel query, string uniqueName)
    {
        return $$"""
            private static readonly global::Arch.Core.QueryDescription {{DescriptionField(uniqueName)}} = new global::Arch.Core.QueryDescription(
                all: {{Signature(query.All)}},
                any: {{Signature(query.Any)}},
                none: {{Signature(query.None)}},
                exclusive: {{Signature(query.Exclusive)}});
            """;
    }

    /// <summary>
    ///     The field that caches the query of a sequential query method, it is static if the method is.
    /// </summary>
    private static string Cache(QueryModel query, string uniqueName)
    {
        return $$"""
            private {{Static(query)}}readonly global::Arch.System.QueryCache {{CacheField(uniqueName)}} = new global::Arch.System.QueryCache();
            """;
    }

    /// <summary>
    ///     The method that iterates a sequential query on the calling thread.
    ///     The commands of the buffer are applied now that nothing iterates anymore, unless a parallel group does it for all of its systems.
    /// </summary>
    private static string SequentialMethod(QueryModel query, string uniqueName)
    {
        var hasBuffer = query.BufferParameter is not null;
        var bufferLocal = hasBuffer ? "var __buffer = this.CommandBuffer;" : "";
        var flush = hasBuffer ? "this.FlushCommands();" : "";

        return $$"""
            {{AggressiveInlining}}
            public {{Static(query)}}void {{query.MethodName}}Query({{MethodParameters(query)}})
            {
                {{bufferLocal}}
                foreach (ref var __chunk in {{CacheField(uniqueName)}}.Get(world, in {{DescriptionField(uniqueName)}}))
                {
                    {{ChunkBody(query).Indent(8)}}
                }
                {{flush}}
            }
            """;
    }

    /// <summary>
    ///     The struct that carries the data parameters of a parallel query into the job and runs the chunk body for each chunk it is given.
    /// </summary>
    private static string Job(QueryModel query, string uniqueName)
    {
        return $$"""
            private struct {{uniqueName}}QueryJobChunk : global::Arch.Core.IChunkJob
            {
                {{DataFields(query).Indent(4)}}

                public void Execute(ref global::Arch.Core.Chunk __chunk)
                {
                    {{ChunkBody(query).Indent(8)}}
                }
            }
            """;
    }

    /// <summary>
    ///     The static method that creates the job of a parallel query and hands it to the world.
    /// </summary>
    private static string ParallelMethod(QueryModel query, string uniqueName)
    {
        return $$"""
            {{AggressiveInlining}}
            public static void {{query.MethodName}}Query({{MethodParameters(query)}})
            {
                var job = new {{uniqueName}}QueryJobChunk{{JobInitializer(query)}};
                world.InlineParallelChunkQuery(in {{DescriptionField(uniqueName)}}, job);
            }
            """;
    }

    /// <summary>
    ///     The code that goes through all entities of one chunk, shared by the sequential and the parallel query.
    ///     The first element of the entity array and of each component array is resolved once per chunk,
    ///     the entity and the components are then reached by index and named like the parameters of the query method.
    /// </summary>
    private static string ChunkBody(QueryModel query)
    {
        return $$"""
            {{FirstElements(query)}}
            foreach (var __index in __chunk)
            {
                {{ElementsAtIndex(query).Indent(4)}}
                {{query.MethodName}}({{Arguments(query)}});
            }
            """;
    }

    private static string Static(QueryModel query) => query.IsStatic ? "static " : string.Empty;

    /// <summary>
    ///     A set of component types as <c>Signature</c>, <c>Signature.Null</c> if the set is empty.
    /// </summary>
    private static string Signature(EquatableArray<string> types)
    {
        if (types.Count == 0)
        {
            return "global::Arch.Core.Signature.Null";
        }

        return $"new global::Arch.Core.Signature({string.Join(", ", types.Select(type => $"typeof({type})"))})";
    }

    /// <summary>
    ///     The parameters of a generated query method, which are the world followed by the data parameters.
    /// </summary>
    private static string MethodParameters(QueryModel query)
    {
        var data = query.DataParameters.Select(parameter => parameter.Declaration);
        return string.Join(", ", new[] { "global::Arch.Core.World world" }.Concat(data));
    }

    /// <summary>
    ///     The fields of the job, one for each data parameter.
    /// </summary>
    private static string DataFields(QueryModel query)
    {
        return string.Join("\n", query.DataParameters.Select(parameter => $"public {parameter.DisplayType} {parameter.Name};"));
    }

    /// <summary>
    ///     The initializer of the job, which copies the data parameters into it.
    /// </summary>
    private static string JobInitializer(QueryModel query)
    {
        var assignments = string.Join(", ", query.DataParameters.Select(parameter => $"{parameter.Name} = {parameter.Name}"));
        return assignments.Length == 0 ? "()" : $" {{ {assignments} }}";
    }

    /// <summary>
    ///     The references to the first element of the entity array and of each component array of the chunk.
    /// </summary>
    private static string FirstElements(QueryModel query)
    {
        var lines = new List<string>();
        if (query.EntityParameter is not null)
        {
            lines.Add("ref var __entities = ref __chunk.Entity(0);");
        }

        var index = 0;
        foreach (var component in query.ComponentParameters)
        {
            lines.Add($"ref var __first{index++} = ref __chunk.GetFirst<{component.ClrType}>();");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    ///     The references to the entity and the components at the current index.
    /// </summary>
    private static string ElementsAtIndex(QueryModel query)
    {
        var lines = new List<string>();
        if (query.EntityParameter is { } entity)
        {
            lines.Add($"ref readonly var {entity.Name} = ref global::System.Runtime.CompilerServices.Unsafe.Add(ref __entities, __index);");
        }

        var index = 0;
        foreach (var component in query.ComponentParameters)
        {
            lines.Add($"ref var {component.Name} = ref global::System.Runtime.CompilerServices.Unsafe.Add(ref __first{index++}, __index);");
        }

        return string.Join("\n", lines);
    }

    /// <summary>
    ///     The arguments of the call to the query method, in the order of its parameters. The buffer is passed from the variable the generated code created.
    /// </summary>
    private static string Arguments(QueryModel query)
    {
        return string.Join(", ", query.Parameters.Select(parameter => parameter.Modifier + (parameter.Role == ParameterRole.Buffer ? "__buffer" : parameter.Name)));
    }
}
