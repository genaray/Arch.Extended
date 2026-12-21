using System.Buffers;
using System.Text;
using Arch.Core;
using Schedulers;
using Schedulers.Utils;

namespace Arch.System;

/// <summary>
///     A <see cref="Group{T}"/> that runs systems at the same time when they do not touch the same components.
/// </summary>
/// <remarks>
///     <para>
///         <b>Flow.</b> The first update describes what every system touches, plans from that which system has to wait for which and caches the plan.
///         Every update then runs the systems as a graph, each one as soon as the systems it waits for are done, and plays back the commands they recorded.
///         In the file the steps come in that order: describe access, plan who waits for whom, run the graph, play back commands.
///     </para>
///     <para>
///         What a system touches comes from <see cref="IParallelSystem.DescribeAccess"/>, which the source generator implements for systems that only consist of <c>[Query]</c> methods.
///         A system that does not say what it touches, for example because it overrides <c>Update</c> by hand, runs alone and never at the same time as another system.
///     </para>
///     <para>
///         Systems that conflict, or that were ordered with <see cref="Group{T}.Order{TSystem}"/> or an attribute, keep the order they run in, so the result is the same as running the group sequentially.
///         Systems that have nothing to do with each other run at the same time, no matter how far apart they were added, and none of them waits for a system it does not conflict with.
///     </para>
///     <para>
///         Systems running at the same time must not change the structure of the world, for example by creating or destroying entities or adding components.
///         Record such changes in a <c>CommandBuffer</c> instead, query methods with a <c>CommandBuffer</c> parameter do that.
///         A <see cref="CommandBufferSystem{T}"/> plays back a buffer of your own and runs alone.
///     </para>
///     <para>
///         <b>Playing back commands.</b> The commands a system recorded are applied at the next point where nothing else runs: right before a system that runs alone,
///         and when the update of the phase ends. They are always applied in the order the systems were added in. A system that runs alone is not told to defer its commands,
///         it applies them itself after each query, like it does in a plain <see cref="Group{T}"/>. Commands are therefore not applied after a group of systems that ran together,
///         as a <see cref="ParallelGroup{T}"/> did before it ran its systems as a graph, but when everything before a system that runs alone is done.
///         Put a system that runs alone, for example a <see cref="CommandBufferSystem{T}"/>, where the changes have to be visible.
///     </para>
///     <para>
///         The systems run on the job scheduler of Arch, <see cref="World.SharedJobScheduler"/> has to be assigned like it has to be for parallel queries.
///         Pass an <see cref="IParallelExecutor"/> to use something else, for example a <see cref="ParallelForExecutor"/> which needs no setup.
///     </para>
///     <para>
///         <b>Planning.</b> The plan is made on the first update and again after systems were added, removed or ordered, see <see cref="GetSchedule"/> and <see cref="DescribePlan"/>.
///         Going through the systems in the order they run in, every system gets the earlier systems it has to wait for. It waits for an earlier system if their <see cref="ComponentAccess"/> conflicts,
///         which is the case if one of them writes a component the other one reads or writes (<see cref="WaitReason.Conflict"/>), or if an ordering demands that the earlier one runs first (<see cref="WaitReason.Order"/>).
///         Systems that only read the same components therefore do not wait for each other.
///         A system that runs alone, because it does not say what it touches or is exclusive, waits for all earlier systems, and every system waits for the last earlier system that runs alone
///         (<see cref="WaitReason.Barrier"/>). Behind a barrier a system only lists its own conflicts and orderings with the systems after it, the barrier already waits for everything before.
///     </para>
///     <para>
///         <b>Threading.</b> The group must be updated by one thread at a time and not from one of its own systems. The calling thread may take part in running the systems and
///         returns only when all of them are done. A system is only ever run by one thread at a time, but different systems run on different threads, so they, an <see cref="Group{T}.Observer"/> and
///         the data passed to the group must be safe for that. The data is copied once and every system receives that copy.
///     </para>
///     <para>
///         <b>Running.</b> If every system waits for the one before it, as it does when all of them conflict, the group runs them one after another on the calling thread like a plain <see cref="Group{T}"/>,
///         without an executor. Queries still flush their own commands immediately. The group applies any remaining commands before each exclusive system and at the end of the phase.
///         Otherwise it hands <see cref="IParallelExecutor.Run"/> the amount of systems and for each system the ones it waits for.
///         The executor decides on which threads, but has to call every index exactly once, after the ones it waits for, and to return after all calls finished, see <see cref="IParallelExecutor"/>.
///         A disabled system does nothing and counts as done as soon as the systems it waits for are, a disabled system that runs alone therefore still separates the systems before it from the ones after it.
///     </para>
///     <para>
///         <b>Allocations.</b> Planning allocates, updating a planned group does not, as far as the <see cref="IParallelExecutor"/> does not.
///         The <see cref="JobSchedulerExecutor"/> does not, the <see cref="ParallelForExecutor"/> does.
///     </para>
///     <para>
///         An exception thrown by a system reaches the caller wrapped in an <see cref="AggregateException"/> if the systems ran on the executor, as it is when they run one after another.
///         Systems that do not have to wait for the failed one still run, the ones that wait for it do as well. The commands recorded until then are played back anyway.
///     </para>
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public class ParallelGroup<T> : Group<T>
{
    private readonly IParallelExecutor _executor;

    /// <summary>
    ///     <see cref="RunSystem"/> as a delegate, created once so that handing it to the executor does not allocate for every update.
    /// </summary>
    private readonly Action<int> _runSystem;

    /// <summary>
    ///     Who waits for whom, <see langword="null"/> if it has to be planned again.
    /// </summary>
    private Plan? _plan;

    // The state of the phase that is running right now, read by the threads which run its systems.
    // It lives in fields because the delegate of the executor can not carry it, which is also why a group must not be updated by several threads or from one of its own systems.
    private Plan _runningPlan = Plan.Empty;
    private SystemPhase _runningPhase;
    private T _runningData = default!;

    /// <summary>
    ///     The first system whose commands were not played back yet, all before it were. Only changed while a system that runs alone is the only one running, or after all are done.
    /// </summary>
    private int _firstPending;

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
    /// <param name="executor">The <see cref="IParallelExecutor"/> which runs the systems at the same time.</param>
    /// <param name="systems">An <see cref="IEnumerable{T}"/> of <see cref="ISystem{T}"/>.</param>
    public ParallelGroup(string name, IParallelExecutor executor, IEnumerable<ISystem<T>> systems)
        : base(name, systems)
    {
        _executor = executor;
        _runSystem = RunSystem;
    }

    /// <summary>
    ///     Runs one phase, one system after another if every system waits for the one before it, otherwise as a graph on the executor.
    /// </summary>
    /// <param name="phase">The <see cref="SystemPhase"/> to run.</param>
    /// <param name="t">The instance passed to the systems.</param>
    protected override void Execute(SystemPhase phase, in T t)
    {
        var plan = GetPlan();
        if (plan.IsChain)
        {
            RunChain(plan, phase, in t);
            return;
        }

        RunGraph(plan, phase, in t);
    }

    /// <summary>
    ///     Discards the plan, it is made again by the next update.
    /// </summary>
    protected override void OnSystemsChanged()
    {
        _plan = null;
    }

    /// <summary>
    ///     Returns which systems every system waits for, in the order the systems run in. Plans if that did not happen yet.
    ///     Updating a group which was not changed does not plan again, so this does not allocate then either.
    /// </summary>
    /// <returns>One entry per system.</returns>
    public IReadOnlyList<SystemSchedule<T>> GetSchedule()
    {
        return GetPlan().Schedule;
    }

    /// <summary>
    ///     Describes which systems wait for which, for example to check what the group makes of the declared access.
    ///     Plans if that did not happen yet.
    /// </summary>
    /// <returns>One line per system, which names the systems it waits for and says if it runs alone.</returns>
    public string DescribePlan()
    {
        var builder = new StringBuilder();
        foreach (var entry in GetPlan().Schedule)
        {
            builder.Append(entry.System.GetType().Name);
            if (entry.WaitsFor.Count > 0)
            {
                builder.Append(" waits for ").Append(string.Join(", ", entry.WaitsFor.Select(wait => wait.System.GetType().Name)));
            }

            if (entry.RunsAlone)
            {
                builder.Append(" (runs alone)");
            }

            builder.AppendLine();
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

    #region 2. Plan who waits for whom

    /// <summary>
    ///     The plan of the group, made on first use and again after the systems or their order changed.
    /// </summary>
    private Plan GetPlan()
    {
        if (_plan is not null)
        {
            return _plan;
        }

        // The plan follows the order the systems run in, which is only known once the orderings are resolved.
        ResolveOrder();
        return _plan = BuildPlan();
    }

    /// <summary>
    ///     Plans which system waits for which, see the remarks of the class. Allocates, which is why the result is cached.
    /// </summary>
    private Plan BuildPlan()
    {
        var accesses = DescribeAccess();
        var types = GetSystemTypes();
        var constraints = GetConstraints(types);

        var entries = Entries.ToArray();
        var schedule = new SystemSchedule<T>[entries.Length];
        var waitsFor = new int[entries.Length][];
        var lastBarrier = -1;
        for (var index = 0; index < entries.Length; index++)
        {
            var waits = FindWaits(accesses, types, constraints, index, lastBarrier);
            waitsFor[index] = waits.Select(wait => wait.Earlier).ToArray();

            var runsAlone = accesses[index].IsExclusive;
            schedule[index] = new SystemSchedule<T>(
                entries[index].System,
                waits.Select(wait => new SystemWait<T>(entries[wait.Earlier].System, wait.Reason)).ToArray(),
                runsAlone);

            if (runsAlone)
            {
                lastBarrier = index;
            }
        }

        return new Plan(entries, schedule, waitsFor);
    }

    /// <summary>
    ///     Finds the earlier systems a system has to wait for, which are the last barrier and the systems after it that it conflicts with or has to run after.
    ///     A system that runs alone waits for all of them. The systems before the last barrier are left out, since the barrier waits for them.
    /// </summary>
    /// <param name="accesses">What each system touches, in the order the systems run in.</param>
    /// <param name="types">The types of the systems, in the same order.</param>
    /// <param name="constraints">The orderings that apply to the group.</param>
    /// <param name="index">The system to find the waits of.</param>
    /// <param name="lastBarrier">The last system before it that runs alone, or -1 if there is none.</param>
    /// <returns>The earlier systems with the reason to wait for them, in the order they run in.</returns>
    private static List<(int Earlier, WaitReason Reason)> FindWaits(ComponentAccess[] accesses, Type[] types, List<OrderConstraint> constraints, int index, int lastBarrier)
    {
        var waits = new List<(int, WaitReason)>();
        if (lastBarrier >= 0)
        {
            waits.Add((lastBarrier, WaitReason.Barrier));
        }

        for (var earlier = lastBarrier + 1; earlier < index; earlier++)
        {
            var reason = FindReason(accesses, types, constraints, index, earlier);
            if (reason is not null)
            {
                waits.Add((earlier, reason.Value));
            }
        }

        return waits;
    }

    /// <summary>
    ///     Finds out why a system may not run before an earlier one is done, if it may not.
    /// </summary>
    /// <returns>The reason, or <see langword="null"/> if the systems have nothing to do with each other.</returns>
    private static WaitReason? FindReason(ComponentAccess[] accesses, Type[] types, List<OrderConstraint> constraints, int index, int earlier)
    {
        if (accesses[index].IsExclusive)
        {
            return WaitReason.Barrier;
        }

        if (accesses[index].ConflictsWith(accesses[earlier]))
        {
            return WaitReason.Conflict;
        }

        foreach (var constraint in constraints)
        {
            if (constraint.Requires(types[earlier], types[index]))
            {
                return WaitReason.Order;
            }
        }

        return null;
    }

    #endregion

    #region 3. Run the plan

    /// <summary>
    ///     Runs a chain on the calling thread. Only systems reached before a failure can have recorded commands.
    /// </summary>
    private void RunChain(Plan plan, SystemPhase phase, in T t)
    {
        _firstPending = 0;
        var started = 0;
        try
        {
            while (started < plan.Entries.Length)
            {
                RunPlannedSystem(plan, started++, phase, in t);
            }
        }
        finally
        {
            PlaybackCommands(plan, started, phase);
        }
    }

    /// <summary>
    ///     Runs a phase on the executor and plays back the commands afterwards, also if one of the systems threw.
    /// </summary>
    private void RunGraph(Plan plan, SystemPhase phase, in T t)
    {
        // Queries are created lazily and share state, so they are resolved on this thread before the others start.
        for (var index = 0; index < plan.Entries.Length; index++)
        {
            plan.Entries[index].PrepareQueries();
            SetDeferredPlayback(plan, index, true);
        }

        _runningPlan = plan;
        _runningPhase = phase;
        _runningData = t;
        _firstPending = 0;
        try
        {
            _executor.Run(plan.Entries.Length, plan.WaitsFor, _runSystem);
        }
        finally
        {
            _runningPlan = Plan.Empty;
            _runningData = default!;
            for (var index = 0; index < plan.Entries.Length; index++)
            {
                SetDeferredPlayback(plan, index, false);
            }

            PlaybackCommands(plan, plan.Entries.Length, phase);
        }
    }

    /// <summary>
    ///     The body handed to the executor, runs one system of the running plan.
    ///     A system that runs alone is preceded by the playback of everything recorded before it, since nothing else runs now.
    /// </summary>
    private void RunSystem(int index)
    {
        RunPlannedSystem(_runningPlan, index, _runningPhase, in _runningData);
    }

    private void RunPlannedSystem(Plan plan, int index, SystemPhase phase, in T t)
    {
        if (plan.Schedule[index].RunsAlone)
        {
            PlaybackCommands(plan, index, phase);
        }

        Run(plan.Entries[index], phase, in t);
    }

    #endregion

    #region 4. Play back commands

    /// <summary>
    ///     Applies the commands the systems recorded that were not applied yet, up to the system before <paramref name="end"/>, one system after another in the order they were added in.
    ///     Nothing else runs when this is called, so the world may change now.
    /// </summary>
    private void PlaybackCommands(Plan plan, int end, SystemPhase phase)
    {
        while (_firstPending < end)
        {
            var index = _firstPending++;
            if (!plan.Schedule[index].RunsAlone)
            {
                PlaybackCommands(plan.Entries[index], phase, plan.IsChain);
            }
        }
    }

    /// <summary>
    ///     Applies the commands of one system and tells the <see cref="Group{T}.Observer"/>, so it can say what the system did to the world.
    /// </summary>
    private void PlaybackCommands(SystemEntry<T> entry, SystemPhase phase, bool isChain)
    {
        // Queries in a chain may already have flushed their own commands.
        if (entry.CommandRecorder is null || (isChain && !entry.CommandRecorder.HasPendingCommands))
        {
            return;
        }

        var observer = Observer;
        observer?.OnCommandsPlayingBack(entry.System, phase);
        entry.CommandRecorder.PlaybackCommands();
        observer?.OnCommandsPlayedBack(entry.System, phase);
    }

    /// <summary>
    ///     Tells a system that records commands whether it has to leave their playback to the group. A system that runs alone does not have to,
    ///     nothing else runs while it does, so it plays them back itself after each query and later queries see the changes of earlier ones.
    /// </summary>
    private static void SetDeferredPlayback(Plan plan, int index, bool deferred)
    {
        var recorder = plan.Entries[index].CommandRecorder;
        if (recorder is not null && !plan.Schedule[index].RunsAlone)
        {
            recorder.DefersCommandPlayback = deferred;
        }
    }

    #endregion

    /// <summary>
    ///     Which system waits for which, planned once for the systems in the order they run in.
    /// </summary>
    private sealed class Plan
    {
        /// <summary>
        ///     The plan of no systems.
        /// </summary>
        public static readonly Plan Empty = new(Array.Empty<SystemEntry<T>>(), Array.Empty<SystemSchedule<T>>(), Array.Empty<int[]>());

        /// <summary>
        ///     Creates a plan.
        /// </summary>
        /// <param name="entries">The systems, in the order they run in.</param>
        /// <param name="schedule">The public description of what each system waits for.</param>
        /// <param name="waitsFor">The indices of the systems each system waits for, which is what the executor needs.</param>
        public Plan(SystemEntry<T>[] entries, SystemSchedule<T>[] schedule, int[][] waitsFor)
        {
            Entries = entries;
            Schedule = schedule;
            WaitsFor = waitsFor;
            IsChain = IsChainOf(waitsFor);
        }

        /// <summary>
        ///     The systems, in the order they run in.
        /// </summary>
        public SystemEntry<T>[] Entries { get; }

        /// <summary>
        ///     What each system waits for, as it is handed out by <see cref="GetSchedule"/>.
        /// </summary>
        public SystemSchedule<T>[] Schedule { get; }

        /// <summary>
        ///     The indices of the systems each system waits for.
        /// </summary>
        public int[][] WaitsFor { get; }

        /// <summary>
        ///     If every system waits for the one before it, so that running them one after another loses nothing.
        /// </summary>
        public bool IsChain { get; }

        private static bool IsChainOf(int[][] waitsFor)
        {
            for (var index = 1; index < waitsFor.Length; index++)
            {
                if (Array.IndexOf(waitsFor[index], index - 1) < 0)
                {
                    return false;
                }
            }

            return true;
        }
    }
}

/// <summary>
///     The <see cref="WaitReason"/> enum
///     names why a system of a <see cref="ParallelGroup{T}"/> may not start before an earlier one is done.
/// </summary>
public enum WaitReason
{
    /// <summary>
    ///     Their <see cref="ComponentAccess"/> conflicts, one of them writes something the other one reads or writes.
    /// </summary>
    Conflict = 0,

    /// <summary>
    ///     An ordering demands it, stated with <see cref="Group{T}.Order{TSystem}"/> or with <see cref="UpdateAfterAttribute"/> or <see cref="UpdateBeforeAttribute"/>.
    /// </summary>
    Order = 1,

    /// <summary>
    ///     One of the two runs alone, because it does not say what it touches or is exclusive. It waits for all earlier systems and every later system waits for it.
    /// </summary>
    Barrier = 2
}

/// <summary>
///     The <see cref="SystemWait{T}"/> struct
///     says that a system of a <see cref="ParallelGroup{T}"/> waits for an earlier one, and why.
/// </summary>
/// <param name="System">The system that has to be done first.</param>
/// <param name="Reason">Why the system has to wait for it.</param>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public readonly record struct SystemWait<T>(ISystem<T> System, WaitReason Reason);

/// <summary>
///     The <see cref="SystemSchedule{T}"/> struct
///     describes when a system of a <see cref="ParallelGroup{T}"/> may start, see <see cref="ParallelGroup{T}.GetSchedule"/>.
///     It starts as soon as all systems it waits for are done, so it runs at the same time as every system that is not related to it through those waits.
/// </summary>
/// <param name="System">The system.</param>
/// <param name="WaitsFor">The earlier systems it waits for, in the order they run in, empty if it may start right away.
/// Systems it waits for only through other systems are not listed, and behind a barrier only the barrier and the later conflicts are.</param>
/// <param name="RunsAlone">If the system runs alone, which makes it a barrier: it waits for all earlier systems and the later ones wait for it.</param>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public readonly record struct SystemSchedule<T>(ISystem<T> System, IReadOnlyList<SystemWait<T>> WaitsFor, bool RunsAlone);

/// <summary>
///     The <see cref="IParallelExecutor"/> interface
///     runs the systems of one <see cref="ParallelGroup{T}"/> on several threads, each one after the systems it waits for.
///     <see cref="JobSchedulerExecutor"/> uses the job scheduler of Arch, <see cref="ParallelForExecutor"/> the .NET thread pool.
///     Implement it to use something else.
/// </summary>
/// <remarks>
///     An executor is called by one thread at a time per group, but may be shared by several groups and must be thread-safe if they run on different threads.
///     It is called for groups where at least two systems may run at the same time only. The calling thread is allowed, and expected, to take part in the work.
///     To keep updates allocation free, an executor should not allocate per call.
/// </remarks>
public interface IParallelExecutor
{
    /// <summary>
    ///     Calls <paramref name="run"/> for every index from zero to <paramref name="count"/> (exclusive), each one after the calls of the indices it waits for finished.
    ///     Calls that do not wait for each other may run at the same time, in no particular order.
    ///     Returns after all calls are done, because the systems share state the caller changes afterwards.
    ///     Exceptions are collected, the other calls still happen, and thrown in an <see cref="AggregateException"/> after all calls finished.
    ///     A call that threw counts as finished for the calls waiting for it.
    /// </summary>
    /// <param name="count">The amount of calls.</param>
    /// <param name="waitsFor">For every index, the indices that have to be done before it, all of them lower than the index. It must not be changed or kept.</param>
    /// <param name="run">The method to call with each index, exactly once.</param>
    void Run(int count, int[][] waitsFor, Action<int> run);
}

/// <summary>
///     The <see cref="JobSchedulerExecutor"/> class
///     is the default <see cref="IParallelExecutor"/> of a <see cref="ParallelGroup{T}"/>, it runs the systems on the <see cref="JobScheduler"/> of Arch.
///     Without a scheduler passed to it, it uses <see cref="World.SharedJobScheduler"/> which parallel queries need as well.
/// </summary>
/// <remarks>
///     Every system is a job that depends on the jobs of the systems it waits for. The calling thread works on the jobs while it waits for all of them.
///     Nothing is allocated while running, the jobs are pooled by the scheduler and the handles are rented from the shared <see cref="ArrayPool{T}"/>.
///     Parallel queries of Arch must be started from the main thread only, which is why systems that use them run alone.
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
    public void Run(int count, int[][] waitsFor, Action<int> run)
    {
        if (count <= 0)
        {
            return;
        }

        var scheduler = GetScheduler();
        var handles = ArrayPool<JobHandle>.Shared.Rent(count);
        try
        {
            ScheduleAll(scheduler, handles, count, waitsFor, run);
            scheduler.Wait(handles.AsSpan(0, count));
        }
        finally
        {
            ArrayPool<JobHandle>.Shared.Return(handles, clearArray: true);
        }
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
    ///     Schedules a job for every index, links it to the jobs it waits for and hands the jobs that wait for nothing to the workers.
    ///     The others are handed over by the scheduler once everything they wait for is done. A dependency has to be added before the job it is on is flushed, hence the order.
    /// </summary>
    /// <param name="scheduler">The <see cref="JobScheduler"/>.</param>
    /// <param name="handles">Receives the <see cref="JobHandle"/> of every index.</param>
    /// <param name="count">The amount of indices.</param>
    /// <param name="waitsFor">The indices every index waits for.</param>
    /// <param name="run">The method the jobs call.</param>
    private static void ScheduleAll(JobScheduler scheduler, JobHandle[] handles, int count, int[][] waitsFor, Action<int> run)
    {
        for (var index = 0; index < count; index++)
        {
            handles[index] = scheduler.Schedule(new RunJob(run, index));
        }

        for (var index = 0; index < count; index++)
        {
            foreach (var earlier in waitsFor[index])
            {
                scheduler.AddDependency(handles[index], handles[earlier]);
            }
        }

        for (var index = 0; index < count; index++)
        {
            if (waitsFor[index].Length == 0)
            {
                scheduler.Flush(handles[index]);
            }
        }
    }

    /// <summary>
    ///     A job which calls the method of the executor with one index. A struct, so scheduling it does not allocate.
    /// </summary>
    private readonly struct RunJob : IJob
    {
        private readonly Action<int> _run;
        private readonly int _index;

        /// <summary>
        ///     Creates a job that calls <paramref name="run"/> with <paramref name="index"/>.
        /// </summary>
        /// <param name="run">The method to call.</param>
        /// <param name="index">The index to call it with.</param>
        public RunJob(Action<int> run, int index)
        {
            _run = run;
            _index = index;
        }

        /// <inheritdoc />
        public void Execute()
        {
            _run(_index);
        }
    }
}

/// <summary>
///     The <see cref="ParallelForExecutor"/> class
///     is an <see cref="IParallelExecutor"/> that uses the .NET thread pool.
///     It needs no setup, but allocates for every call.
/// </summary>
/// <remarks>
///     Every index is queued on the thread pool once all indices it waits for are done, which is counted down by the threads that finish them.
///     The calling thread only waits.
/// </remarks>
public sealed class ParallelForExecutor : IParallelExecutor
{
    private readonly int _maxDegreeOfParallelism;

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
        _maxDegreeOfParallelism = maxDegreeOfParallelism;
    }

    /// <inheritdoc />
    public void Run(int count, int[][] waitsFor, Action<int> run)
    {
        if (count <= 0)
        {
            return;
        }

        new Execution(count, waitsFor, run, _maxDegreeOfParallelism).RunAndWait();
    }

    /// <summary>
    ///     One call of <see cref="Run"/>, which counts how many indices every index still waits for.
    /// </summary>
    private sealed class Execution
    {
        private readonly Action<int> _run;
        private readonly Action<int> _runAndContinue;
        private readonly int[] _missing;
        private readonly int[] _roots;
        private readonly int[][] _dependents;
        private readonly SemaphoreSlim? _slots;
        private readonly List<Exception> _failures = new();
        private readonly object _lock = new();
        private int _unfinished;

        /// <summary>
        ///     Creates the execution of <paramref name="count"/> indices.
        /// </summary>
        /// <param name="count">The amount of indices.</param>
        /// <param name="waitsFor">The indices every index waits for.</param>
        /// <param name="run">The method to call with each index.</param>
        /// <param name="maxDegreeOfParallelism">The maximum amount of indices that run at the same time, zero or less means no limit.</param>
        public Execution(int count, int[][] waitsFor, Action<int> run, int maxDegreeOfParallelism)
        {
            _run = run;
            _runAndContinue = RunAndContinue;
            _unfinished = count;
            _slots = maxDegreeOfParallelism > 0 ? new SemaphoreSlim(maxDegreeOfParallelism) : null;
            _missing = waitsFor.Select(earlier => earlier.Length).ToArray();
            _roots = Enumerable.Range(0, count).Where(index => waitsFor[index].Length == 0).ToArray();
            _dependents = InvertWaits(count, waitsFor);
        }

        /// <summary>
        ///     Queues every index that waits for nothing, which is decided beforehand since the counts change as soon as the first one runs, and blocks until all indices are done.
        /// </summary>
        /// <exception cref="AggregateException">If any call threw, after all calls finished.</exception>
        public void RunAndWait()
        {
            foreach (var root in _roots)
            {
                ThreadPool.QueueUserWorkItem(_runAndContinue, root, preferLocal: false);
            }

            lock (_lock)
            {
                while (_unfinished > 0)
                {
                    Monitor.Wait(_lock);
                }

                if (_failures.Count > 0)
                {
                    throw new AggregateException(_failures);
                }
            }
        }

        /// <summary>
        ///     Turns "who does an index wait for" into "who waits for an index".
        /// </summary>
        private static int[][] InvertWaits(int count, int[][] waitsFor)
        {
            var dependents = new List<int>[count];
            for (var index = 0; index < count; index++)
            {
                foreach (var earlier in waitsFor[index])
                {
                    (dependents[earlier] ??= new List<int>()).Add(index);
                }
            }

            return dependents.Select(list => list?.ToArray() ?? Array.Empty<int>()).ToArray();
        }

        /// <summary>
        ///     Calls the method with an index, then queues the indices that only waited for this one and counts the index as done.
        ///     An exception is kept, the index counts as done anyway so that nothing waits for it forever.
        /// </summary>
        private void RunAndContinue(int index)
        {
            _slots?.Wait();
            try
            {
                _run(index);
            }
            catch (Exception exception)
            {
                lock (_lock)
                {
                    _failures.Add(exception);
                }
            }
            finally
            {
                _slots?.Release();
            }

            foreach (var dependent in _dependents[index])
            {
                if (Interlocked.Decrement(ref _missing[dependent]) == 0)
                {
                    ThreadPool.QueueUserWorkItem(_runAndContinue, dependent, preferLocal: false);
                }
            }

            lock (_lock)
            {
                if (--_unfinished == 0)
                {
                    Monitor.PulseAll(_lock);
                }
            }
        }
    }
}
