using System.Runtime.CompilerServices;
using System.Text;
using Arch.Buffer;
using Arch.Core;

namespace Arch.System;


/// <summary>
///     The <see cref="SystemPhase"/> enum
///     names the three methods of an <see cref="ISystem{T}"/> that run once per update.
/// </summary>
public enum SystemPhase
{
    /// <summary>
    ///     <see cref="ISystem{T}.BeforeUpdate"/>.
    /// </summary>
    BeforeUpdate = 0,

    /// <summary>
    ///     <see cref="ISystem{T}.Update"/>.
    /// </summary>
    Update = 1,

    /// <summary>
    ///     <see cref="ISystem{T}.AfterUpdate"/>.
    /// </summary>
    AfterUpdate = 2
}


/// <summary>
///     An interface providing several methods for a system.
/// </summary>
/// <remarks>
///     <para>
///         <b>How the pieces fit together.</b> A system is something that is initialized once, updated many times in three phases and disposed at the end.
///         Derive from <see cref="BaseSystem{W,T}"/> to get the usual members and let the source generator write the update from <c>[Query]</c> methods.
///         A <see cref="Group{T}"/> owns systems and runs them, in the order they were added in or as stated with <see cref="Group{T}.Order{TSystem}"/>.
///         Groups are systems themselves, so they nest. A <see cref="ParallelGroup{T}"/> runs systems at the same time if they do not touch the same components,
///         which they tell it through <see cref="IParallelSystem"/> and <see cref="ComponentAccess"/>.
///     </para>
///     <para>
///         The small interfaces next to this one are optional abilities a system may have, a <see cref="Group{T}"/> detects them once when the system is added:
///         <see cref="IToggleableSystem"/>, <see cref="IParallelSystem"/> and <see cref="ICommandRecordingSystem"/>. <see cref="ISystemObserver{T}"/> is the other way around, it is set on a group.
///     </para>
///     <para>
///         <b>Lifecycle.</b> <see cref="Initialize"/> once, then per update <see cref="BeforeUpdate"/>, <see cref="Update"/> and <see cref="AfterUpdate"/>, and finally <see cref="IDisposable.Dispose"/>.
///     </para>
/// </remarks>
/// <typeparam name="T">The type passed to each method. For example a delta time or some other data.</typeparam>
public interface ISystem<T> : IDisposable
{
    /// <summary>
    ///     Initializes a system, before its first ever run.
    /// </summary>
    void Initialize();
    
    /// <summary>
    ///     Runs before <see cref="Update"/>.
    /// </summary>
    /// <param name="t">An instance passed to it.</param>
    void BeforeUpdate(in T t);
    
    /// <summary>
    ///     Updates the system.
    /// </summary>
    /// <param name="t">An instance passed to it.</param>
    void Update(in T t);
    
    /// <summary>
    ///     Runs after <see cref="Update"/>.
    /// </summary>
    /// <param name="t">An instance passed to it.</param>
    void AfterUpdate(in T t);
}

