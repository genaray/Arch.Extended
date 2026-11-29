namespace Arch.Extended.Inspector.Analysis.Rules;

/// <summary>
///     Helpers the rules share to write their messages.
/// </summary>
internal static class RuleText
{
    /// <summary>
    ///     How many archetypes a message names as examples, so it stays readable in a world with hundreds of them.
    /// </summary>
    public const int ExampleCount = 3;

    /// <summary>
    ///     Picks the singular or the plural form of a phrase, for example <c>archetype uses</c> or <c>archetypes use</c>.
    /// </summary>
    /// <param name="count">How many there are.</param>
    /// <param name="singular">The phrase for exactly one.</param>
    /// <param name="plural">The phrase for any other amount.</param>
    /// <returns>The phrase to use.</returns>
    public static string Plural(int count, string singular, string plural)
    {
        return count == 1 ? singular : plural;
    }
}
