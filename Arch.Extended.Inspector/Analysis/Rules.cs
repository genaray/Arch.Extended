using System.Globalization;

namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="LargeComponentRule"/> class
///     reports components that are bigger than the configured size. Queries that only need a part of them still stream all of it through the cache.
/// </summary>
internal sealed class LargeComponentRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="LargeComponentRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public LargeComponentRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-LARGE-COMPONENT";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var snapshot = context.Snapshot;

        foreach (var usage in snapshot.Components)
        {
            var component = usage.Component;
            if (component.ByteSize <= _options.LargeComponentBytes || usage.EntityCount == 0)
            {
                continue;
            }

            yield return new Finding(
                Id,
                FindingSeverity.Warning,
                component.Name,
                FormattableString.Invariant($"{component.Name} is {component.ByteSize} B per entity and used by {usage.EntityCount:N0} entities ({ByteFormatter.Format(usage.UsedBytes)})."),
                "Move rarely read fields into a separate component, so hot queries only stream the data they need.");
        }
    }
}

/// <summary>
///     The <see cref="FieldPaddingRule"/> class
///     reports components whose fields are declared in an order that wastes bytes on padding.
/// </summary>
internal sealed class FieldPaddingRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="FieldPaddingRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public FieldPaddingRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-FIELD-PADDING";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var snapshot = context.Snapshot;

        foreach (var usage in snapshot.Components)
        {
            var component = usage.Component;
            if (component.ReorderSavings < _options.MinReorderSavingsBytes)
            {
                continue;
            }

            var totalSavings = usage.AllocatedEntityCount * component.ReorderSavings;
            var severity = totalSavings >= _options.SignificantBytes ? FindingSeverity.Warning : FindingSeverity.Info;

            yield return new Finding(
                Id,
                severity,
                component.Name,
                $"{component.Name} spends {component.ReorderSavings} of its {component.ByteSize} B on padding, {ByteFormatter.Format(totalSavings)} across the world.",
                "Declare the fields from the largest to the smallest type to remove the padding.");
        }
    }
}

/// <summary>
///     The <see cref="ManagedComponentRule"/> class
///     reports components that hold managed references. The garbage collector has to scan them and the referenced data is scattered over the heap.
/// </summary>
internal sealed class ManagedComponentRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="ManagedComponentRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public ManagedComponentRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-MANAGED-COMPONENT";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var snapshot = context.Snapshot;

        foreach (var usage in snapshot.Components)
        {
            var component = usage.Component;
            if (!component.ContainsReferences || usage.EntityCount == 0)
            {
                continue;
            }

            var severity = usage.EntityCount >= _options.ManagedComponentWarningEntityCount
                ? FindingSeverity.Warning
                : FindingSeverity.Info;

            yield return new Finding(
                Id,
                severity,
                component.Name,
                FormattableString.Invariant($"{component.Name} holds managed references and is used by {usage.EntityCount:N0} entities."),
                "Prefer blittable data such as ids or indices into a lookup table, which keeps the component contiguous and spares the garbage collector.");
        }
    }
}

/// <summary>
///     The <see cref="EmptyArchetypeRule"/> class
///     reports archetypes that hold no entity anymore but still keep memory allocated.
/// </summary>
internal sealed class EmptyArchetypeRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="EmptyArchetypeRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public EmptyArchetypeRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-EMPTY-ARCHETYPE";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var snapshot = context.Snapshot;

        var count = 0;
        var retainedBytes = 0L;

        foreach (var archetype in snapshot.Archetypes)
        {
            if (archetype.EntityCount != 0 || archetype.AllocatedBytes == 0)
            {
                continue;
            }

            count++;
            retainedBytes += archetype.AllocatedBytes;
        }

        if (count == 0)
        {
            yield break;
        }

        var severity = retainedBytes >= _options.SignificantBytes ? FindingSeverity.Warning : FindingSeverity.Info;

        yield return new Finding(
            Id,
            severity,
            "World",
            $"{count} empty {RuleText.Plural(count, "archetype", "archetypes")} still keep {ByteFormatter.Format(retainedBytes)} allocated.",
            "Call World.TrimExcess() after large despawns, for example when a level unloads, to release the memory.");
    }
}