/// <summary>
///     The <see cref="ISystemObserver{T}"/> interface
///     can be set on a <see cref="Group{T}"/> to learn how long each of its systems took, for example to feed a profiler or metrics.
/// </summary>
/// <remarks>
///     A <see cref="Group{T}"/> without an observer does not measure anything.
///     A <see cref="ParallelGroup{T}"/> calls the observer from several threads at once, so implementations must be thread-safe.
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public interface ISystemObserver<T>
{
    /// <summary>
    ///     Called right before a system runs one of its phases, on the thread that runs it. The time spent here is not part of <c>elapsed</c> of <see cref="OnSystemExecuted"/>.
    ///     It is what lets an observer measure what the phase did, for example how much memory it allocated: read the value here and again in <see cref="OnSystemExecuted"/>.
    /// </summary>
    /// <remarks>
    ///     Observers that do not need it do not have to implement it. A system that is disabled does not run, so neither of the two methods is called for it.
    /// </remarks>
    /// <param name="system">The <see cref="ISystem{T}"/> that is about to run.</param>
    /// <param name="phase">The <see cref="SystemPhase"/> that is about to run.</param>
    void OnSystemExecuting(ISystem<T> system, SystemPhase phase)
    {
    }

    /// <summary>
    ///     Called right before a <see cref="ParallelGroup{T}"/> applies the commands a system recorded during a phase, which it does right before a system that runs alone and when the phase ends.
    ///     The world changes between this and <see cref="OnCommandsPlayedBack"/>, which is what the system did, but not while it ran.
    /// </summary>
    /// <remarks>
    ///     Only systems that record commands, see <see cref="ICommandRecordingSystem"/>, are reported. Systems of a plain <see cref="Group{T}"/> and systems that run alone
    ///     in a <see cref="ParallelGroup{T}"/> apply their commands while they run.
    /// </remarks>
    /// <param name="system">The <see cref="ISystem{T}"/> whose commands are applied.</param>
    /// <param name="phase">The <see cref="SystemPhase"/> that recorded them.</param>
    void OnCommandsPlayingBack(ISystem<T> system, SystemPhase phase)
    {
    }

    /// <summary>
    ///     Called when the commands of a system were applied, see <see cref="OnCommandsPlayingBack"/>.
    /// </summary>
    /// <param name="system">The <see cref="ISystem{T}"/> whose commands were applied.</param>
    /// <param name="phase">The <see cref="SystemPhase"/> that recorded them.</param>
    void OnCommandsPlayedBack(ISystem<T> system, SystemPhase phase)
    {
    }

    /// <summary>
    ///     Called after a system finished one of its phases.
    /// </summary>
    /// <param name="system">The <see cref="ISystem{T}"/> that ran.</param>
    /// <param name="phase">The <see cref="SystemPhase"/> that ran.</param>
    /// <param name="elapsed">How long the phase took.</param>
    void OnSystemExecuted(ISystem<T> system, SystemPhase phase, TimeSpan elapsed);
}


/// <summary>
///     The <see cref="IToggleableSystem"/> interface
///     is implemented by systems that can be switched off, a <see cref="Group{T}"/> skips them while they are disabled.
/// </summary>
/// <remarks>
///     <see cref="ISystem{T}.Initialize"/> and <see cref="IDisposable.Dispose"/> are never skipped.
/// </remarks>
public interface IToggleableSystem
{
    /// <summary>
    ///     If the system takes part in the update. Systems are enabled by default.
    /// </summary>
    bool Enabled { get; set; }
}


/// <summary>
///     The <see cref="ICommandRecordingSystem"/> interface
///     is implemented by systems that record structural changes into a <c>CommandBuffer</c> while they iterate.
///     A <see cref="ParallelGroup{T}"/> uses it to apply the commands of the systems that run at the same time together, at the next point where nothing else runs:
///     right before a system that runs alone and when the phase ends, in the order the systems were added in.
/// </summary>
public interface ICommandRecordingSystem
{
    /// <summary>
    ///     If the system leaves the playback of its commands to someone else, instead of playing them back itself after each query.
    ///     Set by a <see cref="ParallelGroup{T}"/> while systems run at the same time, since the world must not change then.
    ///     A system that runs alone is not asked to defer, it is the only one that runs.
    /// </summary>
    bool DefersCommandPlayback { get; set; }

    /// <summary>
    ///     Whether commands remain after a sequential update. Assume custom recorders need playback.
    /// </summary>
    internal bool HasPendingCommands => true;

    /// <summary>
    ///     Applies all commands the system recorded and clears them. Has to be called from the main thread, while no other system runs.
    /// </summary>
    void PlaybackCommands();
}


/// <summary>
///     The <see cref="IParallelSystem"/> interface
///     is implemented by systems that tell a <see cref="ParallelGroup{T}"/> what they touch, which allows it to run non-conflicting systems at the same time.
/// </summary>
/// <remarks>
///     Systems that do not implement it are never run at the same time as another system.
/// </remarks>
public interface IParallelSystem
{
    /// <summary>
    ///     Describes the components this system reads and writes.
    ///     Called once when the <see cref="ParallelGroup{T}"/> plans which systems wait for which.
    /// </summary>
    /// <param name="access">The <see cref="ComponentAccess"/> to describe the system in.</param>
    void DescribeAccess(ComponentAccess access);

