namespace Arch.Extended.Inspector.Analysis;

/// <summary>
///     The <see cref="Finding"/> record
///     is one observation of the <see cref="WorldAdvisor"/>, including evidence and a suggested fix.
/// </summary>
/// <param name="RuleId">The stable id of the rule that raised it.</param>
/// <param name="Severity">The <see cref="FindingSeverity"/>.</param>
/// <param name="Subject">What it is about, for example a component name.</param>
/// <param name="Message">What was observed, including the numbers behind it.</param>
/// <param name="Suggestion">What to do about it.</param>
public sealed record Finding(string RuleId, FindingSeverity Severity, string Subject, string Message, string Suggestion);
