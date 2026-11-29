namespace Arch.Extended.Inspector.Analysis;

/// <summary>
///     The <see cref="IAdvisorRule"/> interface
///     is implemented by every check of the <see cref="WorldAdvisor"/>.
///     A rule only reads the context, so it can run on any thread.
/// </summary>
public interface IAdvisorRule
{
    /// <summary>
    ///     A stable id of the rule, for example to suppress it in tooling.
    /// </summary>
    string Id { get; }

    /// <summary>
    ///     Looks for problems in a world.
    /// </summary>
    /// <param name="context">The <see cref="AdvisorContext"/> to check.</param>
    /// <returns>All <see cref="Finding"/>s, none if the world is fine.</returns>
    IEnumerable<Finding> Evaluate(AdvisorContext context);
}
