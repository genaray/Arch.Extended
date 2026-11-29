namespace Arch.Extended.Inspector.Analysis;

/// <summary>
///     The <see cref="FindingSeverity"/> enum
///     states how much a <see cref="Finding"/> is worth acting on.
/// </summary>
public enum FindingSeverity
{
    /// <summary>
    ///     Good to know, but likely harmless.
    /// </summary>
    Info = 0,

    /// <summary>
    ///     Costs memory or performance in a measurable way.
    /// </summary>
    Warning = 1
}
