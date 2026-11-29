using Arch.Extended.Inspector.Analysis;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="WorldReport"/> record
///     bundles a <see cref="WorldSnapshot"/> with what the <see cref="WorldAdvisor"/> found in it.
/// </summary>
/// <param name="Snapshot">The <see cref="WorldSnapshot"/>.</param>
/// <param name="Churn">What changed structurally since the previous report, <c>null</c> for the first one.</param>
/// <param name="Findings">The <see cref="Finding"/>s of the advisor.</param>
public sealed record WorldReport(WorldSnapshot Snapshot, WorldChurn? Churn, IReadOnlyList<Finding> Findings);
