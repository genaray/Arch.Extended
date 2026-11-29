namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="EmptyArchetypeRule"/> class
///     reports archetypes that hold no entity anymore but still keep memory allocated.
/// </summary>
public sealed class EmptyArchetypeRule : IAdvisorRule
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