    /// <summary>
    ///     Resolves everything the system would otherwise create lazily, for example its cached queries.
    ///     Called on one thread before the system runs in parallel to others.
    /// </summary>
    void PrepareQueries();
}

/// <summary>
///     The <see cref="ComponentAccess"/> class
///     describes which component types a system reads and writes, used to find out which systems may run at the same time.
/// </summary>
/// <remarks>
///     Two systems conflict if one writes a component the other one reads or writes. Two systems that only read the same component do not.
///     An instance is filled by one system from one thread, while a <see cref="ParallelGroup{T}"/> plans, and only read afterwards.
/// </remarks>
public sealed class ComponentAccess
{
    private readonly HashSet<Type> _reads = new();
    private readonly HashSet<Type> _writes = new();

    /// <summary>
    ///     If the system might touch anything, for example because it changes the structure of the world.
    ///     Such a system conflicts with every other system and always runs alone on the calling thread.
    /// </summary>
    public bool IsExclusive { get; private set; }

    /// <summary>
    ///     The component types that are only read.
    /// </summary>
    public IReadOnlyCollection<Type> Reads => _reads;

    /// <summary>
    ///     The component types that are written.
    /// </summary>
    public IReadOnlyCollection<Type> Writes => _writes;

    /// <summary>
    ///     Creates a <see cref="ComponentAccess"/> which already is exclusive.
    /// </summary>
    /// <returns>The new <see cref="ComponentAccess"/>.</returns>
    public static ComponentAccess CreateExclusive()
    {
        var access = new ComponentAccess();
        access.RequireExclusive();
        return access;
    }

    /// <summary>
    ///     Marks the system as reading a component.
    /// </summary>
    /// <typeparam name="T">The component type.</typeparam>
    /// <returns>The same <see cref="ComponentAccess"/>.</returns>
    public ComponentAccess Read<T>()
    {
        return Read(typeof(T));
    }

    /// <summary>
    ///     Marks the system as reading a component.
    /// </summary>
    /// <param name="type">The component type.</param>
    /// <returns>The same <see cref="ComponentAccess"/>.</returns>
    public ComponentAccess Read(Type type)
    {
        _reads.Add(type);
        return this;
    }

    /// <summary>
    ///     Marks the system as writing a component.
    /// </summary>
    /// <typeparam name="T">The component type.</typeparam>
    /// <returns>The same <see cref="ComponentAccess"/>.</returns>
    public ComponentAccess Write<T>()
    {
        return Write(typeof(T));
    }

    /// <summary>
    ///     Marks the system as writing a component.
    /// </summary>
    /// <param name="type">The component type.</param>
    /// <returns>The same <see cref="ComponentAccess"/>.</returns>
    public ComponentAccess Write(Type type)
    {
        _writes.Add(type);
        return this;
    }

    /// <summary>
    ///     Marks the system as touching anything, so it never runs at the same time as another system.
    /// </summary>
    /// <returns>The same <see cref="ComponentAccess"/>.</returns>
    public ComponentAccess RequireExclusive()
    {
        IsExclusive = true;
        return this;
    }

    /// <summary>
    ///     Checks if two systems must not run at the same time, because one of them writes something the other one reads or writes.
    /// </summary>
    /// <param name="other">The <see cref="ComponentAccess"/> of the other system.</param>
    /// <returns>True if the systems conflict, otherwise false.</returns>
    public bool ConflictsWith(ComponentAccess other)
    {
        if (IsExclusive || other.IsExclusive)
        {
            return true;
        }

        return _writes.Overlaps(other._writes) || _writes.Overlaps(other._reads) || _reads.Overlaps(other._writes);
    }

    /// <summary>
    ///     Converts this <see cref="ComponentAccess"/> to a human readable string.
    /// </summary>
    /// <returns>The string.</returns>
    public override string ToString()
    {
        if (IsExclusive)
        {
            return "Exclusive";
        }

        var builder = new StringBuilder();
        builder.Append("Read = { ").Append(string.Join(", ", _reads.Select(type => type.Name))).Append(" }, ");
        builder.Append("Write = { ").Append(string.Join(", ", _writes.Select(type => type.Name))).Append(" }");
        return builder.ToString();
    }
}

