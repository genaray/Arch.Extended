namespace Arch.Extended.Inspector.Cache;

/// <summary>
///     The <see cref="CacheLevel"/> enum
///     names the smallest level of the memory hierarchy a working set fits into.
/// </summary>
public enum CacheLevel
{
    /// <summary>
    ///     Fits into the level one data cache.
    /// </summary>
    L1 = 1,

    /// <summary>
    ///     Fits into the level two cache.
    /// </summary>
    L2 = 2,

    /// <summary>
    ///     Fits into the level three cache.
    /// </summary>
    L3 = 3,

    /// <summary>
    ///     Does not fit into any cache and is streamed from main memory.
    /// </summary>
    Memory = 4
}
