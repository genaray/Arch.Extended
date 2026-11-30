using Schedulers;
using Schedulers.Utils;

namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="JobSchedulerTracing"/> class
///     schedules jobs on a <see cref="JobScheduler"/> in a way that records them into an <see cref="ExecutionTrace"/>.
/// </summary>
/// <remarks>
///     The <see cref="JobScheduler"/> offers no hooks, so only jobs scheduled through these methods are traced.
///     Jobs which Arch schedules internally, for example for its own parallel queries, stay invisible.
/// </remarks>
public static class JobSchedulerTracing
{
    /// <summary>
    ///     Schedules a job and traces it.
    /// </summary>
    /// <typeparam name="TJob">The type of the job.</typeparam>
    /// <param name="scheduler">The <see cref="JobScheduler"/>.</param>
    /// <param name="job">The job.</param>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to record into.</param>
    /// <param name="name">How the job is named in the trace.</param>
    /// <returns>The <see cref="JobHandle"/>, to flush and wait for.</returns>
    public static JobHandle ScheduleTraced<TJob>(this JobScheduler scheduler, TJob job, ExecutionTrace trace, string name)
        where TJob : struct, IJob
    {
        return scheduler.Schedule(new TracedJob<TJob>(job, trace, name));
    }

    /// <summary>
    ///     Schedules a job as child of another one and traces it. The parent is not finished before all its children are.
    ///     To run a job after another one, use <see cref="JobScheduler.AddDependency"/> on the returned handles.
    /// </summary>
    /// <typeparam name="TJob">The type of the job.</typeparam>
    /// <param name="scheduler">The <see cref="JobScheduler"/>.</param>
    /// <param name="job">The job.</param>
    /// <param name="parent">The <see cref="JobHandle"/> of the parent job.</param>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to record into.</param>
    /// <param name="name">How the job is named in the trace.</param>
    /// <returns>The <see cref="JobHandle"/>, to flush and wait for.</returns>
    public static JobHandle ScheduleTraced<TJob>(this JobScheduler scheduler, TJob job, JobHandle parent, ExecutionTrace trace, string name)
        where TJob : struct, IJob
    {
        return scheduler.Schedule(new TracedJob<TJob>(job, trace, name), parent);
    }

    /// <summary>
    ///     Schedules a job that runs in batches on several threads and traces every batch.
    /// </summary>
    /// <typeparam name="TJob">The type of the job.</typeparam>
    /// <param name="scheduler">The <see cref="JobScheduler"/>.</param>
    /// <param name="job">The job.</param>
    /// <param name="count">The amount of items to process.</param>
    /// <param name="batchSize">The amount of items each batch processes, the last batch may get fewer.</param>
    /// <param name="trace">The <see cref="ExecutionTrace"/> to record into.</param>
    /// <param name="name">How the job is named in the trace.</param>
    /// <returns>The <see cref="JobHandle"/>, to flush and wait for.</returns>
    public static JobHandle ScheduleParallelForBatchTraced<TJob>(this JobScheduler scheduler, TJob job, int count, int batchSize, ExecutionTrace trace, string name)
        where TJob : struct, IJobParallelForBatch
    {
        return scheduler.ScheduleParallelForBatch(new TracedBatchJob<TJob>(job, trace, name), count, batchSize);
    }
}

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
