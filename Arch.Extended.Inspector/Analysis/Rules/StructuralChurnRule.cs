namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="StructuralChurnRule"/> class
///     reports worlds in which entities are created, destroyed or moved between archetypes at a high rate.
///     Every structural change copies the entity's components into another chunk.
/// </summary>
public sealed class StructuralChurnRule : IAdvisorRule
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
