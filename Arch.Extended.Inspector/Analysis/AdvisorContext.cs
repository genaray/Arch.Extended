namespace Arch.Extended.Inspector.Analysis;

/// <summary>
///     The <see cref="AdvisorContext"/> record
///     is everything an <see cref="IAdvisorRule"/> gets to look at.
/// </summary>
/// <param name="Snapshot">The current <see cref="WorldSnapshot"/>.</param>
/// <param name="Churn">What changed since the previous snapshot, <c>null</c> if there is none.</param>
public sealed record AdvisorContext(WorldSnapshot Snapshot, WorldChurn? Churn = null);
