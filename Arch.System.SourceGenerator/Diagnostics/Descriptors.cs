using Microsoft.CodeAnalysis;

namespace Arch.System.SourceGenerator;

/// <summary>
///     The <see cref="Descriptors"/> class
///     lists all diagnostics the generator reports.
/// </summary>
internal static class Descriptors
{
    private const string Category = "Arch.System";

    /// <summary>
    ///     A type with query methods, or a type around it, is not partial. Error, nothing is generated for the type.
    /// </summary>
    public const string NotPartialId = "ARCHSYS001";

    /// <summary>
    ///     A parameter is passed with a modifier the generated code can not use, for example a component as <c>out</c>. Error.
    /// </summary>
    public const string UnsupportedModifierId = "ARCHSYS002";

    /// <summary>
    ///     A parallel query method is not static, but runs in a job without access to the instance. Error.
    /// </summary>
    public const string ParallelNotStaticId = "ARCHSYS003";

    /// <summary>
    ///     Data of a parallel query is passed by reference, but is copied into the job. Error.
    /// </summary>
    public const string ParallelDataByReferenceId = "ARCHSYS004";

    /// <summary>
    ///     Two query methods would generate the same method. Error, the second one is dropped.
    /// </summary>
    public const string DuplicateSignatureId = "ARCHSYS005";

    /// <summary>
    ///     A query of a system can not be run by the generated update, because its data does not match the data of the system. Warning.
    /// </summary>
    public const string NotRunAutomaticallyId = "ARCHSYS006";

    /// <summary>
    ///     A parameter has the name of the world parameter of the generated method. Error.
    /// </summary>
    public const string ReservedNameId = "ARCHSYS007";

    /// <summary>
    ///     A query changes the structure of the world while it iterates it. Warning, the system runs alone in parallel groups.
    /// </summary>
    public const string StructuralChangeId = "ARCHSYS008";

    /// <summary>
    ///     A query is marked with the structural change attribute and runs in parallel, but a structural pass iterates on one thread. Error.
    /// </summary>
    public const string StructuralParallelId = "ARCHSYS009";

    private static readonly DiagnosticDescriptor NotPartial = new(
        NotPartialId,
        "Type of a query method must be partial",
        "'{0}' contains the query method '{1}' and therefore has to be declared partial, together with all types it is nested in",
        Category, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor UnsupportedModifier = new(
        UnsupportedModifierId,
        "Unsupported parameter modifier",
        "The parameter '{0}' of the query method '{1}' can not be passed as '{2}', {3}",
        Category, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ParallelNotStatic = new(
        ParallelNotStaticId,
        "Parallel query methods must be static",
        "The parallel query method '{0}' has to be static, because it runs inside of a job which has no access to the instance",
        Category, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor ParallelDataByReference = new(
        ParallelDataByReferenceId,
        "Data of a parallel query can not be passed by reference",
        "The data parameter '{0}' of the parallel query method '{1}' is copied into the job, it can not be passed as '{2}'",
        Category, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor DuplicateSignature = new(
        DuplicateSignatureId,
        "Query methods generate the same method",
        "The query method '{0}' generates '{1}Query' with the same parameters as another query method, change its name or its data parameters",
        Category, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor NotRunAutomatically = new(
        NotRunAutomaticallyId,
        "Query is not run automatically",
        "The query method '{0}' is not run by the generated '{1}', because its data parameters do not match '{2}'. Call '{0}Query' yourself or set AutoRun = false to hide this warning",
        Category, DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor ReservedName = new(
        ReservedNameId,
        "Reserved parameter name",
        "The parameter '{0}' of the query method '{1}' can not be named 'world', the generated method uses that name",
        Category, DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor StructuralChange = new(
        StructuralChangeId,
        "Query changes the structure of the world",
        "The query method '{0}' calls '{1}', which changes the structure of the world while it is iterated. Record it in a CommandBuffer parameter instead. Until then the system runs alone in parallel groups",
        Category, DiagnosticSeverity.Warning, true);

    private static readonly DiagnosticDescriptor StructuralParallel = new(
        StructuralParallelId,
        "Structural queries can not be parallel",
        "The query method '{0}' is marked with StructuralChange and runs in parallel, but a structural pass changes the world while it iterates and therefore runs on one thread. Remove Parallel = true or the StructuralChange attribute",
        Category, DiagnosticSeverity.Error, true);

    /// <summary>
    ///     Returns the <see cref="DiagnosticDescriptor"/> with the given id.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <returns>The <see cref="DiagnosticDescriptor"/>.</returns>
    public static DiagnosticDescriptor Get(string id)
    {
        return id switch
        {
            NotPartialId => NotPartial,
            UnsupportedModifierId => UnsupportedModifier,
            ParallelNotStaticId => ParallelNotStatic,
            ParallelDataByReferenceId => ParallelDataByReference,
            DuplicateSignatureId => DuplicateSignature,
            NotRunAutomaticallyId => NotRunAutomatically,
            ReservedNameId => ReservedName,
            StructuralChangeId => StructuralChange,
            StructuralParallelId => StructuralParallel,
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown diagnostic.")
        };
    }

    /// <summary>
    ///     Checks if a diagnostic prevents the query method from being generated.
    /// </summary>
    /// <param name="id">The id of the diagnostic.</param>
    /// <returns>True if it is an error.</returns>
    public static bool IsError(string id)
    {
        return Get(id).DefaultSeverity == DiagnosticSeverity.Error;
    }
}