/// <summary>
///     A basic implementation of a <see cref="ISystem{T}"/>.
/// </summary>
/// <remarks>
///     Derive from it and declare the type <c>partial</c> to let the source generator write the update from <c>[Query]</c> methods.
///     The generated code uses the members <see cref="World"/>, <see cref="CommandBuffer"/>, <see cref="DescribeAccess"/> and <see cref="PrepareQueries"/> of this class,
///     which therefore are part of what the generator and this class agree on. A system with generated queries tells a <see cref="ParallelGroup{T}"/>
///     which components it touches, a system with a hand written phase method does not and runs alone there.
/// </remarks>
/// <typeparam name="W">The world type.</typeparam>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/> interface.</typeparam>
public abstract class BaseSystem<W, T> : ISystem<T>, IToggleableSystem, IParallelSystem, ICommandRecordingSystem
{
    private CommandBuffer? _commandBuffer;

    /// <summary>
    ///     Creates an instance.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    protected BaseSystem(W world)
    {
        World = world;
    }

    /// <summary>
    ///     The world instance.
    /// </summary>
    public W World { get; private set; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <inheritdoc />
    public virtual void Initialize(){}

    /// <inheritdoc />
    public virtual void BeforeUpdate(in T t) { }

    /// <inheritdoc />
    public virtual void Update(in T t){}

    /// <inheritdoc />
    public virtual void AfterUpdate(in T t){}

    /// <inheritdoc />
    public virtual void Dispose()
    {
        _commandBuffer?.Dispose();
    }

    /// <summary>
    ///     The <see cref="CommandBuffer"/> of this system, created when it is first used.
    ///     Query methods with a <see cref="CommandBuffer"/> parameter receive it, the commands they record are played back after the query.
    /// </summary>
    public CommandBuffer CommandBuffer => _commandBuffer ??= new CommandBuffer();

    /// <inheritdoc />
    public bool DefersCommandPlayback { get; set; }

    bool ICommandRecordingSystem.HasPendingCommands => _commandBuffer is { Size: > 0 };

    /// <inheritdoc />
    public void PlaybackCommands()
    {
        if (_commandBuffer is not null && World is global::Arch.Core.World world)
        {
            _commandBuffer.Playback(world);
        }
    }

    /// <summary>
    ///     Plays back the recorded commands, unless a <see cref="ParallelGroup{T}"/> does it later, when nothing else runs.
    ///     Called by generated queries after they finished.
    /// </summary>
    protected void FlushCommands()
    {
        if (!DefersCommandPlayback)
        {
            PlaybackCommands();
        }
    }

    /// <summary>
    ///     Declares which components this system touches, so a <see cref="ParallelGroup{T}"/> knows which systems may run at the same time.
    ///     Systems with generated queries override this method, everything else is treated as touching anything and therefore runs alone.
    /// </summary>
    /// <param name="access">The <see cref="ComponentAccess"/> the system describes itself in.</param>
    public virtual void DescribeAccess(ComponentAccess access)
    {
        access.RequireExclusive();
    }

    /// <summary>
    ///     Prepares everything that is created lazily during the first run, so that systems running at the same time do not race for it.
    ///     Generated queries override this method.
    /// </summary>
    public virtual void PrepareQueries() { }
}



/// <summary>
///     A system that plays back a <see cref="CommandBuffer"/> at the point of a <see cref="Group{T}"/> it is placed at.
///     Systems record structural changes into <see cref="Buffer"/> while they iterate, this system applies them afterwards.
/// </summary>
/// <remarks>
///     It touches the whole world and therefore always runs alone, also inside a <see cref="ParallelGroup{T}"/>.
/// </remarks>
/// <typeparam name="T">The type passed to the <see cref="ISystem{T}"/>.</typeparam>
public sealed class CommandBufferSystem<T> : ISystem<T>, IParallelSystem
{
    private readonly World _world;
    private readonly SystemPhase _playbackPhase;
    private readonly bool _ownsBuffer;

