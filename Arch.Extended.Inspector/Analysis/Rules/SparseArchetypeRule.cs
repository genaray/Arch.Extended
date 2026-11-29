using System.Globalization;

namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="SparseArchetypeRule"/> class
///     reports archetypes which use only a small part of their chunks. Every archetype allocates whole chunks, so many archetypes with few entities waste memory and scatter queries.
/// </summary>
public sealed class SparseArchetypeRule : IAdvisorRule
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
