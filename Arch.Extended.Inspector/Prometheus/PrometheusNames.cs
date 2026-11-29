using System.Text;

namespace Arch.Extended.Inspector.Prometheus;

/// <summary>
///     The <see cref="PrometheusNames"/> class
///     translates the names of instruments and tags into the names Prometheus expects, following the OpenTelemetry conventions.
/// </summary>
public static class PrometheusNames
{
    private const int AsciiLimit = 128;

    private static readonly Dictionary<string, string> Units = new(StringComparer.Ordinal)
    {
        ["By"] = "bytes",
        ["s"] = "seconds",
        ["ms"] = "milliseconds",
        ["1"] = "ratio",
        ["%"] = "percent"
    };

    /// <summary>
    ///     Creates the Prometheus name of an instrument.
    ///     Dots become underscores, the unit is appended (<c>By</c> becomes <c>_bytes</c>, annotations such as <c>{entity}</c> are dropped) and counters end on <c>_total</c>.
    /// </summary>
    /// <param name="instrumentName">The name of the instrument.</param>
    /// <param name="unit">The unit of the instrument, <c>null</c> if it has none.</param>
    /// <param name="type">The <see cref="MetricType"/>.</param>
    /// <returns>The Prometheus name.</returns>
    public static string Metric(string instrumentName, string? unit, MetricType type)
    {
        var name = Sanitize(instrumentName);

        foreach (var suffix in UnitSuffixes(unit))
        {
            name = AppendOnce(name, suffix);
        }

        return type == MetricType.Counter ? AppendOnce(name, "total") : name;
    }

    /// <summary>
    ///     Creates the Prometheus name of a tag, for example <c>arch.system.name</c> becomes <c>arch_system_name</c>.
    /// </summary>
    /// <param name="tagName">The name of the tag.</param>
    /// <returns>The label name.</returns>
    public static string Label(string tagName)
    {
        return Sanitize(tagName);
    }

    /// <summary>
    ///     Splits a unit like <c>By</c> or <c>{change}/s</c> into the name parts to append, for example <c>bytes</c> or <c>per</c>, <c>second</c>.
    /// </summary>
    private static IEnumerable<string> UnitSuffixes(string? unit)
    {
        if (string.IsNullOrEmpty(unit))
        {
            yield break;
        }

        // "{change}/s" means per second, so only the part behind the slash is a unit of its own.
        var slash = unit!.IndexOf('/');
        var numerator = slash < 0 ? unit : unit.Substring(0, slash);

        if (Units.TryGetValue(numerator, out var mapped))
        {
            yield return mapped;
        }

        if (slash >= 0)
        {
            var denominator = unit.Substring(slash + 1);
            yield return "per";
            yield return Units.TryGetValue(denominator, out var perUnit) ? SingularOf(perUnit) : Sanitize(denominator);
        }
    }

    /// <summary>
    ///     Turns a plural unit name into its singular, for the denominator of rates (<c>per_second</c>).
    /// </summary>
    private static string SingularOf(string unit)
    {
        return unit.EndsWith("s", StringComparison.Ordinal) ? unit.Substring(0, unit.Length - 1) : unit;
    }

    /// <summary>
    ///     Appends <c>_suffix</c> unless the name already ends on it.
    /// </summary>
    private static string AppendOnce(string name, string suffix)
    {
        return name.EndsWith("_" + suffix, StringComparison.Ordinal) ? name : $"{name}_{suffix}";
    }

    /// <summary>
    ///     Replaces everything but ASCII letters, digits and colons with underscores and makes sure that the name does not start with a digit.
    /// </summary>
    private static string Sanitize(string name)
    {
        var builder = new StringBuilder(name.Length);

        foreach (var character in name)
        {
            builder.Append(IsValidNameCharacter(character) ? character : '_');
        }

        if (builder.Length > 0 && char.IsDigit(builder[0]))
        {
            builder.Insert(0, '_');
        }

        return builder.ToString();
    }

    private static bool IsValidNameCharacter(char character)
    {
        return char.IsLetterOrDigit(character) && character < AsciiLimit || character == ':';
    }
}