    /// <summary>
    ///     Creates a <see cref="CommandBufferSystem{T}"/> with its own <see cref="CommandBuffer"/>, which is disposed together with the system.
    /// </summary>
    /// <param name="world">The <see cref="World"/> the commands are played back in.</param>
    /// <param name="playbackPhase">The <see cref="SystemPhase"/> in which the commands are played back.</param>
    /// <param name="initialCapacity">The initial capacity of the <see cref="CommandBuffer"/>.</param>
    public CommandBufferSystem(World world, SystemPhase playbackPhase = SystemPhase.Update, int initialCapacity = 128)
        : this(world, new CommandBuffer(initialCapacity), playbackPhase)
    {
        _ownsBuffer = true;
    }

    /// <summary>
    ///     Creates a <see cref="CommandBufferSystem{T}"/> for an existing <see cref="CommandBuffer"/>, which stays in the callers ownership.
    /// </summary>
    /// <param name="world">The <see cref="World"/> the commands are played back in.</param>
    /// <param name="buffer">The <see cref="CommandBuffer"/> to play back.</param>
    /// <param name="playbackPhase">The <see cref="SystemPhase"/> in which the commands are played back.</param>
    public CommandBufferSystem(World world, CommandBuffer buffer, SystemPhase playbackPhase = SystemPhase.Update)
    {
        _world = world;
        _playbackPhase = playbackPhase;
        Buffer = buffer;
    }

    /// <summary>
    ///     The <see cref="CommandBuffer"/> systems record their structural changes into.
    /// </summary>
    public CommandBuffer Buffer { get; }

    /// <inheritdoc />
    public void Initialize() { }

    /// <inheritdoc />
    public void BeforeUpdate(in T t)
    {
        PlaybackIf(SystemPhase.BeforeUpdate);
    }

    /// <inheritdoc />
    public void Update(in T t)
    {
        PlaybackIf(SystemPhase.Update);
    }

    /// <inheritdoc />
    public void AfterUpdate(in T t)
    {
        PlaybackIf(SystemPhase.AfterUpdate);
    }

    /// <inheritdoc />
    public void DescribeAccess(ComponentAccess access)
    {
        access.RequireExclusive();
    }

    /// <inheritdoc />
    public void PrepareQueries() { }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsBuffer)
        {
            Buffer.Dispose();
        }
    }

    private void PlaybackIf(SystemPhase phase)
    {
        if (phase == _playbackPhase)
        {
            Buffer.Playback(_world);
        }
    }
}

/// <summary>
///     The <see cref="QueryCache"/> class
///     remembers the <see cref="Query"/> of a generated query method, so it is looked up in the <see cref="World"/> only once.
///     Used by generated code.
/// </summary>
/// <remarks>
///     The <see cref="World"/> and its <see cref="Query"/> are stored together in one object that is replaced as a whole, so a thread never sees the query of another world.
///     Reading a cached query is safe from several threads and does not allocate. Looking it up is not synchronized, which is why <see cref="IParallelSystem.PrepareQueries"/> resolves it
///     on one thread before systems run at the same time. Sharing one cache between worlds that are used in turn makes it look the query up again on every switch.
/// </remarks>
public sealed class QueryCache
{
    private Entry? _entry;

    /// <summary>
    ///     Returns the <see cref="Query"/> of the <see cref="World"/>, looks it up if the <see cref="World"/> changed since the last call.
    /// </summary>
    /// <param name="world">The <see cref="World"/>.</param>
    /// <param name="description">The <see cref="QueryDescription"/> of the query.</param>
    /// <returns>The <see cref="Query"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Query Get(World world, in QueryDescription description)
    {
        var entry = _entry;
        return entry is not null && ReferenceEquals(entry.World, world) ? entry.Query : Create(world, in description);
    }

    /// <summary>
    ///     Looks the query up in the world and remembers it, replacing the one of an earlier world.
    /// </summary>
    private Query Create(World world, in QueryDescription description)
    {
        var query = world.Query(in description);
        _entry = new Entry(world, query);
        return query;
    }

    /// <summary>
    ///     A <see cref="Query"/> and the <see cref="World"/> it belongs to, immutable so it can be published with one write.
    /// </summary>
    private sealed class Entry
    {
        public readonly World World;
        public readonly Query Query;

        public Entry(World world, Query query)
        {
            World = world;
            Query = query;
        }
    }
}
