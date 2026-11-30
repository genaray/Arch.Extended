using System.Globalization;

namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="ByteFormatter"/> class
///     formats byte counts for human readable messages, the advisors use it for theirs.
/// </summary>
public static class ByteFormatter
{
    private const int BytesPerUnit = 1024;

    private static readonly string[] Units = { "B", "KiB", "MiB", "GiB", "TiB" };

    /// <summary>
    ///     Formats <paramref name="bytes"/> using the largest binary unit that keeps the value above one, for example <c>12.5 KiB</c>.
    /// </summary>
    /// <param name="bytes">The amount of bytes.</param>
    /// <returns>The formatted text, independent of the current culture.</returns>
    public static string Format(long bytes)
    {
        var value = (double)bytes;
        var unit = 0;

        while (Math.Abs(value) >= BytesPerUnit && unit < Units.Length - 1)
        {
            value /= BytesPerUnit;
            unit++;
        }

        return unit == 0
            ? $"{bytes} {Units[0]}"
            : $"{value.ToString("0.#", CultureInfo.InvariantCulture)} {Units[unit]}";
    }
}
