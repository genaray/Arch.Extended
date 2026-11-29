namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="TraceScope"/> struct
///     records a span into an <see cref="ExecutionTrace"/> when it is disposed.
/// </summary>
public readonly struct TraceScope : IDisposable
{
    private readonly ExecutionTrace _trace;
    private readonly string _name;
    private readonly long _start;

    /// <summary>
    ///     Creates a scope. Use <see cref="ExecutionTrace.Begin"/> instead.
    /// </summary>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to record into.</param>
    /// <param name="name">What runs.</param>
    /// <param name="start">The timestamp of the start.</param>
    internal TraceScope(ExecutionTrace trace, string name, long start)
    {
        _trace = trace;
        _name = name;
        _start = start;
    }

    /// <summary>
    ///     Ends the span.
    /// </summary>
    public void Dispose()
    {
        _trace.Record(_name, _start);
    }
}
