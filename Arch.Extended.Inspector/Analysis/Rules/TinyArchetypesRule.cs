using System.Globalization;

namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="TinyArchetypesRule"/> class
///     reports worlds in which most archetypes hold only a few entities. Every archetype owns at least one chunk and every query has to visit it,
///     so many tiny archetypes cost more than the entities in them suggest.
/// </summary>
public sealed class TinyArchetypesRule : IAdvisorRule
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
