using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Arch.System.SourceGenerator;

/// <summary>
///     A call that changes the structure of the world.
/// </summary>
/// <param name="Name">The name of the called method.</param>
/// <param name="Location">The call inside of the analyzed method, which is the call to a helper if the change happens further down.</param>
internal sealed record StructuralCall(string Name, LocationInfo? Location);

/// <summary>
///     The <see cref="StructuralChangeDetector"/> class
///     finds out if a method creates or destroys entities, or adds or removes components, while it runs.
/// </summary>
/// <remarks>
///     Methods of the world are recognized by the <c>StructuralChange</c> attribute Arch puts on them, entity extensions by their name.
///     Methods of the same compilation which are called are searched as well. Delegates, virtual calls and methods of other assemblies that are not marked are not.
/// </remarks>
internal static class StructuralChangeDetector
{
    private const string EntityExtensionsType = "EntityExtensions";

    /// <summary>
    ///     The methods of <c>Arch.Core.Extensions.EntityExtensions</c> that add or remove components. Those are not marked, so they are known by name.
    /// </summary>
    private static readonly HashSet<string> EntityExtensions = new() { "Add", "AddRange", "AddOrGet", "Remove", "RemoveRange" };

    /// <summary>
    ///     Searches a method for the first call that changes the structure of the world.
    /// </summary>
    /// <param name="method">The method to search.</param>
    /// <param name="model">The <see cref="SemanticModel"/> of the method.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    /// <returns>The call, or <see langword="null"/> if there is none.</returns>
    public static StructuralCall? FindFirst(MethodDeclarationSyntax method, SemanticModel model, CancellationToken cancellationToken)
    {
        var visited = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (var invocation in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol called && ChangesStructure(called, model.Compilation, visited, cancellationToken))
            {
                return new StructuralCall(called.Name, LocationInfo.From(invocation.GetLocation()));
            }
        }

