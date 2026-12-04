using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arch.System.SourceGenerator;

/// <summary>
///     The <see cref="QueryParser"/> class
///     turns query methods, and the types around them, from syntax and symbols into the models of <c>Model.cs</c>.
///     After this step no symbols are kept, which allows the incremental generator to cache the result.
/// </summary>
/// <remarks>
///     <para>
///         The work happens in three stages, in the order the members are written in:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <see cref="IsCandidate"/> runs for every syntax node of the compilation and therefore only looks at the syntax.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <see cref="ParseMethod"/> runs for the few candidates and may use the semantic model. It reads the method with the type around it into a <see cref="QueryMethodModel"/>.
///                 Problems which belong to a single method are stored in it as <see cref="DiagnosticModel"/>s instead of being reported right away.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <see cref="ParseSystems"/> collects the methods of all partial declarations of a type into one <see cref="SystemModel"/> and adds the problems that only show when methods
///                 are seen together, like a type that is not partial or two methods that generate the same one. Methods with errors are not part of the model, so one broken method does not stop the others from being generated.
///             </description>
///         </item>
///     </list>
/// </remarks>
internal static class QueryParser
{
    private const string QueryAttribute = "QueryAttribute";
    private const string DataAttribute = "DataAttribute";
    private const string AllAttribute = "AllAttribute";
    private const string AnyAttribute = "AnyAttribute";
    private const string NoneAttribute = "NoneAttribute";
    private const string ExclusiveAttribute = "ExclusiveAttribute";

    /// <summary>
    ///     The name a query attribute is written with when the <c>Attribute</c> suffix is left out.
    /// </summary>
    private const string QueryAttributeShortName = "Query";

    /// <summary>
    ///     The first parameter of every generated query method, see <see cref="QueryTemplates"/>. User parameters can not use this name, see <see cref="Descriptors.ReservedNameId"/>.
    /// </summary>
    private const string ReservedParameterName = "world";

