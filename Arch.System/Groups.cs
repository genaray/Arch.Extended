using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace Arch.System;

/// <summary>
///     A group of <see cref="ISystem{T}"/>'s to organize them.
///     They will run in order, unless an ordering was stated using <see cref="Order{TSystem}"/> or the <see cref="UpdateAfterAttribute"/> and <see cref="UpdateBeforeAttribute"/>.
/// </summary>
/// <remarks>
///     <para>
///         <b>Flow.</b> <see cref="Initialize"/> resolves the order and initializes every system. Each phase method, for example <see cref="Update"/>, calls <see cref="Execute"/>,
///         which runs the systems one after another through <see cref="Run"/>. That is the only place that checks <see cref="IToggleableSystem"/>, reports to the <see cref="Observer"/>
///         and calls the method of the phase. <see cref="Add(ISystem{T})"/> and <see cref="Remove"/> change the list and tell <see cref="OnSystemsChanged"/>.
///     </para>
///     <para>
///         <b>Ordering.</b> Systems run in the order they were added in. Orderings stated with <see cref="Order{TSystem}"/> or the attributes only move systems where they have to,
///         everything else keeps its place, so the result is deterministic. The order is resolved when the group is initialized and again whenever systems or orderings are
///         added afterwards. A contradicting order throws an <see cref="InvalidOperationException"/> when it is resolved, which a group that was initialized never does while updating.
///         Orderings only apply to the systems of this group, not to the systems of nested groups.
///     </para>
///     <para>
///         <b>Phases.</b> One <see cref="Update"/> of the group runs the phase of all its systems before the next phase starts, so every system finished
///         <see cref="ISystem{T}.BeforeUpdate"/> before the first one runs <see cref="ISystem{T}.Update"/>. Systems which are disabled, see <see cref="IToggleableSystem"/>, are skipped.
///     </para>
///     <para>
///         <b>Threading.</b> A <see cref="Group{T}"/> is not thread-safe. Add, remove, initialize, update and dispose it from one thread, and do not do any of that from inside a system of
///         the group while it runs, except for adding systems in <see cref="ISystem{T}.Initialize"/>. This base class runs all systems on the calling thread,
///         <see cref="ParallelGroup{T}"/> is the one that uses others.
///     </para>
///     <para>
///         <b>Allocations.</b> Updating a group does not allocate, with or without an <see cref="Observer"/>. Everything that needs a type check or reflection, like finding the
///         <see cref="IToggleableSystem"/> of a system or reading ordering attributes, happens once when a system is added or the order is resolved.
///         Adding, removing, ordering, searching with <see cref="Find{G}()"/> and enumerating the group do allocate.
///     </para>
///     <para>
///         <b>Derived groups</b> decide how a phase runs by overriding <see cref="Execute"/>, and react to changes of the systems with <see cref="OnSystemsChanged"/>.
///     </para>
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public class Group<T> : ISystem<T>, IToggleableSystem, IEnumerable<ISystem<T>>
{
    /// <summary>
    ///     All <see cref="SystemEntry{T}"/>'s in this group, in the order they run.
    /// </summary>
    private readonly List<SystemEntry<T>> _entries = new();

    /// <summary>
    ///     The orderings which were stated explicitly, attributes on the systems come on top of it.
    /// </summary>
    private readonly List<OrderConstraint> _constraints = new();

    /// <summary>
    ///     If <see cref="Initialize"/> already ran, systems added afterwards are initialized right away.
    /// </summary>
    private bool _initialized;

    /// <summary>
    ///     Creates an instance with an array of <see cref="ISystem{T}"/>'s that will belong to this group.
    /// </summary>
    /// <param name="name">A unique name to identify this group</param>
    /// <param name="systems">An <see cref="ISystem{T}"/> array.</param>
    public Group(string name, params ISystem<T>[] systems)
        : this(name, (IEnumerable<ISystem<T>>)systems)
    {
    }

    /// <summary>
    ///     Creates an instance with an <see cref="IEnumerable{T}"/> of <see cref="ISystem{T}"/>'s that will belong to this group.
    /// </summary>
    /// <param name="name">A unique name to identify this group</param>
    /// <param name="systems">An <see cref="IEnumerable{T}"/> of <see cref="ISystem{T}"/>.</param>
    public Group(string name, IEnumerable<ISystem<T>> systems)
    {
        Name = name;

#if NET5_0_OR_GREATER
        // If possible expand the list before adding all the systems
        if (systems.TryGetNonEnumeratedCount(out var count))
        {
            _entries.Capacity = count;
        }
#endif

        foreach (var system in systems)
        {
            Add(system);
        }
    }

    /// <summary>
    ///     A unique name to identify this group.
    /// </summary>
    public string Name { get; }

    /// <summary>
    ///     The amount of systems directly inside this group.
    /// </summary>
    public int Count => _entries.Count;

    /// <summary>
    ///     If the group, and with it all its systems, takes part in the update.
    ///     <see cref="Initialize"/> and <see cref="Dispose"/> always run.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Is told how long each system of this group took, <see langword="null"/> disables the measurement completely.
    ///     Nested groups need their own observer.
    /// </summary>
    public ISystemObserver<T>? Observer { get; set; }

    /// <summary>
    ///     The systems of this group, in the order they run.
    /// </summary>
    internal IReadOnlyList<SystemEntry<T>> Entries => _entries;

    #region Lifecycle

    /// <summary>
    ///     Resolves the order of the systems and initializes all of them.
    /// </summary>
    public void Initialize()
    {
        ResolveOrder();

        // Index based, a system might add another one while it is initialized.
        for (var index = 0; index < _entries.Count; index++)
        {
            _entries[index].System.Initialize();
        }

        _initialized = true;
    }

    /// <summary>
    ///     Runs <see cref="ISystem{T}.BeforeUpdate"/> on each <see cref="ISystem{T}"/> of this <see cref="Group{T}"/>.
    /// </summary>
    /// <param name="t">An instance passed to each <see cref="ISystem{T}.BeforeUpdate"/> method.</param>
    public void BeforeUpdate(in T t)
    {
        if (Enabled)
        {
            Execute(SystemPhase.BeforeUpdate, in t);
        }
    }

    /// <summary>
    ///     Runs <see cref="ISystem{T}.Update"/> on each <see cref="ISystem{T}"/> of this <see cref="Group{T}"/>.
    /// </summary>
    /// <param name="t">An instance passed to each <see cref="ISystem{T}.Update"/> method.</param>
    public void Update(in T t)
    {
        if (Enabled)
        {
            Execute(SystemPhase.Update, in t);
        }
    }

    /// <summary>
    ///     Runs <see cref="ISystem{T}.AfterUpdate"/> on each <see cref="ISystem{T}"/> of this <see cref="Group{T}"/>.
    /// </summary>
    /// <param name="t">An instance passed to each <see cref="ISystem{T}.AfterUpdate"/> method.</param>
    public void AfterUpdate(in T t)
    {
        if (Enabled)
        {
            Execute(SystemPhase.AfterUpdate, in t);
        }
    }

    /// <summary>
    ///     Disposes this <see cref="Group{T}"/> and all <see cref="ISystem{T}"/>'s within.
    ///     Every system is disposed, even if another one throws. The exceptions are thrown together afterwards.
    /// </summary>
    /// <remarks>
    ///     Overrides should call <c>base.Dispose()</c> and release shared resources in a <c>finally</c> block
    ///     so they remain available to the systems during disposal, even if a system throws.
    /// </remarks>
    /// <exception cref="AggregateException">If one or more systems threw while being disposed.</exception>
    public virtual void Dispose()
    {
        List<Exception>? errors = null;
        foreach (var entry in _entries)
        {
            try
            {
                entry.System.Dispose();
            }
            catch (Exception exception)
            {
                (errors ??= new List<Exception>()).Add(exception);
            }
        }

        _initialized = false;
        if (errors is not null)
        {
            throw new AggregateException($"Disposing group '{Name}' failed.", errors);
        }
    }

    #endregion

    #region Running a phase

    /// <summary>
    ///     Runs one phase of all systems. The default runs them one after another, derived groups can run them differently.
    ///     Called from <see cref="BeforeUpdate"/>, <see cref="Update"/> and <see cref="AfterUpdate"/> only if the group is enabled.
    /// </summary>
    /// <param name="phase">The <see cref="SystemPhase"/> to run.</param>
    /// <param name="t">The instance passed to the systems.</param>
    protected virtual void Execute(SystemPhase phase, in T t)
    {
        ExecuteSequentially(phase, in t);
    }

    /// <summary>
    ///     Runs one phase of all enabled systems on the calling thread, in order.
    /// </summary>
    /// <param name="phase">The <see cref="SystemPhase"/> to run.</param>
    /// <param name="t">The instance passed to the systems.</param>
    protected void ExecuteSequentially(SystemPhase phase, in T t)
    {
        for (var index = 0; index < _entries.Count; index++)
        {
            Run(_entries[index], phase, in t);
        }
    }

    /// <summary>
    ///     Called whenever systems were added, removed or reordered, or an ordering was stated. Derived groups use it to throw away what they derived from the systems.
    /// </summary>
    protected virtual void OnSystemsChanged()
    {
    }

    /// <summary>
    ///     Runs one phase of a single system, if it is enabled, and reports it to the <see cref="Observer"/>.
    ///     Without an observer nothing is measured, so that path stays as short as possible.
    ///     A <see cref="Stopwatch"/> timestamp is a plain number, so measuring does not allocate.
    /// </summary>
    /// <param name="entry">The <see cref="SystemEntry{T}"/> to run.</param>
    /// <param name="phase">The <see cref="SystemPhase"/> to run.</param>
    /// <param name="t">The instance passed to the system.</param>
    internal void Run(SystemEntry<T> entry, SystemPhase phase, in T t)
    {
        if (!entry.IsEnabled)
        {
            return;
        }

        var observer = Observer;
        if (observer is null)
        {
            Invoke(entry.System, phase, in t);
            return;
        }

        observer.OnSystemExecuting(entry.System, phase);
        var start = Stopwatch.GetTimestamp();
        Invoke(entry.System, phase, in t);
        var ticks = (Stopwatch.GetTimestamp() - start) * TimeSpan.TicksPerSecond / Stopwatch.Frequency;
        observer.OnSystemExecuted(entry.System, phase, TimeSpan.FromTicks(ticks));
    }

    /// <summary>
    ///     Calls the method of the phase on the system.
    /// </summary>
    private static void Invoke(ISystem<T> system, SystemPhase phase, in T t)
    {
        switch (phase)
        {
            case SystemPhase.BeforeUpdate:
                system.BeforeUpdate(in t);
                break;
            case SystemPhase.Update:
                system.Update(in t);
                break;
            case SystemPhase.AfterUpdate:
                system.AfterUpdate(in t);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(phase), phase, null);
        }
    }

    #endregion

    #region Ordering

    /// <summary>
    ///     Starts stating in which order a system runs relative to the other systems of this group.
    ///     The order is resolved by <see cref="Initialize"/>, a cycle throws an <see cref="InvalidOperationException"/> there.
    /// </summary>
    /// <typeparam name="TSystem">The type of the system to order.</typeparam>
    /// <returns>A <see cref="SystemOrdering{T}"/> to state the order with.</returns>
    public SystemOrdering<T> Order<TSystem>() where TSystem : ISystem<T>
    {
        return Order(typeof(TSystem));
    }

    /// <summary>
    ///     Starts stating in which order a system runs relative to the other systems of this group.
    ///     The order is resolved by <see cref="Initialize"/>, a cycle throws an <see cref="InvalidOperationException"/> there.
    /// </summary>
    /// <param name="systemType">The type of the system to order.</param>
    /// <returns>A <see cref="SystemOrdering{T}"/> to state the order with.</returns>
    public SystemOrdering<T> Order(Type systemType)
    {
        return new SystemOrdering<T>(this, systemType);
    }

    /// <summary>
    ///     Adds an <see cref="OrderConstraint"/>, resolved immediately if the group is initialized already.
    /// </summary>
    /// <param name="constraint">The <see cref="OrderConstraint"/>.</param>
    internal void AddConstraint(OrderConstraint constraint)
    {
        _constraints.Add(constraint);
        if (_initialized)
        {
            ResolveOrder();
        }

        OnSystemsChanged();
    }

    /// <summary>
    ///     Brings the systems into the order that satisfies all constraints, the order of systems without constraints stays as it was.
    /// </summary>
    internal void ResolveOrder()
    {
        if (_entries.Count < 2)
        {
            return;
        }

        var types = GetSystemTypes();
        var constraints = GetConstraints(types);
        if (constraints.Count == 0)
        {
            return;
        }

        var order = SystemSorter.Sort(Name, types, constraints);
        var sorted = new SystemEntry<T>[order.Length];
        for (var position = 0; position < order.Length; position++)
        {
            sorted[position] = _entries[order[position]];
        }

        _entries.Clear();
        _entries.AddRange(sorted);
        OnSystemsChanged();
    }

    /// <summary>
    ///     Collects all orderings that apply to the systems of this group, the stated ones and the ones from attributes on the systems.
    /// </summary>
    /// <param name="systemTypes">The types of the systems, in the order they run in.</param>
    /// <returns>The <see cref="OrderConstraint"/>s.</returns>
    internal List<OrderConstraint> GetConstraints(IReadOnlyList<Type> systemTypes)
    {
        var constraints = new List<OrderConstraint>(_constraints);
        var visited = new HashSet<Type>();
        foreach (var type in systemTypes)
        {
            if (visited.Add(type))
            {
                SystemSorter.AppendAttributeConstraints(type, constraints);
            }
        }

        return constraints;
    }

    /// <summary>
    ///     The types of the systems, in the order they run in.
    /// </summary>
    /// <returns>A new array.</returns>
    internal Type[] GetSystemTypes()
    {
        return _entries.Select(entry => entry.System.GetType()).ToArray();
    }

    #endregion

    #region Adding, removing and finding systems

    /// <summary>
    ///     Adds several new <see cref="ISystem{T}"/>'s to this group.
    /// </summary>
    /// <param name="systems">An <see cref="ISystem{T}"/> array.</param>
    /// <returns>The same <see cref="Group{T}"/>.</returns>
    public Group<T> Add(params ISystem<T>[] systems)
    {
        _entries.Capacity = Math.Max(_entries.Capacity, _entries.Count + systems.Length);

        foreach (var system in systems)
        {
            Add(system);
        }

        return this;
    }

    /// <summary>
    ///     Adds a single <see cref="ISystem{T}"/> to this group by its generic.
    ///     It is created with its parameterless constructor and initialized like any other system, see <see cref="Add(ISystem{T})"/>.
    /// </summary>
    /// <typeparam name="G">Its generic type.</typeparam>
    /// <returns>The same <see cref="Group{T}"/>.</returns>
    public Group<T> Add<G>() where G : ISystem<T>, new()
    {
        return Add(new G());
    }

    /// <summary>
    ///     Adds a single <see cref="ISystem{T}"/> to this group.
    ///     If the group was initialized already, the order is resolved again and the system is initialized right away.
    /// </summary>
    /// <param name="system">The <see cref="ISystem{T}"/> to add.</param>
    /// <returns>The same <see cref="Group{T}"/>.</returns>
    public Group<T> Add(ISystem<T> system)
    {
        _entries.Add(new SystemEntry<T>(system));
        OnSystemsChanged();

        if (!_initialized)
        {
            return this;
        }

        ResolveOrder();
        system.Initialize();
        return this;
    }

    /// <summary>
    ///     Removes a single <see cref="ISystem{T}"/> from this group, it is neither disposed nor searched for in nested groups.
    /// </summary>
    /// <param name="system">The <see cref="ISystem{T}"/> to remove.</param>
    /// <returns>True if the system was part of this group, otherwise false.</returns>
    public bool Remove(ISystem<T> system)
    {
        var index = _entries.FindIndex(entry => ReferenceEquals(entry.System, system));
        if (index < 0)
        {
            return false;
        }

        _entries.RemoveAt(index);
        OnSystemsChanged();
        return true;
    }

    /// <summary>
    ///     Return the first <typeparamref name="G"/> which was found in the hierachy.
    /// </summary>
    /// <typeparam name="G">The Type.</typeparam>
    /// <returns>The system, or <see langword="default"/> if there is none.</returns>
    public G? Get<G>() where G : ISystem<T>
    {
        foreach (var entry in _entries)
        {
            if (entry.System is G system)
            {
                return system;
            }

            if (entry.System is not Group<T> nested)
            {
                continue;
            }

            var found = nested.Get<G>();
            if (found is not null)
            {
                return found;
            }
        }

        return default;
    }

    /// <summary>
    ///     Finds all <see cref="ISystem{T}"/>s which can be cast into the given type.
    /// </summary>
    /// <typeparam name="G">The Type.</typeparam>
    /// <returns>The found systems.</returns>
    public IEnumerable<G> Find<G>() where G : ISystem<T>
    {
        var results = new List<G>();
        Find(results);
        return results;
    }

    /// <summary>
    ///     Finds all <see cref="ISystem{T}"/>s which can be cast into the given type and adds them to a list.
    ///     Reusing the list does not allocate.
    /// </summary>
    /// <param name="results">The list the found systems are added to.</param>
    /// <typeparam name="G">The Type.</typeparam>
    public void Find<G>(List<G> results) where G : ISystem<T>
    {
        foreach (var entry in _entries)
        {
            if (entry.System is G system)
            {
                results.Add(system);
            }

            if (entry.System is Group<T> nested)
            {
                nested.Find(results);
            }
        }
    }

    #endregion

    /// <summary>
    ///     Converts this <see cref="Group{T}"/> to a human readable string.
    /// </summary>
    /// <returns>The string.</returns>
    public override string ToString()
    {
        var systems = new StringBuilder();
        foreach (var entry in _entries)
        {
            systems.Append(entry.System.GetType().Name).Append(',');
        }

        // Cut last `,`
        if (_entries.Count > 0)
        {
            systems.Length--;
        }

        return $"Group = {{ {nameof(Name)} = {Name}, Systems = {{ {systems} }} }} ";
    }

    /// <inheritdoc/>
    public IEnumerator<ISystem<T>> GetEnumerator()
    {
        foreach (var entry in _entries)
        {
            yield return entry.System;
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

/// <summary>
///     A <see cref="Group{T}"/> that runs its systems in fixed time steps, independent of how often it is updated.
/// </summary>
/// <remarks>
///     Every <see cref="Group{T}.Update"/> adds the elapsed time to an accumulator and runs the whole group once for each full step in it.
///     <see cref="ISystem{T}.BeforeUpdate"/> and <see cref="ISystem{T}.AfterUpdate"/> of the group itself do nothing,
///     the systems inside run all three phases for every step. The systems always receive the same step data.
///     If a frame takes longer than <c>maxStepsPerUpdate</c> steps, the remaining time is dropped to prevent the update from falling further and further behind.
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public sealed class FixedStepGroup<T> : Group<T>
{
    private readonly float _step;
    private readonly int _maxStepsPerUpdate;
    private readonly Func<T, float> _getElapsed;
    private readonly T _stepData;

    private float _accumulator;

    /// <summary>
    ///     Creates an instance with an array of <see cref="ISystem{T}"/>'s that will belong to this group.
    /// </summary>
    /// <param name="name">A unique name to identify this group</param>
    /// <param name="step">The length of one step, in the same unit <paramref name="getElapsed"/> returns.</param>
    /// <param name="getElapsed">Returns how much time passed since the last update from the data the group is updated with.</param>
    /// <param name="stepData">The data every system receives for each step, for example a delta time that equals <paramref name="step"/>.</param>
    /// <param name="maxStepsPerUpdate">The maximum amount of steps that run in one update.</param>
    /// <param name="systems">The systems to run.</param>
    public FixedStepGroup(string name, float step, Func<T, float> getElapsed, T stepData, int maxStepsPerUpdate = 5, params ISystem<T>[] systems)
        : base(name, systems)
    {
        if (step <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, "The step must be greater than zero.");
        }

        _step = step;
        _getElapsed = getElapsed;
        _stepData = stepData;
        _maxStepsPerUpdate = Math.Max(1, maxStepsPerUpdate);
    }

    /// <summary>
    ///     How far the time progressed towards the next step, from zero (exclusive) to one. Useful to interpolate what is rendered between two steps.
    /// </summary>
    public float Alpha => _accumulator / _step;

    /// <inheritdoc />
    protected override void Execute(SystemPhase phase, in T t)
    {
        if (phase != SystemPhase.Update)
        {
            return;
        }

        _accumulator += _getElapsed(t);

        var steps = 0;
        while (_accumulator >= _step && steps < _maxStepsPerUpdate)
        {
            ExecuteSequentially(SystemPhase.BeforeUpdate, in _stepData);
            ExecuteSequentially(SystemPhase.Update, in _stepData);
            ExecuteSequentially(SystemPhase.AfterUpdate, in _stepData);

            _accumulator -= _step;
            steps++;
        }

        if (_accumulator >= _step)
        {
            _accumulator %= _step;
        }
    }
}

/// <summary>
///     The <see cref="SystemEntry{T}"/> class
///     represents an <see cref="ISystem{T}"/> inside a <see cref="Group{T}"/> together with what the group has to know about it.
///     Whatever needs a type check is resolved once when the system is added, instead of on every update.
/// </summary>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
internal sealed class SystemEntry<T>
{
    private readonly IToggleableSystem? _toggleable;

    /// <summary>
    ///     Creates a new <see cref="SystemEntry{T}"/>.
    /// </summary>
    /// <param name="system">The <see cref="ISystem{T}"/>.</param>
    public SystemEntry(ISystem<T> system)
    {
        System = system;
        _toggleable = system as IToggleableSystem;
        CommandRecorder = system as ICommandRecordingSystem;
    }

    /// <summary>
    ///     The system as a recorder of commands, <see langword="null"/> if it does not record any.
    /// </summary>
    public ICommandRecordingSystem? CommandRecorder { get; }

    /// <summary>
    ///     The <see cref="ISystem{T}"/>.
    /// </summary>
    public ISystem<T> System { get; }

    /// <summary>
    ///     If the system takes part in the update right now.
    /// </summary>
    public bool IsEnabled
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _toggleable is null || _toggleable.Enabled;
    }

    /// <summary>
    ///     Describes what the system touches, a system which does not say is treated as touching everything.
    /// </summary>
    /// <returns>The <see cref="ComponentAccess"/> of the system.</returns>
    public ComponentAccess DescribeAccess()
    {
        if (System is not IParallelSystem parallelSystem)
        {
            return ComponentAccess.CreateExclusive();
        }

        var access = new ComponentAccess();
        parallelSystem.DescribeAccess(access);
        return access;
    }

    /// <summary>
    ///     Lets the system resolve everything it would otherwise create lazily on its first run.
    /// </summary>
    public void PrepareQueries()
    {
        (System as IParallelSystem)?.PrepareQueries();
    }
}
