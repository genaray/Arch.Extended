namespace Arch.Extended.Inspector.Cache;

/// <summary>
///     The <see cref="CacheTopology"/> class
///     describes the data cache sizes of a CPU core, the yardstick to judge working sets against.
/// </summary>
/// <remarks>
///     The sizes are not detected, because that is platform specific. Pass the values of the target machine to get meaningful estimates.
/// </remarks>
public sealed class CacheTopology
{
    /// <summary>
    ///     Creates a new <see cref="CacheTopology"/>.
    /// </summary>
    /// <param name="l1DataBytes">The size of the level one data cache.</param>
    /// <param name="l2Bytes">The size of the level two cache.</param>
    /// <param name="l3Bytes">The size of the level three cache.</param>
    /// <exception cref="ArgumentOutOfRangeException">If a size is not positive or a cache is smaller than the previous level.</exception>
    public CacheTopology(long l1DataBytes, long l2Bytes, long l3Bytes)
    {
        if (l1DataBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(l1DataBytes), l1DataBytes, "The L1 size must be greater than zero.");
        }

        if (l2Bytes < l1DataBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(l2Bytes), l2Bytes, "The L2 size must not be smaller than L1.");
        }

        if (l3Bytes < l2Bytes)
        {
            throw new ArgumentOutOfRangeException(nameof(l3Bytes), l3Bytes, "The L3 size must not be smaller than L2.");
        }

        L1DataBytes = l1DataBytes;
        L2Bytes = l2Bytes;
        L3Bytes = l3Bytes;
    }

    /// <summary>
    ///     A typical desktop core: 32 KiB L1, 1 MiB L2 and 32 MiB L3.
    /// </summary>
    public static CacheTopology Default { get; } = new(32 * 1024, 1024 * 1024, 32 * 1024 * 1024);

    /// <summary>
    ///     The size of the level one data cache in bytes.
    /// </summary>
    public long L1DataBytes { get; }

    /// <summary>
    ///     The size of the level two cache in bytes.
    /// </summary>
    public long L2Bytes { get; }

    /// <summary>
    ///     The size of the level three cache in bytes.
    /// </summary>
    public long L3Bytes { get; }

    /// <summary>
    ///     Finds the smallest cache level a working set fits into.
    /// </summary>
    /// <param name="workingSetBytes">The size of the working set in bytes.</param>
    /// <returns>The <see cref="CacheLevel"/>.</returns>
    public CacheLevel Fit(long workingSetBytes)
    {
        if (workingSetBytes <= L1DataBytes)
        {
            return CacheLevel.L1;
        }

        if (workingSetBytes <= L2Bytes)
        {
            return CacheLevel.L2;
        }

        return workingSetBytes <= L3Bytes ? CacheLevel.L3 : CacheLevel.Memory;
    }
}
