namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="ManagedComponentRule"/> class
///     reports components that hold managed references. The garbage collector has to scan them and the referenced data is scattered over the heap.
/// </summary>
public sealed class ManagedComponentRule : IAdvisorRule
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
