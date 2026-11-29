#if NET6_0_OR_GREATER
using System.Numerics;
#endif

namespace Arch.Extended.Inspector.Statistics;

/// <summary>
///     The <see cref="DurationHistogram"/> class
///     collects durations in a fixed set of buckets, which allows to estimate percentiles without keeping the samples.
/// </summary>
/// <remarks>
///     Buckets are logarithmic with four buckets per power of two, so a percentile is at most about 25 percent above the true value.
///     Adding a duration is allocation free. The class is not thread-safe.
/// </remarks>
public sealed class DurationHistogram
{
    private const long NanosecondsPerTick = 100;
    private const int SubBucketBits = 2;
    private const int SubBuckets = 1 << SubBucketBits;
    private const int BitsPerLong = 64;
    private const int BucketCount = BitsPerLong * SubBuckets;

    private readonly long[] _buckets = new long[BucketCount];

    /// <summary>
    ///     The amount of durations added.
    /// </summary>
    public long Count { get; private set; }

    /// <summary>
    ///     The sum of all durations.
    /// </summary>
    public TimeSpan Total => TimeSpan.FromTicks(TotalNanoseconds / NanosecondsPerTick);

    /// <summary>
    ///     The shortest duration, zero if none was added.
    /// </summary>
    public TimeSpan Min => Count == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(MinNanoseconds / NanosecondsPerTick);

    /// <summary>
    ///     The longest duration, zero if none was added.
    /// </summary>
    public TimeSpan Max => TimeSpan.FromTicks(MaxNanoseconds / NanosecondsPerTick);

    /// <summary>
    ///     The average duration, zero if none was added.
    /// </summary>
    public TimeSpan Mean => Count == 0 ? TimeSpan.Zero : TimeSpan.FromTicks(TotalNanoseconds / Count / NanosecondsPerTick);

    private long TotalNanoseconds { get; set; }

    private long MinNanoseconds { get; set; } = long.MaxValue;

    private long MaxNanoseconds { get; set; }

    /// <summary>
    ///     Adds a duration.
    /// </summary>
    /// <param name="duration">The duration. Negative values count as zero.</param>
    public void Add(TimeSpan duration)
    {
        var nanoseconds = Math.Max(0, duration.Ticks) * NanosecondsPerTick;

        _buckets[IndexOf(nanoseconds)]++;
        Count++;
        TotalNanoseconds += nanoseconds;
        MinNanoseconds = Math.Min(MinNanoseconds, nanoseconds);
        MaxNanoseconds = Math.Max(MaxNanoseconds, nanoseconds);
    }

    /// <summary>
    ///     Estimates a percentile.
    /// </summary>
    /// <param name="percentile">The percentile from zero to one, for example <c>0.95</c>.</param>
    /// <returns>The estimated duration, never beyond <see cref="Max"/>. Zero if nothing was added.</returns>
    public TimeSpan Percentile(double percentile)
    {
        if (Count == 0)
        {
            return TimeSpan.Zero;
        }

        var rank = Math.Max(1, (long)Math.Ceiling(Math.Min(1d, Math.Max(0d, percentile)) * Count));
        var seen = 0L;

        for (var index = 0; index < BucketCount; index++)
        {
            seen += _buckets[index];
            if (seen >= rank)
            {
                var estimate = Math.Min(UpperBoundOf(index), MaxNanoseconds);
                return TimeSpan.FromTicks(Math.Max(estimate, MinNanoseconds) / NanosecondsPerTick);
            }
        }

        return Max;
    }

    /// <summary>
    ///     Forgets all durations.
    /// </summary>
    public void Clear()
    {
        Array.Clear(_buckets, 0, _buckets.Length);
        Count = 0;
        TotalNanoseconds = 0;
        MinNanoseconds = long.MaxValue;
        MaxNanoseconds = 0;
    }

    /// <summary>
    ///     Finds the bucket of a value. Values below the sub bucket count get a bucket each, above that every power of two is split into <see cref="SubBuckets"/> equal parts.
    /// </summary>
    private static int IndexOf(long nanoseconds)
    {
        if (nanoseconds < SubBuckets)
        {
            return (int)nanoseconds;
        }

        var exponent = HighestBit(nanoseconds);
        var subBucket = (int)((nanoseconds >> (exponent - SubBucketBits)) & (SubBuckets - 1));
        return ((exponent - SubBucketBits + 1) << SubBucketBits) + subBucket;
    }

    /// <summary>
    ///     The largest value that lands in a bucket, the inverse of <see cref="IndexOf"/>.
    /// </summary>
    private static long UpperBoundOf(int index)
    {
        if (index < SubBuckets)
        {
            return index;
        }

        var exponent = (index >> SubBucketBits) + SubBucketBits - 1;
        var subBucket = index & (SubBuckets - 1);
        return ((long)(SubBuckets + subBucket + 1) << (exponent - SubBucketBits)) - 1;
    }

    /// <summary>
    ///     The position of the highest set bit of a positive value.
    /// </summary>
    private static int HighestBit(long value)
    {
#if NET6_0_OR_GREATER
        return BitsPerLong - 1 - BitOperations.LeadingZeroCount((ulong)value);
#else
        var bit = 0;
        while ((value >>= 1) != 0)
        {
            bit++;
        }

        return bit;
#endif
    }
}
