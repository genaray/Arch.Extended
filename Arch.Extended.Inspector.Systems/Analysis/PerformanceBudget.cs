using System.Globalization;
using Arch.System;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="PerformanceBudget"/> class
///     sets limits for what systems may cost and checks an <see cref="InspectorState"/> against them. Use it in a test that runs the game for a few seconds
///     to find out in the build, not in the playtest, that a change made a system slower or let it allocate.
/// </summary>
/// <example>
///     <code>
///     var budget = new PerformanceBudget()
///         .MaxMean("MovementSystem", TimeSpan.FromMilliseconds(1))
///         .MaxAllocatedPerUpdate("MovementSystem", 0);
///
///     budget.AssertWithin(session.Refresh());
///     </code>
/// </example>
public sealed class PerformanceBudget
{
    private readonly List<BudgetLimit> _limits = new();

    /// <summary>
    ///     A system must take at most this long per update on average.
    /// </summary>
    /// <param name="system">The name of the system.</param>
    /// <param name="limit">The longest average time.</param>
    /// <returns>The budget, to chain calls.</returns>
    public PerformanceBudget MaxMean(string system, TimeSpan limit)
    {
        return Add(system, "mean time", limit.TotalMilliseconds, timing => timing.Mean.TotalMilliseconds, Milliseconds);
    }

    /// <summary>
    ///     19 of 20 updates of a system must take at most this long, which is what a player notices as stutter.
    /// </summary>
    /// <param name="system">The name of the system.</param>
    /// <param name="limit">The longest time of the 95th percentile.</param>
    /// <returns>The budget, to chain calls.</returns>
    public PerformanceBudget MaxP95(string system, TimeSpan limit)
    {
        return Add(system, "95th percentile", limit.TotalMilliseconds, timing => timing.P95.TotalMilliseconds, Milliseconds);
    }

    /// <summary>
    ///     A system must allocate at most this many bytes per update on average. Zero means no allocation at all.
    /// </summary>
    /// <param name="system">The name of the system.</param>
    /// <param name="bytes">The most bytes.</param>
    /// <returns>The budget, to chain calls.</returns>
    public PerformanceBudget MaxAllocatedPerUpdate(string system, long bytes)
    {
        return Add(system, "allocation per update", bytes, timing => timing.Runs.AllocatedMean, Bytes);
    }

    /// <summary>
    ///     A system must create, destroy or move at most this many entities per update on average.
    /// </summary>
    /// <param name="system">The name of the system.</param>
    /// <param name="changes">The most changes.</param>
    /// <returns>The budget, to chain calls.</returns>
    public PerformanceBudget MaxStructuralChangesPerUpdate(string system, long changes)
    {
        return Add(system, "structural changes per update", changes, timing => timing.Runs.ChangesMean, Count);
    }

    /// <summary>
    ///     Checks a state against all limits.
    /// </summary>
    /// <param name="state">The <see cref="InspectorState"/>, for example from <c>InspectorSession.Refresh()</c>.</param>
    /// <returns>What is over its limit. A system that was not measured is over, so a misspelled name fails instead of passing unnoticed.</returns>
    public IReadOnlyList<BudgetViolation> Check(InspectorState state)
    {
        var updates = state.Systems.Timings
            .Where(timing => timing.Phase == SystemPhase.Update)
            .GroupBy(timing => timing.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        return _limits.Select(limit => limit.Check(updates)).OfType<BudgetViolation>().ToArray();
    }

    /// <summary>
    ///     Checks a state against all limits and throws if one is exceeded.
    /// </summary>
    /// <param name="state">The <see cref="InspectorState"/>.</param>
    /// <exception cref="BudgetExceededException">If a system is over a limit. The message lists all of them.</exception>
    public void AssertWithin(InspectorState state)
    {
        var violations = Check(state);
        if (violations.Count > 0)
        {
            throw new BudgetExceededException(violations);
        }
    }

    /// <summary>
    ///     Formats a duration limit.
    /// </summary>
    private static string Milliseconds(double value)
    {
        return $"{value.ToString("0.###", CultureInfo.InvariantCulture)} ms";
    }

    /// <summary>
    ///     Formats an allocation limit.
    /// </summary>
    private static string Bytes(double value)
    {
        return $"{value.ToString("N0", CultureInfo.InvariantCulture)} B";
    }

    /// <summary>
    ///     Formats a count limit.
    /// </summary>
    private static string Count(double value)
    {
        return value.ToString("N0", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Adds a limit.
    /// </summary>
    /// <param name="system">The name of the system.</param>
    /// <param name="metric">What is limited, for messages.</param>
    /// <param name="limit">The limit in the unit <paramref name="measure"/> returns.</param>
    /// <param name="measure">Reads the limited value from the timing of the system.</param>
    /// <param name="format">Writes a value for messages.</param>
    /// <returns>The budget, to chain calls.</returns>
    private PerformanceBudget Add(string system, string metric, double limit, Func<SystemTiming, double> measure, Func<double, string> format)
    {
        _limits.Add(new BudgetLimit(system, metric, limit, measure, format));
        return this;
    }

    /// <summary>
    ///     One limit on one value of one system.
    /// </summary>
    private sealed record BudgetLimit(string System, string Metric, double Limit, Func<SystemTiming, double> Measure, Func<double, string> Format)
    {
        /// <summary>
        ///     Checks the limit against the update timings of all systems.
        /// </summary>
        /// <param name="updates">The timing of the update phase of every system by name.</param>
        /// <returns>The violation, <c>null</c> if the system stays within the limit.</returns>
        public BudgetViolation? Check(IReadOnlyDictionary<string, SystemTiming> updates)
        {
            if (!updates.TryGetValue(System, out var timing) || timing.Count == 0)
            {
                return new BudgetViolation(System, Metric, $"{System} was not measured. Is the name right, and did the game run?");
            }

            var value = Measure(timing);
            return value > Limit
                ? new BudgetViolation(System, Metric, $"{System}: {Metric} is {Format(value)}, the budget is {Format(Limit)}.")
                : null;
        }
    }
}

/// <summary>
///     The <see cref="BudgetViolation"/> record
///     is one limit of a <see cref="PerformanceBudget"/> that a system exceeded.
/// </summary>
/// <param name="System">The name of the system.</param>
/// <param name="Metric">What was limited, for example <c>mean time</c>.</param>
/// <param name="Message">A sentence that says what is wrong.</param>
public sealed record BudgetViolation(string System, string Metric, string Message);

/// <summary>
///     The <see cref="BudgetExceededException"/> class
///     is thrown by <see cref="PerformanceBudget.AssertWithin"/>. Test frameworks show its message as the reason a test failed.
/// </summary>
public sealed class BudgetExceededException : Exception
{
    /// <summary>
    ///     Creates a new <see cref="BudgetExceededException"/>.
    /// </summary>
    /// <param name="violations">What is over its limit.</param>
    public BudgetExceededException(IReadOnlyList<BudgetViolation> violations)
        : base($"The performance budget is exceeded:{Environment.NewLine}{string.Join(Environment.NewLine, violations.Select(violation => $"  - {violation.Message}"))}")
    {
        Violations = violations;
    }

    /// <summary>
    ///     What is over its limit.
    /// </summary>
    public IReadOnlyList<BudgetViolation> Violations { get; }
}