    /// <summary>
    ///     A cheap syntactic check, which finds methods that might be query methods.
    /// </summary>
    /// <param name="node">The syntax node.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>True if the node is a method with an attribute that could be the query attribute.</returns>
    public static bool IsCandidate(SyntaxNode node, CancellationToken cancellationToken)
    {
        if (node is not MethodDeclarationSyntax { AttributeLists.Count: > 0 } method)
        {
            return false;
        }

        foreach (var list in method.AttributeLists)
        {
            foreach (var attribute in list.Attributes)
            {
                if (GetRightmostName(attribute.Name) is QueryAttributeShortName or QueryAttribute)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Reads a method that passed <see cref="IsCandidate"/> and checks with the semantic model that it really is a query method.
    /// </summary>
    /// <param name="context">The <see cref="GeneratorSyntaxContext"/>.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The <see cref="QueryMethodModel"/>, or <see langword="null"/> if it is not a query method.</returns>
    public static QueryMethodModel? ParseMethod(GeneratorSyntaxContext context, CancellationToken cancellationToken)
    {
        var syntax = (MethodDeclarationSyntax)context.Node;
        if (context.SemanticModel.GetDeclaredSymbol(syntax, cancellationToken) is not IMethodSymbol method)
        {
            return null;
        }

        var queryAttribute = method.FindArchSystemAttribute(QueryAttribute);
        if (queryAttribute is null || method.ContainingType is not { TypeKind: TypeKind.Class or TypeKind.Struct } type)
        {
            return null;
        }

        var diagnostics = new List<DiagnosticModel>();
        var typeModel = ParseType(type);

        var location = LocationInfo.From(syntax.Identifier.GetLocation());
        var isParallel = queryAttribute.GetNamedArgument("Parallel", false);
        if (isParallel && !method.IsStatic)
        {
            diagnostics.Add(DiagnosticModel.Create(Descriptors.ParallelNotStaticId, location, method.Name));
        }

        var isStructural = method.IsMarkedAsStructuralChange();
        if (isStructural && isParallel)
        {
            diagnostics.Add(DiagnosticModel.Create(Descriptors.StructuralParallelId, location, method.Name));
        }

        var parameters = ParseParameters(method, typeModel.System is not null, isParallel, diagnostics);
        var components = parameters.Where(parameter => parameter.Role == ParameterRole.Component).Select(parameter => parameter.ClrType);

        var query = new QueryModel(
            method.Name,
            method.IsStatic,
            isParallel,
            isStructural,
            (QueryPhase)queryAttribute.GetNamedArgument("Phase", (int)QueryPhase.Update),
            queryAttribute.GetNamedArgument("Order", 0),
            queryAttribute.GetNamedArgument("AutoRun", true),
            parameters.ToEquatableArray(),
            ReadFilter(method, AllAttribute, components),
            ReadFilter(method, AnyAttribute, Enumerable.Empty<string>()),
            ReadFilter(method, NoneAttribute, Enumerable.Empty<string>()),
            ReadFilter(method, ExclusiveAttribute, Enumerable.Empty<string>()),
            isStructural || DetectStructuralChange(syntax, method, context.SemanticModel, diagnostics, cancellationToken),
            location);

        return new QueryMethodModel(typeModel, query, diagnostics.ToEquatableArray());
    }

    /// <summary>
    ///     Groups the query methods by their type and validates the methods of a type against each other.
    ///     A type that is not partial generates nothing at all, a method with an error or one that duplicates an earlier method is dropped on its own.
    /// </summary>
    /// <param name="methods">All query methods of the compilation.</param>
    /// <returns>One <see cref="SystemModel"/> per type, ordered by the type.</returns>
    public static EquatableArray<SystemModel> ParseSystems(ImmutableArray<QueryMethodModel> methods)
    {
        return methods
            .GroupBy(method => method.Type.Key)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => ParseSystem(group.OrderBy(method => method.Query.Location?.FilePath, StringComparer.Ordinal).ThenBy(method => method.Query.Location?.Span.Start).ToList()))
            .ToEquatableArray();
    }

    /// <summary>
    ///     Reads the name of an attribute without its qualification, so <c>Arch.System.Query</c> and <c>Query</c> look the same.
    /// </summary>
    private static string? GetRightmostName(NameSyntax name)
    {
        return name switch
        {
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            _ => null
        };
    }

    /// <summary>
    ///     Reads all parameters of a method and validates each of them, the problems are added to the diagnostics.
    /// </summary>
    private static List<ParameterModel> ParseParameters(IMethodSymbol method, bool isSystem, bool isParallel, List<DiagnosticModel> diagnostics)
    {
        var parameters = new List<ParameterModel>(method.Parameters.Length);
        foreach (var parameter in method.Parameters)
        {
            var model = new ParameterModel(
                parameter.Name.ToIdentifier(),
                parameter.Type.ToDisplayString(SymbolExtensions.AnnotatedFormat),
                parameter.Type.ToDisplayString(SymbolExtensions.ClrFormat),
                parameter.RefKind,
                GetRole(method, parameter, isSystem));
            parameters.Add(model);

            ValidateParameter(method, parameter, model, isParallel, diagnostics);
        }

        return parameters;
    }

    /// <summary>
    ///     Decides what a parameter stands for: the data attribute wins, then the command buffer and the entity are recognized by their type and everything else is a component.
    /// </summary>
    private static ParameterRole GetRole(IMethodSymbol method, IParameterSymbol parameter, bool isSystem)
    {
        if (parameter.FindArchSystemAttribute(DataAttribute) is not null)
        {
            return ParameterRole.Data;
        }

        // Only an instance method of a system has a buffer to receive, otherwise the buffer is passed in like any other data.
        if (parameter.Type.IsCommandBuffer())
        {
            return isSystem && !method.IsStatic ? ParameterRole.Buffer : ParameterRole.Data;
        }

        return parameter.Type.IsEntity() ? ParameterRole.Entity : ParameterRole.Component;
    }

    /// <summary>
    ///     Reports the parameters the generated code can not pass, which depends on their role and, for data of parallel queries, on the way they are copied into the job.
    /// </summary>
    private static void ValidateParameter(IMethodSymbol method, IParameterSymbol parameter, ParameterModel model, bool isParallel, List<DiagnosticModel> diagnostics)
    {
        var location = LocationInfo.From(parameter.Locations.FirstOrDefault() ?? Location.None);
        var modifier = model.Modifier.Trim();
        var isOutOrRef = parameter.RefKind is RefKind.Out or RefKind.Ref;

        if (parameter.Name == ReservedParameterName)
        {
            diagnostics.Add(DiagnosticModel.Create(Descriptors.ReservedNameId, location, parameter.Name, method.Name));
        }

        switch (model.Role)
        {
            case ParameterRole.Component when parameter.RefKind == RefKind.Out:
                diagnostics.Add(DiagnosticModel.Create(Descriptors.UnsupportedModifierId, location, parameter.Name, method.Name, modifier, "components can be passed by value, 'in' or 'ref'"));
                break;
            case ParameterRole.Entity when isOutOrRef:
                diagnostics.Add(DiagnosticModel.Create(Descriptors.UnsupportedModifierId, location, parameter.Name, method.Name, modifier, "the entity can be passed by value or 'in'"));
                break;
            case ParameterRole.Buffer when isOutOrRef:
                diagnostics.Add(DiagnosticModel.Create(Descriptors.UnsupportedModifierId, location, parameter.Name, method.Name, modifier, "the buffer can be passed by value or 'in'"));
                break;
            case ParameterRole.Data when isParallel && isOutOrRef:
                diagnostics.Add(DiagnosticModel.Create(Descriptors.ParallelDataByReferenceId, location, parameter.Name, method.Name, modifier));
                break;
        }
    }

    /// <summary>
    ///     Collects the types of all attributes of one kind, which is either the generic arguments of <c>All&lt;A, B&gt;</c> or the types passed to <c>All(typeof(A), typeof(B))</c>.
    /// </summary>
    private static EquatableArray<string> ReadFilter(IMethodSymbol method, string attributeName, IEnumerable<string> initial)
    {
        var types = new List<string>(initial);
        foreach (var attribute in method.GetAttributes())
        {
            if (!attribute.IsArchSystemAttribute(attributeName))
            {
                continue;
            }

            foreach (var type in GetAttributeTypes(attribute))
            {
                var name = type.ToDisplayString(SymbolExtensions.ClrFormat);
                if (!type.IsEntity() && !types.Contains(name))
                {
                    types.Add(name);
                }
            }
        }

        return types.ToEquatableArray();
    }

    /// <summary>
    ///     Reads the types of one attribute, from its generic arguments if it has any and otherwise from its <c>params Type[]</c> constructor argument.
    /// </summary>
    private static IEnumerable<ITypeSymbol> GetAttributeTypes(AttributeData attribute)
    {
        if (attribute.AttributeClass is { IsGenericType: true } attributeClass)
        {
            return attributeClass.TypeArguments;
        }

        if (attribute.ConstructorArguments.Length == 0)
        {
            return Enumerable.Empty<ITypeSymbol>();
        }

        return attribute.ConstructorArguments[0].Values.Select(value => value.Value).OfType<ITypeSymbol>();
    }

    /// <summary>
    ///     Checks if the method changes the structure of the world while it is iterated and warns about the first call that does.
    ///     Only called for methods that are not marked as structural, which is how a query says that it does so on purpose.
    /// </summary>
    /// <returns>True if such a call was found, which makes a generated system run alone in parallel groups.</returns>
    private static bool DetectStructuralChange(MethodDeclarationSyntax syntax, IMethodSymbol method, SemanticModel model, List<DiagnosticModel> diagnostics, CancellationToken cancellationToken)
    {
        var call = StructuralChangeDetector.FindFirst(syntax, model, cancellationToken);
        if (call is null)
        {
            return false;
        }

        diagnostics.Add(DiagnosticModel.Create(Descriptors.StructuralChangeId, call.Location, method.Name, call.Name));
        return true;
    }

    /// <summary>
    ///     Reads the type which contains a query method, with the types around it and everything that is known about it as a system.
    /// </summary>
    private static TypeModel ParseType(INamedTypeSymbol type)
    {
        var scopes = new List<TypeScope>();
        for (var current = type; current is not null; current = current.ContainingType)
        {
            var typeParameters = current.TypeParameters.Length == 0 ? string.Empty : $"<{string.Join(", ", current.TypeParameters.Select(parameter => parameter.Name))}>";
            scopes.Insert(0, new TypeScope(GetKeyword(current), current.Name + typeParameters));
        }

        var containingNamespace = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString();
        return new TypeModel(containingNamespace, scopes.ToEquatableArray(), IsPartialEverywhere(type), ParseSystemInfo(type));
    }

    /// <summary>
    ///     The keyword the declaration of a type starts with, for example <c>record struct</c>.
    /// </summary>
    private static string GetKeyword(INamedTypeSymbol type)
    {
        if (type.IsRecord)
        {
            return type.IsValueType ? "record struct" : "record";
        }

        return type.TypeKind == TypeKind.Struct ? "struct" : "class";
    }

    /// <summary>
    ///     Checks that every declaration of the type and of the types around it is partial, which is needed to add the generated members.
    /// </summary>
    private static bool IsPartialEverywhere(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.ContainingType)
        {
            foreach (var reference in current.DeclaringSyntaxReferences)
            {
                if (reference.GetSyntax() is TypeDeclarationSyntax declaration && !declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    ///     Reads what the generator has to know about a type that derives from <c>BaseSystem</c>, walking up the base types until <c>BaseSystem</c> is reached.
    ///     The input compilation does not contain generated code, so only phase methods written by hand are counted as overridden.
    /// </summary>
    /// <returns>The <see cref="SystemInfo"/>, or <see langword="null"/> if the type is not a system.</returns>
    private static SystemInfo? ParseSystemInfo(INamedTypeSymbol type)
    {
        var baseSystem = FindBaseSystem(type);
        if (baseSystem is null)
        {
            return null;
        }

        var overridesBefore = false;
        var overridesUpdate = false;
        var overridesAfter = false;
        var baseHasQueries = false;

        for (var current = type; current is not null && !current.IsBaseSystem(); current = current.BaseType)
        {
            overridesBefore |= HasOverride(current, "BeforeUpdate");
            overridesUpdate |= HasOverride(current, "Update");
            overridesAfter |= HasOverride(current, "AfterUpdate");
            baseHasQueries |= !SymbolEqualityComparer.Default.Equals(current, type) && HasQueryMethod(current);
        }

        return new SystemInfo(
            baseSystem.TypeArguments[1].ToDisplayString(SymbolExtensions.AnnotatedFormat),
            type.IsSealed,
            overridesBefore,
            overridesUpdate,
            overridesAfter,
            baseHasQueries);
    }

    /// <summary>
    ///     Finds the <c>BaseSystem</c> a type derives from.
    /// </summary>
    private static INamedTypeSymbol? FindBaseSystem(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsBaseSystem())
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>
    ///     Checks if a type itself overrides the phase method of the passed name, which has one parameter.
    /// </summary>
    private static bool HasOverride(INamedTypeSymbol type, string name)
    {
        return type.GetMembers(name).OfType<IMethodSymbol>().Any(method => method.IsOverride && method.Parameters.Length == 1);
    }

    /// <summary>
    ///     Checks if a type itself declares a query method.
    /// </summary>
    private static bool HasQueryMethod(INamedTypeSymbol type)
    {
        return type.GetMembers().OfType<IMethodSymbol>().Any(method => method.FindArchSystemAttribute(QueryAttribute) is not null);
    }

    /// <summary>
    ///     Validates the query methods of one type against each other and keeps the ones that can be generated.
    /// </summary>
    /// <param name="methods">The query methods of one type, in the order they are declared in.</param>
    private static SystemModel ParseSystem(List<QueryMethodModel> methods)
    {
        var type = methods[0].Type;
        var diagnostics = new List<DiagnosticModel>();
        var queries = new List<QueryModel>();
        var signatures = new HashSet<string>();

        foreach (var method in methods)
        {
            diagnostics.AddRange(method.Diagnostics);
            var query = method.Query;

            if (!type.IsPartial)
            {
                diagnostics.Add(DiagnosticModel.Create(Descriptors.NotPartialId, query.Location, type.DisplayName, query.MethodName));
                continue;
            }

            if (method.Diagnostics.Any(diagnostic => Descriptors.IsError(diagnostic.Id)))
            {
                continue;
            }

            if (!signatures.Add(query.SignatureKey))
            {
                diagnostics.Add(DiagnosticModel.Create(Descriptors.DuplicateSignatureId, query.Location, query.MethodName, query.MethodName));
                continue;
            }

            queries.Add(query);
            AddNotRunAutomaticallyWarning(type, query, diagnostics);
        }

        return new SystemModel(type, queries.ToEquatableArray(), diagnostics.ToEquatableArray());
    }

    /// <summary>
    ///     Warns about a query that a generated system would run on its own, but can not, because it asks for data the system does not have.
    ///     Nothing is reported if the type does not derive from <c>BaseSystem</c>, the query does not want to run automatically or a hand written phase method takes over.
    /// </summary>
    private static void AddNotRunAutomaticallyWarning(TypeModel type, QueryModel query, List<DiagnosticModel> diagnostics)
    {
        if (type.System is null || !query.AutoRun || type.System.Overrides(query.Phase) || query.CanRunWith(type.System.DataType))
        {
            return;
        }

        diagnostics.Add(DiagnosticModel.Create(Descriptors.NotRunAutomaticallyId, query.Location, query.MethodName, query.Phase.ToString(), type.System.DataType));
    }
}
