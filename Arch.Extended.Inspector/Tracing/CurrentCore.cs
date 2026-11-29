namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     Reads the logical processor the current thread runs on.
/// </summary>
internal static class CurrentCore
{
    /// <summary>
    ///     Gets the id of the logical processor.
    /// </summary>
    /// <returns>The id, or <c>-1</c> if the platform does not tell.</returns>
    public static int Get()
    {
#if NET6_0_OR_GREATER
        return Thread.GetCurrentProcessorId();
#else
        return -1;
#endif
    }
}