        return null;
    }

    /// <summary>
    ///     Checks if a method changes the structure itself or calls a method of this compilation that does, searching depth first.
    /// </summary>
    /// <param name="method">The called method.</param>
    /// <param name="compilation">The <see cref="Compilation"/>, needed to get the semantic model of the files the called methods are declared in.</param>
    /// <param name="visited">The methods searched so far, which makes every method count once and ends recursion.</param>
    /// <param name="cancellationToken">The <see cref="CancellationToken"/>.</param>
    private static bool ChangesStructure(IMethodSymbol method, Compilation compilation, HashSet<ISymbol> visited, CancellationToken cancellationToken)
    {
        if (IsStructuralChange(method))
        {
            return true;
        }

        // Every method is searched once, which also stops recursion.
        if (!visited.Add(method.OriginalDefinition))
        {
            return false;
        }

        foreach (var reference in method.OriginalDefinition.DeclaringSyntaxReferences)
        {
            // An IDE may expose source declarations from referenced projects.
            if (!compilation.ContainsSyntaxTree(reference.SyntaxTree))
            {
                continue;
            }

            var syntax = reference.GetSyntax(cancellationToken);
            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            foreach (var invocation in syntax.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is IMethodSymbol called && ChangesStructure(called, compilation, visited, cancellationToken))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Checks if a method is one Arch marks as changing the structure of the world, or an extension method that adds or removes components of an entity.
    /// </summary>
    private static bool IsStructuralChange(IMethodSymbol method)
    {
        if (method.IsMarkedAsStructuralChange())
        {
            return true;
        }

        return method.ContainingType is { Name: EntityExtensionsType } extensions && extensions.IsInNamespace("Arch", "Core", "Extensions") && EntityExtensions.Contains(method.Name);
    }
}

/// <summary>
///     Helpers to recognize the types of Arch and Arch.System by symbol, instead of guessing from their names.
/// </summary>
internal static class SymbolExtensions
{
    private const string EntityName = "Entity";
    private const string CommandBufferName = "CommandBuffer";
    private const string BaseSystemName = "BaseSystem";
    private const string StructuralChangeAttributeName = "StructuralChangeAttribute";

    /// <summary>
    ///     The amount of type parameters of <c>BaseSystem&lt;W, T&gt;</c>, which tells it apart from other types of the same name.
    /// </summary>
    private const int BaseSystemArity = 2;

    /// <summary>
    ///     Shows types without the <c>?</c> of nullable reference types, which is how they have to be written in <c>typeof</c> and generic arguments.
    /// </summary>
    public static readonly SymbolDisplayFormat ClrFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    /// <summary>
    ///     Shows types as they are written in a signature, including the <c>?</c> of nullable reference types.
    /// </summary>
    public static readonly SymbolDisplayFormat AnnotatedFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>
    ///     Checks if a symbol is declared in the namespace made of the passed segments.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <param name="outerToInner">The segments of the namespace, for example <c>"Arch", "Core"</c>.</param>
    /// <returns>True if the namespace matches exactly.</returns>
    public static bool IsInNamespace(this ISymbol symbol, params string[] outerToInner)
    {
        var current = symbol.ContainingNamespace;
        for (var index = outerToInner.Length - 1; index >= 0; index--)
        {
            if (current is null || current.Name != outerToInner[index])
            {
                return false;
            }

            current = current.ContainingNamespace;
        }

        return current is null || current.IsGlobalNamespace;
    }

    /// <summary>
    ///     Checks if a method is marked with <c>Arch.Core.StructuralChangeAttribute</c>.
    ///     Arch puts it on the methods of the world that add or remove entities and components, on a query method it says that the method does so while it is iterated.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <returns>True if the method has the attribute.</returns>
    public static bool IsMarkedAsStructuralChange(this IMethodSymbol method)
    {
        return method.GetAttributes().Any(attribute => attribute.AttributeClass is { Name: StructuralChangeAttributeName } type && type.IsInNamespace("Arch", "Core"));
    }

    /// <summary>
    ///     Checks if a type is <c>Arch.Core.Entity</c>.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>True if it is the entity struct.</returns>
    public static bool IsEntity(this ITypeSymbol type)
    {
        return type.Name == EntityName && type.IsInNamespace("Arch", "Core");
    }

    /// <summary>
    ///     Checks if a type is <c>Arch.Buffer.CommandBuffer</c>.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>True if it is the command buffer.</returns>
    public static bool IsCommandBuffer(this ITypeSymbol type)
    {
        return type.Name == CommandBufferName && type.IsInNamespace("Arch", "Buffer");
    }

    /// <summary>
    ///     Checks if an attribute is, or derives from, an attribute of Arch.System. Generic attributes like <c>All&lt;T&gt;</c> derive from their non generic version.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="name">The name of the attribute class in the namespace <c>Arch.System</c>.</param>
    /// <returns>True if it is the attribute.</returns>
    public static bool IsArchSystemAttribute(this AttributeData attribute, string name)
    {
        for (var type = attribute.AttributeClass; type is not null; type = type.BaseType)
        {
            if (type.Name == name && type.IsInNamespace("Arch", "System"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Finds the first attribute of Arch.System on a symbol.
    /// </summary>
    /// <param name="symbol">The symbol.</param>
    /// <param name="name">The name of the attribute class in the namespace <c>Arch.System</c>.</param>
    /// <returns>The attribute, or <see langword="null"/>.</returns>
    public static AttributeData? FindArchSystemAttribute(this ISymbol symbol, string name)
    {
        return symbol.GetAttributes().FirstOrDefault(attribute => attribute.IsArchSystemAttribute(name));
    }

    /// <summary>
    ///     Checks if a type is <c>Arch.System.BaseSystem&lt;W, T&gt;</c>.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>True if it is the base system.</returns>
    public static bool IsBaseSystem(this INamedTypeSymbol type)
    {
        return type.Name == BaseSystemName && type.Arity == BaseSystemArity && type.IsInNamespace("Arch", "System");
    }

    /// <summary>
    ///     Writes a name so that it can be used as an identifier, which is needed for names that are keywords.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The identifier.</returns>
    public static string ToIdentifier(this string name)
    {
        return SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
    }

    /// <summary>
    ///     Reads the value of a named argument of an attribute.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="name">The name of the argument.</param>
    /// <param name="fallback">The value if the argument is not set.</param>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <returns>The value of the argument.</returns>
    public static T GetNamedArgument<T>(this AttributeData attribute, string name, T fallback)
    {
        foreach (var argument in attribute.NamedArguments)
        {
            if (argument.Key == name && argument.Value.Value is T value)
            {
                return value;
            }
        }

        return fallback;
    }
}
