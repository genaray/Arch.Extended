using Arch.Extended.Inspector.Systems;
using Arch.Extended.Inspector.Web;
using Arch.Extended.Sample.Simulation;
using Arch.System;

namespace Arch.Extended.Sample.Monitoring;

/// <summary>
///     The <see cref="InspectorHost"/> class
///     runs the Arch inspector for the simulation: a dashboard in the browser that shows the world, its archetypes, the systems and how long they take, and the threads they run on.
/// </summary>
/// <remarks>
///     <para>
///         The <see cref="InspectorSession{T}"/> watches the world and the systems of a group, the <see cref="InspectorServer"/> serves what it sees. The session looks at the world and the systems
///         in <see cref="Tick"/>, which has to be called while no system runs, because it reads the world.
///     </para>
///     <para>
///         A session belongs to a world. When the simulation continues in another world, for example a loaded one, the host is attached again.
///         The sample runs fine without the inspector, for example if its port is taken.
///     </para>
/// </remarks>
public sealed class InspectorHost : IDisposable
{
    private InspectorSession<FrameInput>? _session;
    private InspectorServer? _server;

    /// <summary>
    ///     The address of the dashboard, <see langword="null"/> if the inspector is not running.
    /// </summary>
    public string? Url => _server?.Url;

    /// <summary>
    ///     Starts the inspector for a simulation, or restarts it if it already runs for another world.
    /// </summary>
    /// <param name="simulation">The simulation to watch.</param>
    public void Attach(ParticleSimulation simulation)
    {
        Stop();

        _session = new InspectorSession<FrameInput>(
            simulation.World,
            new Group<FrameInput>[] { simulation.Systems },
            new InspectorSessionOptions { Scheduler = simulation.JobScheduler });

        try
        {
            _server = new InspectorServer(_session);
            _server.Start();
        }
        catch (IOException exception)
        {
            Console.WriteLine($"The inspector could not start: {exception.Message}");
            _server?.Dispose();
            _server = null;
        }
    }

    /// <summary>
    ///     Lets the inspector look at the world and the systems. Call it once per frame, while no system runs.
    /// </summary>
    public void Tick()
    {
        _session?.Tick();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Stop();
    }

    private void Stop()
    {
        _server?.Dispose();
        _session?.Dispose();
        _server = null;
        _session = null;
    }
}
