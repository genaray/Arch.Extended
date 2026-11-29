using System.Globalization;

namespace Arch.Extended.Inspector.Prometheus;

/// <summary>
///     The <see cref="PrometheusTextFormat"/> class
///     writes <see cref="MetricFamily"/>s in the text exposition format version 0.0.4, which Prometheus and Grafana Alloy scrape.
/// </summary>
public static class PrometheusTextFormat
{
    /// <summary>
    ///     The content type to send the text with.
    /// </summary>
    public const string ContentType = "text/plain; version=0.0.4; charset=utf-8";

    /// <summary>
    ///     Writes metrics.
    /// </summary>
    /// <param name="families">The <see cref="MetricFamily"/>s.</param>
    /// <param name="writer">The <see cref="TextWriter"/>.</param>
    public static void Write(IEnumerable<MetricFamily> families, TextWriter writer)
    {
        foreach (var family in families)
        {
            if (family.Samples.Count == 0 && family.Histograms.Count == 0)
            {
                continue;
            }

            writer.Write("# HELP ");
            writer.Write(family.Name);
            writer.Write(' ');
            writer.WriteLine(EscapeHelp(family.Description));
            writer.Write("# TYPE ");
            writer.Write(family.Name);
            writer.Write(' ');
            writer.WriteLine(family.Type.ToString().ToLowerInvariant());

            foreach (var sample in family.Samples)
            {
                WriteLine(writer, family.Name, sample.Labels, null, sample.Value);
            }

            foreach (var histogram in family.Histograms)
            {
                WriteHistogram(writer, family.Name, histogram);
            }
        }
    }

    /// <summary>
    ///     Writes metrics into a string.
    /// </summary>
    /// <param name="families">The <see cref="MetricFamily"/>s.</param>
    /// <returns>The text.</returns>
    public static string ToText(IEnumerable<MetricFamily> families)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
        Write(families, writer);
        return writer.ToString();
    }

    /// <summary>
    ///     Writes the cumulative buckets, the sum and the count of a histogram, the last bucket being <c>+Inf</c>.
    /// </summary>
    private static void WriteHistogram(TextWriter writer, string name, HistogramSample histogram)
    {
        for (var index = 0; index < histogram.CumulativeCounts.Count; index++)
        {
            var bound = index < histogram.Bounds.Count ? FormatNumber(histogram.Bounds[index]) : "+Inf";
            WriteLine(writer, name + "_bucket", histogram.Labels, new KeyValuePair<string, string>("le", bound), histogram.CumulativeCounts[index]);
        }

        WriteLine(writer, name + "_sum", histogram.Labels, null, histogram.Sum);
        WriteLine(writer, name + "_count", histogram.Labels, null, histogram.Count);
    }

    /// <summary>
    ///     Writes one sample line. The extra label (the <c>le</c> bound of a bucket) is appended behind the regular ones.
    /// </summary>
    private static void WriteLine(TextWriter writer, string name, IReadOnlyList<KeyValuePair<string, string>> labels, KeyValuePair<string, string>? extra, double value)
    {
        writer.Write(name);

        if (labels.Count > 0 || extra is not null)
        {
            writer.Write('{');
            var first = true;

            foreach (var label in labels)
            {
                WriteLabel(writer, label, ref first);
            }

            if (extra is { } last)
            {
                WriteLabel(writer, last, ref first);
            }

            writer.Write('}');
        }

        writer.Write(' ');
        writer.WriteLine(FormatNumber(value));
    }

    /// <summary>
    ///     Writes one <c>name="value"</c> pair, preceded by a comma unless it is the first.
    /// </summary>
    private static void WriteLabel(TextWriter writer, KeyValuePair<string, string> label, ref bool first)
    {
        if (!first)
        {
            writer.Write(',');
        }

        first = false;
        writer.Write(label.Key);
        writer.Write("=\"");
        writer.Write(EscapeLabelValue(label.Value));
        writer.Write('"');
    }

    /// <summary>
    ///     Formats a number the way the exposition format wants it, which differs from .NET for NaN and infinity.
    /// </summary>
    private static string FormatNumber(double value)
    {
        if (double.IsNaN(value))
        {
            return "NaN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "+Inf" : "-Inf";
        }

        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Escapes backslashes and line breaks of a help text.
    /// </summary>
    private static string EscapeHelp(string text)
    {
        return text.Replace("\\", "\\\\").Replace("\n", "\\n");
    }

    /// <summary>
    ///     Escapes backslashes, quotes and line breaks of a label value.
    /// </summary>
    private static string EscapeLabelValue(string text)
    {
        return text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n");
    }
}
