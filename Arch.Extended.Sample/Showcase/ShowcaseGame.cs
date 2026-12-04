using System.Diagnostics;
using Arch.Extended.Sample.Monitoring;
using Arch.Extended.Sample.Rendering;
using Arch.Extended.Sample.Saving;
using Arch.Extended.Sample.Simulation;
using Arch.Extended.Sample.Simulation.Systems;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Arch.Extended.Sample.Showcase;

/// <summary>
///     The <see cref="ShowcaseGame"/> class
///     is the MonoGame window of the sample. It does little itself: it reads the input, runs the <see cref="ParticleSimulation"/> and draws it,
///     and connects it with the tools of Arch.Extended: the inspector, which watches it, and the save file, which stores its world.
/// </summary>
public sealed class ShowcaseGame : Game
{
    private const int WindowWidth = 1600;
    private const int WindowHeight = 900;
    private const float LongestFrameSeconds = 0.05f;

    private readonly GraphicsDeviceManager _graphics;
    private readonly Controls _controls = new();
    private readonly FrameStatistics _statistics = new();
    private readonly InspectorHost _inspector = new();
    private readonly ParticleSaveFile _saveFile = new(Path.Combine(AppContext.BaseDirectory, "particles.arch"));

    private ParticleSimulation _simulation = null!;
    private ParticleRenderer _renderer = null!;
    private Hud _hud = null!;
    private SpriteBatch _batch = null!;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ShowcaseGame"/> class.
    /// </summary>
    public ShowcaseGame()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = WindowWidth,
            PreferredBackBufferHeight = WindowHeight,
            SynchronizeWithVerticalRetrace = false
        };

        // No frame limit, so the frames per second show what the sample can really do.
        IsFixedTimeStep = false;
        IsMouseVisible = true;
        Window.Title = "Arch particle showcase";
    }

    private Rectangle Bounds => GraphicsDevice.Viewport.Bounds;

    /// <inheritdoc />
    protected override void LoadContent()
    {
        _batch = new SpriteBatch(GraphicsDevice);

        _renderer = new ParticleRenderer(GraphicsDevice, _batch);
        _hud = new Hud(GraphicsDevice);
        _simulation = new ParticleSimulation(SimulationSettings.InitialParticles, Bounds, Environment.TickCount);

        Console.WriteLine(_simulation.DescribePlan());
        AttachInspector();
    }

    /// <inheritdoc />
    protected override void Update(GameTime gameTime)
    {
        _controls.Poll();
        if (_controls.WantsToExit)
        {
            Exit();
        }

        HandleSwitches();

        var deltaSeconds = MathF.Min((float)gameTime.ElapsedGameTime.TotalSeconds, LongestFrameSeconds);
        var start = Stopwatch.GetTimestamp();
        _simulation.Update(_controls.ToFrameInput(deltaSeconds, Bounds));
        _statistics.RecordUpdate(start);

        // No system runs right now, so the inspector may look at the world and the systems.
        _inspector.Tick();

        _hud.Update(deltaSeconds, _simulation, _statistics);
        base.Update(gameTime);
    }

    /// <inheritdoc />
    protected override void Draw(GameTime gameTime)
    {
        _statistics.RecordFrame(gameTime.ElapsedGameTime.TotalSeconds);

        var start = Stopwatch.GetTimestamp();
        GraphicsDevice.Clear(new Color(8, 8, 16));
        _renderer.Draw(_simulation.World);
        _hud.Draw(_batch);
        _statistics.RecordDraw(start);

        base.Draw(gameTime);
    }

    /// <inheritdoc />
    protected override void UnloadContent()
    {
        _inspector.Dispose();
        _simulation.Dispose();
        _renderer.Dispose();
        _hud.Dispose();
        _batch.Dispose();
    }

    /// <summary>
    ///     Applies the keys that change how the sample works, as opposed to the ones that act on the particles.
    /// </summary>
    private void HandleSwitches()
    {
        if (_controls.WasPressed(Keys.D1))
        {
            _simulation.MovementMode = MovementMode.DelegateQuery;
        }

        if (_controls.WasPressed(Keys.D2))
        {
            _simulation.MovementMode = MovementMode.GeneratedQuery;
        }

        if (_controls.WasPressed(Keys.D3))
        {
            _simulation.MovementMode = MovementMode.GeneratedParallelQuery;
        }

        if (_controls.WasPressed(Keys.D4))
        {
            _simulation.MovementMode = MovementMode.SimdChunkQuery;
        }

        if (_controls.WasPressed(Keys.P))
        {
            _simulation.IsPaused = !_simulation.IsPaused;
            _hud.Notify(_simulation.IsPaused ? "MOVEMENT SYSTEM DISABLED" : "MOVEMENT SYSTEM ENABLED");
        }

        if (_controls.WasPressed(Keys.F5))
        {
            Save();
        }

        if (_controls.WasPressed(Keys.F9))
        {
            Load();
        }

        if (_controls.WasPressed(Keys.R))
        {
            _simulation.Reset(SimulationSettings.InitialParticles, Bounds);
        }

        if (_controls.WasPressed(Keys.H))
        {
            _hud.IsVisible = !_hud.IsVisible;
        }
    }

    /// <summary>
    ///     Saves the world to the file.
    /// </summary>
    private void Save()
    {
        var result = _saveFile.Save(_simulation.World);
        _hud.Notify($"SAVED {result.Entities} PARTICLES, {result.Bytes / 1024} KB, {result.Milliseconds:0} MS");
    }

    /// <summary>
    ///     Loads the world from the file and continues the simulation in it. The inspector watches the new world from then on.
    /// </summary>
    private void Load()
    {
        if (!_saveFile.Exists)
        {
            _hud.Notify("NOTHING SAVED YET, PRESS F5");
            return;
        }

        _simulation.ReplaceWorld(_saveFile.Load(out var result));
        AttachInspector();
        _hud.Notify($"LOADED {result.Entities} PARTICLES, {result.Bytes / 1024} KB, {result.Milliseconds:0} MS");
    }

    private void AttachInspector()
    {
        _inspector.Attach(_simulation);
        _hud.InspectorUrl = _inspector.Url;
    }
}