/// <summary>
///     The <see cref="SparseArchetypeRule"/> class
///     reports archetypes which use only a small part of their chunks. Every archetype allocates whole chunks, so many archetypes with few entities waste memory and scatter queries.
/// </summary>
internal sealed class SparseArchetypeRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="SparseArchetypeRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public SparseArchetypeRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-SPARSE-ARCHETYPE";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var snapshot = context.Snapshot;

        var sparse = snapshot.Archetypes
            .Where(archetype => archetype.EntityCount > 0 && archetype.FillRatio < _options.SparseFillRatio)
            .OrderByDescending(archetype => archetype.WastedBytes)
            .ToArray();

        if (sparse.Length == 0)
        {
            yield break;
        }

        var wastedBytes = sparse.Sum(archetype => archetype.WastedBytes);
        var severity = wastedBytes >= _options.SignificantBytes ? FindingSeverity.Warning : FindingSeverity.Info;
        var examples = string.Join("; ", sparse.Take(RuleText.ExampleCount).Select(archetype => FormattableString.Invariant($"[{archetype.Label}] {archetype.EntityCount:N0} entities")));

        yield return new Finding(
            Id,
            severity,
            "World",
            $"{sparse.Length} {RuleText.Plural(sparse.Length, "archetype uses", "archetypes use")} less than {(_options.SparseFillRatio * 100).ToString("0", CultureInfo.InvariantCulture)}% of their chunks and waste {ByteFormatter.Format(wastedBytes)}, for example {examples}.",
            "Avoid toggling many components on single entities, every combination creates an archetype. Prefer a flag field or a component with data over many tag components.");
    }
}

/// <summary>
///     The <see cref="ExcessChunksRule"/> class
///     reports archetypes that keep far more chunks than their entities need. Arch does not give chunks back when entities are destroyed,
///     so a world that once held many entities, for example in a level that was left, keeps the memory.
/// </summary>
internal sealed class ExcessChunksRule : IAdvisorRule
{
    private const int WarningFactor = 8;

    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="ExcessChunksRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public ExcessChunksRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-EXCESS-CHUNKS";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var excess = context.Snapshot.Archetypes
            .Select(archetype => (Archetype: archetype, Bytes: ExcessBytes(archetype)))
            .Where(item => item.Bytes >= _options.SignificantBytes)
            .OrderByDescending(item => item.Bytes)
            .ToArray();

        if (excess.Length == 0)
        {
            yield break;
        }

        var total = excess.Sum(item => item.Bytes);
        var examples = string.Join("; ", excess.Take(RuleText.ExampleCount).Select(item => $"[{item.Archetype.Label}] {SpareChunks(item.Archetype)} spare of {item.Archetype.ChunkCount}"));

        yield return new Finding(
            Id,
            total >= _options.SignificantBytes * WarningFactor ? FindingSeverity.Warning : FindingSeverity.Info,
            "World",
            $"{excess.Length} {RuleText.Plural(excess.Length, "archetype keeps", "archetypes keep")} chunks that no entity needs anymore and hold {ByteFormatter.Format(total)}, for example {examples}.",
            "Arch does not give chunks back when entities are destroyed. Call World.TrimExcess() when a lot of entities were destroyed for good, for example when a level is left.");
    }

    /// <summary>
    ///     The chunks that would be empty if the entities were packed into as few chunks as possible.
    /// </summary>
    private static int SpareChunks(ArchetypeSnapshot archetype)
    {
        if (archetype.EntitiesPerChunk <= 0)
        {
            return 0;
        }

        var needed = (archetype.EntityCount + archetype.EntitiesPerChunk - 1) / archetype.EntitiesPerChunk;
        return Math.Max(0, archetype.ChunkCount - needed);
    }

    /// <summary>
    ///     The bytes of the spare chunks of an archetype, zero if there are fewer than <see cref="AdvisorOptions.ExcessChunks"/> of them.
    /// </summary>
    private long ExcessBytes(ArchetypeSnapshot archetype)
    {
        var spare = SpareChunks(archetype);
        return spare >= _options.ExcessChunks ? (long)spare * archetype.ChunkSizeBytes : 0;
    }
}

/// <summary>
///     The <see cref="TinyArchetypesRule"/> class
///     reports worlds in which most archetypes hold only a few entities. Every archetype owns at least one chunk and every query has to visit it,
///     so many tiny archetypes cost more than the entities in them suggest.
/// </summary>
internal sealed class TinyArchetypesRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="TinyArchetypesRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public TinyArchetypesRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-TINY-ARCHETYPES";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var used = context.Snapshot.Archetypes.Where(archetype => archetype.EntityCount > 0).ToArray();
        var tiny = used.Where(archetype => archetype.EntityCount < _options.TinyArchetypeEntities).ToArray();

        var mostAreTiny = tiny.Length * 2 > used.Length;

        if (tiny.Length < _options.MinTinyArchetypes || !mostAreTiny)
        {
            yield break;
        }

        var chunkBytes = tiny.Sum(archetype => (long)archetype.ChunkCount * archetype.ChunkSizeBytes);

        yield return new Finding(
            Id,
            FindingSeverity.Info,
            "World",
            $"{tiny.Length.ToString(CultureInfo.InvariantCulture)} of {used.Length.ToString(CultureInfo.InvariantCulture)} archetypes hold fewer than {_options.TinyArchetypeEntities.ToString(CultureInfo.InvariantCulture)} entities. Each owns a chunk of its own, together {ByteFormatter.Format(chunkBytes)}, and every query has to visit all of them.",
            "Look for components that are added to single entities and make them fields of a component the entity has anyway. Every combination of components is an archetype.");
    }
}

