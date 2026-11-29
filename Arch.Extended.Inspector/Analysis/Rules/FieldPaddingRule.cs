namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     The <see cref="FieldPaddingRule"/> class
///     reports components whose fields are declared in an order that wastes bytes on padding.
/// </summary>
public sealed class FieldPaddingRule : IAdvisorRule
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
