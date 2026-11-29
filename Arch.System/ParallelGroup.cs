using System.Text;
using Arch.Core;
using Schedulers;

namespace Arch.System;

/// <summary>
///     A <see cref="Group{T}"/> that runs systems at the same time when they do not touch the same components.
/// </summary>
/// <remarks>
///     <para>
///         <b>Flow.</b> The first update describes what every system touches, plans the stages from that and caches them. Every update then runs the stages one after another,
///         and after each stage that ran several systems at the same time it plays back the commands they recorded. In the file the steps come in that order:
///         describe access, plan stages, run a stage, play back commands.
///     </para>
///     <para>
///         What a system touches comes from <see cref="IParallelSystem.DescribeAccess"/>, which the source generator implements for systems that only consist of <c>[Query]</c> methods.
///         A system that does not say what it touches, for example because it overrides <c>Update</c> by hand, runs alone and never at the same time as another system.
///     </para>
///     <para>
///         Systems that conflict, or that were ordered with <see cref="Group{T}.Order{TSystem}"/> or an attribute, keep the order they run in, so the result is the same as running the group sequentially.
///         The group is split into stages. All systems of a stage run at the same time, the next stage starts when the previous one is done.
///     </para>
///     <para>
///         Systems running at the same time must not change the structure of the world, for example by creating or destroying entities or adding components.
///         Record such changes in a <c>CommandBuffer</c> instead. Query methods with a <c>CommandBuffer</c> parameter do that, the commands of all systems of a stage are played back together
///         once the stage is done, in the order the systems were added in. A <see cref="CommandBufferSystem{T}"/> plays back a buffer of your own and runs alone.
///     </para>
///     <para>
///         The stages run on the job scheduler of Arch, <see cref="World.SharedJobScheduler"/> has to be assigned like it has to be for parallel queries.
///         Pass an <see cref="IParallelExecutor"/> to use something else, for example a <see cref="ParallelForExecutor"/> which needs no setup.
///     </para>
///     <para>
///         <b>Stage building.</b> The stages are planned on the first update and again after systems were added, removed or ordered. Going through the systems in the order they run in,
///         every system is put into the first stage after all earlier systems it has to wait for. It has to wait for an earlier system if their <see cref="ComponentAccess"/> conflicts,
///         which is the case if one of them is exclusive or one writes a component the other one reads or writes, or if an ordering demands that the earlier one runs first.
///         Systems that only read the same components therefore share a stage. Systems of one stage keep the order they run in, which decides the order their commands are played back in.
///     </para>
///     <para>
///         <b>Threading.</b> The group must be updated by one thread at a time and not from one of its own systems. The calling thread takes part in running a stage and
///         returns only when all systems of the stage are done, so stages never overlap and everything a stage wrote is visible to the next one.
///         A system is only ever run by one thread at a time, but different systems of a stage run on different threads, so they, an <see cref="Group{T}.Observer"/> and
///         the data passed to the group must be safe for that. The data of a stage with several systems is copied once and every system of the stage receives that copy.
///     </para>
///     <para>
///         <b>Executor contract.</b> The group hands <see cref="IParallelExecutor.For"/> the amount of systems of a stage and a method which runs the system of an index.
///         The executor decides on which threads, but has to call every index exactly once and to return after all calls finished, see <see cref="IParallelExecutor"/>.
///     </para>
///     <para>
///         <b>Allocations.</b> Planning the stages allocates, updating a planned group does not, as far as the <see cref="IParallelExecutor"/> does not.
///         The <see cref="JobSchedulerExecutor"/> does not, the <see cref="ParallelForExecutor"/> does.
///     </para>
///     <para>
///         An exception thrown by a system of a stage with several systems reaches the caller wrapped in an <see cref="AggregateException"/>, a stage of one system throws it as it is.
///         Systems of the stage which did not start yet might not run.
///         The commands the systems of the stage recorded until then are played back anyway.
///     </para>
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public class ParallelGroup<T> : Group<T>
{
    private readonly IParallelExecutor _executor;

    /// <summary>
    ///     <see cref="RunStageEntry"/> as a delegate, created once so that handing it to the executor does not allocate for every stage.
    /// </summary>
    private readonly Action<int> _runStageEntry;

    /// <summary>
    ///     The systems of each stage, <see langword="null"/> if they have to be planned again.
    /// </summary>
    private SystemEntry<T>[][]? _stages;

    // The state of the stage that is running right now, read by the threads which run its systems.
    // It lives in fields because the delegate of the executor can not carry it, which is also why a group must not be updated by several threads or from one of its own systems.
    private SystemEntry<T>[] _currentStage = Array.Empty<SystemEntry<T>>();
    private SystemPhase _currentPhase;
    private T _currentData = default!;

    /// <summary>
    ///     Creates an instance with an array of <see cref="ISystem{T}"/>'s that will belong to this group.
    /// </summary>
    /// <param name="name">A unique name to identify this group</param>
    /// <param name="systems">An <see cref="ISystem{T}"/> array.</param>
    public ParallelGroup(string name, params ISystem<T>[] systems)
        : this(name, JobSchedulerExecutor.Default, systems)
    {
    }

    /// <summary>
    ///     Creates an instance with an <see cref="IEnumerable{T}"/> of <see cref="ISystem{T}"/>'s that will belong to this group.
    /// </summary>
    /// <param name="name">A unique name to identify this group</param>
    /// <param name="systems">An <see cref="IEnumerable{T}"/> of <see cref="ISystem{T}"/>.</param>
    public ParallelGroup(string name, IEnumerable<ISystem<T>> systems)
        : this(name, JobSchedulerExecutor.Default, systems)
    {
    }

    /// <summary>
    ///     Creates an instance with an <see cref="IEnumerable{T}"/> of <see cref="ISystem{T}"/>'s that will belong to this group.
    /// </summary>
    /// <param name="name">A unique name to identify this group</param>
    /// <param name="executor">The <see cref="IParallelExecutor"/> which runs the systems of a stage at the same time.</param>
    /// <param name="systems">An <see cref="IEnumerable{T}"/> of <see cref="ISystem{T}"/>.</param>
    public ParallelGroup(string name, IParallelExecutor executor, IEnumerable<ISystem<T>> systems)
        : base(name, systems)
    {
        _executor = executor;
        _runStageEntry = RunStageEntry;
    }

    /// <summary>
    ///     Runs one phase stage by stage. A stage of one system runs on the calling thread without involving the executor.
    /// </summary>
    /// <param name="phase">The <see cref="SystemPhase"/> to run.</param>
    /// <param name="t">The instance passed to the systems.</param>
    protected override void Execute(SystemPhase phase, in T t)
    {
        foreach (var stage in GetStages())
        {
            if (stage.Length == 1)
            {
                Run(stage[0], phase, in t);
                continue;
            }

            RunInParallel(stage, phase, in t);
        }
    }

    /// <summary>
    ///     Discards the planned stages, they are planned again by the next update.
    /// </summary>
    protected override void OnSystemsChanged()
    {
        _stages = null;
    }

    /// <summary>
    ///     Describes which systems run at the same time, for example to check what the group makes of the declared access.
    ///     Plans the stages if that did not happen yet.
    /// </summary>
    /// <returns>One line per stage.</returns>
    public string DescribeStages()
    {
        var builder = new StringBuilder();
        var stages = GetStages();
        for (var index = 0; index < stages.Length; index++)
        {
            var names = stages[index].Select(entry => entry.System.GetType().Name);
            builder.Append("Stage ").Append(index).Append(": ").AppendLine(string.Join(", ", names));
        }

        return builder.ToString();
    }

    #region 1. Describe access

    /// <summary>
    ///     Asks every system what it touches, a system which does not say is treated as touching everything.
    /// </summary>
    /// <returns>The <see cref="ComponentAccess"/> of each system, in the order the systems run in.</returns>
    private ComponentAccess[] DescribeAccess()
    {
        var entries = Entries;
        var accesses = new ComponentAccess[entries.Count];
        for (var index = 0; index < entries.Count; index++)
        {
            accesses[index] = entries[index].DescribeAccess();
        }

        return accesses;
    }

    #endregion

    #region 2. Plan stages

    /// <summary>
    ///     The stages of the group, built on first use and again after the systems or their order changed.
    /// </summary>
    private SystemEntry<T>[][] GetStages()
    {
        if (_stages is not null)
        {
            return _stages;
        }

        // The stages follow the order the systems run in, which is only known once the orderings are resolved.
        ResolveOrder();
        return _stages = BuildStages();
    }

    /// <summary>
    ///     Plans the stages, see the remarks of the class. Allocates, which is why the result is cached.
    /// </summary>
    private SystemEntry<T>[][] BuildStages()
    {
        var accesses = DescribeAccess();
        var types = GetSystemTypes();
        var constraints = GetConstraints(types);

        var stageOf = AssignStages(accesses, types, constraints);
        return GroupByStage(Entries, stageOf);
    }

    /// <summary>
    ///     Puts every system in the first stage after all earlier systems it conflicts with or has to run after, which keeps their order.
    ///     Systems that have nothing to do with each other end up in the same stage, no matter how far apart they were added.
    /// </summary>
    /// <param name="accesses">What each system touches, in the order the systems run in.</param>
    /// <param name="types">The types of the systems, in the same order.</param>
    /// <param name="constraints">The orderings that apply to the group.</param>
    /// <returns>The index of the stage of each system.</returns>
    private static int[] AssignStages(ComponentAccess[] accesses, Type[] types, List<OrderConstraint> constraints)
    {
        var stageOf = new int[accesses.Length];
        for (var index = 0; index < accesses.Length; index++)
        {
            for (var earlier = 0; earlier < index; earlier++)
            {
                if (MustWaitFor(accesses, types, constraints, index, earlier))
                {
                    stageOf[index] = Math.Max(stageOf[index], stageOf[earlier] + 1);
                }
            }
        }

        return stageOf;
    }

    /// <summary>
    ///     Checks if a system may not run before an earlier one is done, because they conflict or an ordering demands it.
    /// </summary>
    private static bool MustWaitFor(ComponentAccess[] accesses, Type[] types, List<OrderConstraint> constraints, int index, int earlier)
    {
        if (accesses[index].ConflictsWith(accesses[earlier]))
        {
            return true;
        }

        foreach (var constraint in constraints)
        {
            if (constraint.Requires(types[earlier], types[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Collects the systems of each stage, which keep the order they run in inside of it.
    /// </summary>
    private static SystemEntry<T>[][] GroupByStage(IReadOnlyList<SystemEntry<T>> entries, int[] stageOf)
    {
        var stageCount = stageOf.Length == 0 ? 0 : stageOf.Max() + 1;
        var stages = new List<SystemEntry<T>>[stageCount];
        for (var index = 0; index < entries.Count; index++)
        {
            (stages[stageOf[index]] ??= new List<SystemEntry<T>>()).Add(entries[index]);
        }

        return stages.Select(stage => stage.ToArray()).ToArray();
    }

    #endregion

    #region 3. Run a stage

    /// <summary>
    ///     Runs a stage of several systems on the executor and plays back their commands afterwards, also if one of the systems threw.
    /// </summary>
    private void RunInParallel(SystemEntry<T>[] stage, SystemPhase phase, in T t)
    {
        // Queries are created lazily and share state, so they are resolved on this thread before the others start.
        foreach (var entry in stage)
        {
            entry.PrepareQueries();
            SetDeferredPlayback(entry, true);
        }

        _currentStage = stage;
        _currentPhase = phase;
        _currentData = t;
        try
        {
            _executor.For(stage.Length, _runStageEntry);
        }
        finally
        {
            _currentStage = Array.Empty<SystemEntry<T>>();
            _currentData = default!;
            PlaybackCommands(stage, phase);
        }
    }

    /// <summary>
    ///     The body handed to the executor, runs one system of the current stage.
    /// </summary>
    private void RunStageEntry(int index)
    {
        Run(_currentStage[index], _currentPhase, in _currentData);
    }

    #endregion

    #region 4. Play back commands

    /// <summary>
    ///     Applies the commands the systems of a stage recorded, one system after another in the order they were added in.
    ///     Nothing runs anymore, so the world may change now.
    /// </summary>
    private void PlaybackCommands(SystemEntry<T>[] stage, SystemPhase phase)
    {
        foreach (var entry in stage)
        {
            SetDeferredPlayback(entry, false);
        }

        foreach (var entry in stage)
        {
            PlaybackCommands(entry, phase);
        }
    }

    /// <summary>
    ///     Applies the commands of one system and tells the <see cref="Group{T}.Observer"/>, so it can say what the system did to the world.
    /// </summary>
    private void PlaybackCommands(SystemEntry<T> entry, SystemPhase phase)
    {
        if (entry.CommandRecorder is null)
        {
            return;
        }

        var observer = Observer;
        observer?.OnCommandsPlayingBack(entry.System, phase);
        entry.CommandRecorder.PlaybackCommands();
        observer?.OnCommandsPlayedBack(entry.System, phase);
    }

    /// <summary>
    ///     Tells a system that records commands whether it has to leave their playback to the group.
    /// </summary>
    private static void SetDeferredPlayback(SystemEntry<T> entry, bool deferred)
    {
        if (entry.CommandRecorder is not null)
        {
            entry.CommandRecorder.DefersCommandPlayback = deferred;
        }
    }

    #endregion
}

/// <summary>
///     The <see cref="IParallelExecutor"/> interface
///     runs the systems of one <see cref="ParallelGroup{T}"/> stage on several threads.
///     <see cref="JobSchedulerExecutor"/> uses the job scheduler of Arch, <see cref="ParallelForExecutor"/> the .NET thread pool.
///     Implement it to use something else.
/// </summary>
/// <remarks>
///     An executor is called by one thread at a time per group, but may be shared by several groups and must be thread-safe if they run on different threads.
///     It is called for stages of two or more systems only. The calling thread is allowed, and expected, to take part in the work.
///     To keep updates allocation free, an executor should not allocate per call.
/// </remarks>
public interface IParallelExecutor
{
    /// <summary>
    ///     Calls <paramref name="body"/> for every index from zero to <paramref name="count"/> (exclusive), the calls may run at the same time.
    ///     Returns after all calls are done, because the systems share state the caller changes afterwards. Exceptions are thrown in an <see cref="AggregateException"/> after all calls finished.
    ///     Every index is called exactly once, in no particular order.
    /// </summary>
    /// <param name="count">The amount of calls.</param>
    /// <param name="body">The method to call with each index.</param>
    void For(int count, Action<int> body);
}

/// <summary>
///     The <see cref="JobSchedulerExecutor"/> class
///     is the default <see cref="IParallelExecutor"/> of a <see cref="ParallelGroup{T}"/>, it runs the systems of a stage on the <see cref="JobScheduler"/> of Arch.
///     Without a scheduler passed to it, it uses <see cref="World.SharedJobScheduler"/> which parallel queries need as well.
/// </summary>
/// <remarks>
///     The calling thread runs the first system itself and the others are handed to the scheduler, so a stage of one system never waits for a thread to wake up.
///     Nothing is allocated while running, the jobs are pooled by the scheduler.
///     Parallel queries of Arch must be started from the main thread only, which is why systems that use them never run inside of a stage with others.
/// </remarks>
public sealed class JobSchedulerExecutor : IParallelExecutor
{
    private readonly JobScheduler? _scheduler;

    /// <summary>
    ///     The shared instance which uses <see cref="World.SharedJobScheduler"/>, no matter when that one is assigned.
    /// </summary>
    public static JobSchedulerExecutor Default { get; } = new();

    /// <summary>
    ///     Creates a new <see cref="JobSchedulerExecutor"/>.
    /// </summary>
    /// <param name="scheduler">The <see cref="JobScheduler"/> to run the systems on, <see langword="null"/> uses <see cref="World.SharedJobScheduler"/>.</param>
    public JobSchedulerExecutor(JobScheduler? scheduler = null)
    {
        _scheduler = scheduler;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">If there is no <see cref="JobScheduler"/> to run on.</exception>
    public void For(int count, Action<int> body)
    {
        if (count <= 0)
        {
            return;
        }

        if (count == 1)
        {
            body(0);
            return;
        }

        var scheduler = GetScheduler();
        var helpers = ScheduleHelpers(scheduler, count, body);
        RunAndWait(scheduler, helpers, body);
    }

    /// <summary>
    ///     Returns the scheduler passed to the constructor, or the shared one, which is looked up on every call since it may be assigned after this executor was created.
    /// </summary>
    /// <exception cref="InvalidOperationException">If there is neither.</exception>
    private JobScheduler GetScheduler()
    {
        return _scheduler ?? World.SharedJobScheduler ?? throw new InvalidOperationException(
            $"A {nameof(ParallelGroup<object>)} needs a job scheduler, assign an instance to {nameof(World)}.{nameof(World.SharedJobScheduler)} or pass one to the {nameof(JobSchedulerExecutor)}.");
    }

    /// <summary>
    ///     Schedules a job for every index except the first one, which the calling thread runs.
    /// </summary>
    /// <returns>The <see cref="JobHandle"/> of the first job, which is the parent of all others, so waiting for it waits for all of them.</returns>
    private static JobHandle ScheduleHelpers(JobScheduler scheduler, int count, Action<int> body)
    {
        // The parent is flushed last. A job can only be linked to a parent that did not finish yet, and it can not finish before it was flushed.
        var parent = scheduler.Schedule(new IndexJob(body, 1));
        for (var index = 2; index < count; index++)
        {
            scheduler.Flush(scheduler.Schedule(new IndexJob(body, index), parent));
        }

        scheduler.Flush(parent);
        return parent;
    }

    /// <summary>
    ///     Runs the first index on the calling thread and waits for the others, also if the first one throws, since they use state the caller is about to change.
    /// </summary>
    private static void RunAndWait(JobScheduler scheduler, JobHandle helpers, Action<int> body)
    {
        List<Exception>? failures = null;

        try
        {
            body(0);
        }
        catch (Exception exception)
        {
            (failures ??= new List<Exception>()).Add(exception);
        }

        try
        {
            scheduler.Wait(helpers);
        }
        catch (AggregateException exception)
        {
            (failures ??= new List<Exception>()).AddRange(exception.InnerExceptions);
        }

        if (failures is not null)
        {
            throw new AggregateException(failures);
        }
    }

    /// <summary>
    ///     A job which calls the body of the stage with one index. A struct, so scheduling it does not allocate.
    /// </summary>
    private readonly struct IndexJob : IJob
    {
        private readonly Action<int> _body;
        private readonly int _index;

        /// <summary>
        ///     Creates a job that calls <paramref name="body"/> with <paramref name="index"/>.
        /// </summary>
        /// <param name="body">The body of the stage.</param>
        /// <param name="index">The index to call it with.</param>
        public IndexJob(Action<int> body, int index)
        {
            _body = body;
            _index = index;
        }

        /// <inheritdoc />
        public void Execute()
        {
            _body(_index);
        }
    }
}

/// <summary>
///     The <see cref="ParallelForExecutor"/> class
///     is an <see cref="IParallelExecutor"/> that uses <see cref="Parallel.For(int, int, ParallelOptions, Action{int})"/> and therefore the .NET thread pool.
///     It needs no setup, but allocates a little for every stage.
/// </summary>
public sealed class ParallelForExecutor : IParallelExecutor
{
    private readonly ParallelOptions _options;

    /// <summary>
    ///     The shared instance which uses as many threads as the thread pool offers.
    /// </summary>
    public static ParallelForExecutor Default { get; } = new();

    /// <summary>
    ///     Creates a new <see cref="ParallelForExecutor"/>.
    /// </summary>
    /// <param name="maxDegreeOfParallelism">The maximum amount of systems that run at the same time, -1 means no limit.</param>
    public ParallelForExecutor(int maxDegreeOfParallelism = -1)
    {
        _options = new ParallelOptions { MaxDegreeOfParallelism = maxDegreeOfParallelism };
    }

    /// <inheritdoc />
    public void For(int count, Action<int> body)
    {
        Parallel.For(0, count, _options, body);
    }
}
