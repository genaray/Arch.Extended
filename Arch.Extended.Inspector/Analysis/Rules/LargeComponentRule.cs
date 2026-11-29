namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="LargeComponentRule"/> class
///     reports components that are bigger than the configured size. Queries that only need a part of them still stream all of it through the cache.
/// </summary>
public sealed class LargeComponentRule : IAdvisorRule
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
