using Schedulers;

namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="TracedJob{TJob}"/> struct
///     wraps a job of the <see cref="JobScheduler"/> and records every run into an <see cref="ExecutionTrace"/>.
///     It is a struct like the job itself, so tracing does not allocate.
/// </summary>
/// <typeparam name="TJob">The type of the wrapped job.</typeparam>
public struct TracedJob<TJob> : IJob
    where TJob : struct, IJob
{
    private TJob _job;
    private readonly ExecutionTrace _trace;
    private readonly string _name;

    /// <summary>
    ///     Creates a new <see cref="TracedJob{TJob}"/>.
    /// </summary>
    /// <param name="job">The job to run.</param>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to record into.</param>
    /// <param name="name">How the job is named in the trace.</param>
    public TracedJob(TJob job, ExecutionTrace trace, string name)
    {
        _job = job;
        _trace = trace;
        _name = name;
    }

    /// <inheritdoc />
    public void Execute()
    {
        var start = ExecutionTrace.GetTimestamp();
        try
        {
            _job.Execute();
        }
        finally
        {
            _trace.Record(_name, start);
        }
    }
}

/// <summary>
///     The <see cref="TracedBatchJob{TJob}"/> struct
///     wraps a batch job of the <see cref="JobScheduler"/> and records every batch into an <see cref="ExecutionTrace"/>.
/// </summary>
/// <typeparam name="TJob">The type of the wrapped job.</typeparam>
public struct TracedBatchJob<TJob> : IJobParallelForBatch
    where TJob : struct, IJobParallelForBatch
{
    private TJob _job;
    private readonly ExecutionTrace _trace;
    private readonly string _name;

    /// <summary>
    ///     Creates a new <see cref="TracedBatchJob{TJob}"/>.
    /// </summary>
    /// <param name="job">The job to run.</param>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to record into.</param>
    /// <param name="name">How the job is named in the trace.</param>
    public TracedBatchJob(TJob job, ExecutionTrace trace, string name)
    {
        _job = job;
        _trace = trace;
        _name = name;
    }

    /// <inheritdoc />
    public void Execute(int start, int count)
    {
        var begin = ExecutionTrace.GetTimestamp();
        try
        {
            _job.Execute(start, count);
        }
        finally
        {
            _trace.Record(_name, begin);
        }
    }
}