/// <summary>
///     The <see cref="ChunkSizeRule"/> class
///     checks the chunk sizes against the cache. Arch iterates chunk by chunk, so a chunk that fits into the L1 cache is read from memory only once per pass.
/// </summary>
internal sealed class ChunkSizeRule : IAdvisorRule
{
    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="ChunkSizeRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public ChunkSizeRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-CHUNK-SIZE";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var snapshot = context.Snapshot;
        var l1Bytes = _options.Topology.L1DataBytes;

        if (snapshot.BaseChunkSizeBytes > l1Bytes)
        {
            yield return new Finding(
                Id,
                FindingSeverity.Warning,
                "World",
                $"Chunks are {ByteFormatter.Format(snapshot.BaseChunkSizeBytes)}, more than the {ByteFormatter.Format(l1Bytes)} L1 data cache.",
                "Create the world with a chunk size that fits into L1, so a chunk stays cached while a query works on it.");
        }

        var oversized = snapshot.Archetypes
            .Where(archetype => archetype.EntityCount > 0
                                && snapshot.BaseChunkSizeBytes > 0
                                && archetype.ChunkSizeBytes > snapshot.BaseChunkSizeBytes)
            .OrderByDescending(archetype => archetype.ChunkSizeBytes)
            .ToArray();

        if (oversized.Length == 0)
        {
            yield break;
        }

        var examples = string.Join("; ", oversized.Take(RuleText.ExampleCount).Select(archetype =>
            $"[{archetype.Label}] {ByteFormatter.Format(archetype.ChunkSizeBytes)} chunks for {archetype.BytesPerEntity} B per entity"));

        yield return new Finding(
            Id,
            FindingSeverity.Info,
            "World",
            $"{oversized.Length} {RuleText.Plural(oversized.Length, "archetype", "archetypes")} had to grow chunks beyond the base size of {ByteFormatter.Format(snapshot.BaseChunkSizeBytes)}, for example {examples}.",
            "The components of these archetypes are large. Split them so the chunks fit into L1 again.");
    }
}

/// <summary>
///     The <see cref="StructuralChurnRule"/> class
///     reports worlds in which entities are created, destroyed or moved between archetypes at a high rate.
///     Every structural change copies the entity's components into another chunk.
/// </summary>
internal sealed class StructuralChurnRule : IAdvisorRule
{
    private const int WarningFactor = 10;

    private readonly AdvisorOptions _options;

    /// <summary>
    ///     Creates a new <see cref="StructuralChurnRule"/>.
    /// </summary>
    /// <param name="options">The <see cref="AdvisorOptions"/>.</param>
    public StructuralChurnRule(AdvisorOptions options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public string Id => "ARCH-STRUCTURAL-CHURN";

    /// <inheritdoc />
    public IEnumerable<Finding> Evaluate(AdvisorContext context)
    {
        var churn = context.Churn;
        if (churn is null || churn.ChangesPerSecond < _options.StructuralChangesPerSecond)
        {
            yield break;
        }

        var severity = churn.ChangesPerSecond >= _options.StructuralChangesPerSecond * WarningFactor
            ? FindingSeverity.Warning
            : FindingSeverity.Info;
        var busiest = string.Join("; ", churn.Archetypes.Take(RuleText.ExampleCount).Select(archetype => FormattableString.Invariant($"[{archetype.Label}] {archetype.ChangesPerSecond:N0}/s")));

        yield return new Finding(
            Id,
            severity,
            "World",
            FormattableString.Invariant($"{churn.ChangesPerSecond:N0} structural changes per second, mostly in {busiest}."),
            "Avoid adding and removing components every frame. Toggle a field instead, or batch the changes in a CommandBuffer and pool entities that spawn and despawn often.");
    }
}

/// <summary>
///     Helpers the rules share to write their messages.
/// </summary>
internal static class RuleText
{
    /// <summary>
    ///     How many archetypes a message names as examples, so it stays readable in a world with hundreds of them.
    /// </summary>
    public const int ExampleCount = 3;

    /// <summary>
    ///     Picks the singular or the plural form of a phrase, for example <c>archetype uses</c> or <c>archetypes use</c>.
    /// </summary>
    /// <param name="count">How many there are.</param>
    /// <param name="singular">The phrase for exactly one.</param>
    /// <param name="plural">The phrase for any other amount.</param>
    /// <returns>The phrase to use.</returns>
    public static string Plural(int count, string singular, string plural)
    {
        return count == 1 ? singular : plural;
    }
}
