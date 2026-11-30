namespace Arch.System.Tests;

/// <summary>
///     A configurable system which records what happened to it, so tests can check order, data and lifecycle.
/// </summary>
internal sealed class TestSystem : ISystem<float>, IToggleableSystem, IParallelSystem
{
    private readonly List<string> _log;
    private readonly ComponentAccess _access = new();

    public TestSystem(string name, List<string>? log = null)
    {
        Name = name;
        _log = log ?? new List<string>();
    }

    public string Name { get; }

    public bool Enabled { get; set; } = true;

    public float LastData { get; private set; }

    public int PrepareCount { get; private set; }

    public Action<float>? OnUpdate { get; set; }

    public Exception? ThrowOnDispose { get; set; }

    public TestSystem Reads<T>()
    {
        _access.Read<T>();
        return this;
    }

    public TestSystem Writes<T>()
    {
        _access.Write<T>();
        return this;
    }

    public TestSystem Exclusive()
    {
        _access.RequireExclusive();
        return this;
    }

    public void Initialize() => Record("Initialize");

    public void BeforeUpdate(in float t) => Record("BeforeUpdate");

    public void Update(in float t)
    {
        LastData = t;
        Record("Update");
        OnUpdate?.Invoke(t);
    }

    public void AfterUpdate(in float t) => Record("AfterUpdate");

    public void Dispose()
    {
        Record("Dispose");
        if (ThrowOnDispose is not null)
        {
            throw ThrowOnDispose;
        }
    }

    public void DescribeAccess(ComponentAccess access)
    {
        foreach (var type in _access.Reads)
        {
            access.Read(type);
        }

        foreach (var type in _access.Writes)
        {
            access.Write(type);
        }

        if (_access.IsExclusive)
        {
            access.RequireExclusive();
        }
    }

    public void PrepareQueries() => PrepareCount++;

    private void Record(string phase)
    {
        lock (_log)
        {
            _log.Add($"{Name}.{phase}");
        }
    }
}

internal struct ComponentA { }
internal struct ComponentB { }
internal struct ComponentC { }
