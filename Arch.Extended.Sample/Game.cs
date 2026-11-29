using Arch.Bus;
using Arch.Core;
using Arch.Extended.Inspector.Systems;
using Arch.Extended.Inspector.Web;
using Arch.Persistence;
using Arch.System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Schedulers;

namespace Arch.Extended;

/// <summary>
///     The <see cref="Game"/> which represents the game and implements all the important monogame features.
/// </summary>
/// <remarks>
///     Keys: I/O give and take the velocity of all entities, K spawns entities that destroy themselves, L destroys random ones,
///     P pauses the movement, D toggles the debug output, Delete stops all entities through the eventbus and Escape exits.
///     The inspector, a dashboard for the world, the systems and the threads they run on, is served at http://localhost:5180 while the game runs.
/// </remarks>
public class Game : Microsoft.Xna.Framework.Game
{
    private const int InitialEntityCount = 10;
    private const int MaximumSpawnAmount = 500;
    private static readonly TimeSpan ProfileInterval = TimeSpan.FromSeconds(1);

    private readonly GraphicsDeviceManager _graphics;
    private readonly FrameProfiler _profiler = new();
    private readonly Random _random = new();

    private SpriteBatch _spriteBatch = null!;
    private Texture2D _texture = null!;
    private KeyboardState _previousKeyboard;
    private TimeSpan _lastProfile;

    // The world, the scheduler its parallel work runs on and what creates entities in it
    private World _world = null!;
    private JobScheduler _jobScheduler = null!;
    private EntitySpawner _spawner = null!;

    // Systems that process entities, grouped by when they run
    private ParallelGroup<GameTime> _updateSystems = null!;
    private Group<GameTime> _drawSystems = null!;
    private MovementSystem _movementSystem = null!;
    private DebugSystem _debugSystem = null!;

    // The inspector watches the world and the systems, its server shows what it sees in the browser
    private InspectorSession<GameTime>? _inspector;
    private InspectorServer? _inspectorServer;

    /// <summary>
    ///     Creates a new <see cref="Game"/> instance.
    /// </summary>
    public Game()
    {
        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
    }

    /// <inheritdoc />
    protected override void Initialize()
    {
        _texture = TextureExtensions.CreateSquareTexture(GraphicsDevice, 10);
        base.Initialize();
    }

    /// <inheritdoc />
    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
    }

    /// <inheritdoc />
    protected override void BeginRun()
    {
        base.BeginRun();

        // Parallel groups and parallel queries run on the shared job scheduler.
        _jobScheduler = new JobScheduler();
        World.SharedJobScheduler = _jobScheduler;

        _world = World.Create();
        _spawner = new EntitySpawner(_world, _texture, GraphicsDevice.Viewport.Bounds, _random);
        _spawner.SpawnPermanent(InitialEntityCount);

        RoundTripThroughSerializer();
        CreateSystems();
    }

    /// <summary>
    ///     Serializes the world and deserializes it back. Just for showcasing the persistence, it is not necessary.
    /// </summary>
    private void RoundTripThroughSerializer()
    {
        var serializer = new ArchBinarySerializer(new SpriteSerializer { GraphicsDevice = GraphicsDevice });
        var restoredWorld = serializer.Deserialize(serializer.Serialize(_world));

        World.Destroy(_world);
        _world = restoredWorld;
        _spawner = new EntitySpawner(_world, _texture, GraphicsDevice.Viewport.Bounds, _random);
    }

    private void CreateSystems()
    {
        _movementSystem = new MovementSystem(_world, GraphicsDevice.Viewport.Bounds);
        _debugSystem = new DebugSystem(_world);

        // Systems that do not touch the same components run at the same time. The debug system does not say what it touches, it runs alone.
        // The group is told how long each system took by the profiler.
        _updateSystems = new ParallelGroup<GameTime>(
            "Update",
            _movementSystem,
            new ColorSystem(_world),
            new LifetimeSystem(_world),
            _debugSystem)
        {
            Observer = _profiler
        };
        _updateSystems.Initialize();
        Console.WriteLine(_updateSystems.DescribeStages());

        // The draw system must be its own group, since monogame differentiates between update and draw.
        _drawSystems = new Group<GameTime>("Draw", new DrawSystem(_world, _spriteBatch));
        _drawSystems.Initialize();

        StartInspector();
    }

    /// <summary>
    ///     Starts the inspector, which profiles both groups and serves its dashboard. The game runs fine without it, if its port is taken.
    /// </summary>
    private void StartInspector()
    {
        _inspector = new InspectorSession<GameTime>(
            _world,
            new[] { _updateSystems, _drawSystems },
            new InspectorSessionOptions { Scheduler = _jobScheduler });

        try
        {
            _inspectorServer = new InspectorServer(_inspector);
            _inspectorServer.Start();
            Console.WriteLine($"Inspector is running at {_inspectorServer.Url}");
        }
        catch (IOException exception)
        {
            Console.WriteLine($"The inspector could not start: {exception.Message}");
        }
    }

    /// <inheritdoc />
    protected override void Update(GameTime gameTime)
    {
        var keyboard = Keyboard.GetState();
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || keyboard.IsKeyDown(Keys.Escape))
        {
            Exit();
        }

        // Forward the keyboard state as an event to everyone who is interested in it, through the eventbus.
        var keyboardEvent = (_world, keyboard);
        EventBus.Send(ref keyboardEvent);

        HandleInput(keyboard);
        RunPhases(_updateSystems, gameTime);
        ShowProfile(gameTime);

        // No system runs right now, so the inspector may look at the world and the systems.
        _inspector?.Tick();

        _previousKeyboard = keyboard;
        base.Update(gameTime);
    }

    /// <inheritdoc />
    protected override void Draw(GameTime gameTime)
    {
        _graphics.GraphicsDevice.Clear(Color.CornflowerBlue);
        RunPhases(_drawSystems, gameTime);
        base.Draw(gameTime);
    }

    /// <inheritdoc />
    protected override void EndRun()
    {
        base.EndRun();

        _inspectorServer?.Dispose();
        _inspector?.Dispose();
        _updateSystems.Dispose();
        _drawSystems.Dispose();
        World.Destroy(_world);
        _jobScheduler.Dispose();
    }

    /// <summary>
    ///     Changes the world and the systems depending on the pressed keys.
    /// </summary>
    private void HandleInput(KeyboardState keyboard)
    {
        if (keyboard.IsKeyDown(Keys.I))
        {
            _spawner.StartMovement();
        }

        if (keyboard.IsKeyDown(Keys.O))
        {
            _spawner.StopMovement();
        }

        if (keyboard.IsKeyDown(Keys.K))
        {
            _spawner.SpawnTemporary(_random.Next(MaximumSpawnAmount));
        }

        if (keyboard.IsKeyDown(Keys.L))
        {
            _spawner.DestroyRandom(_random.Next(MaximumSpawnAmount));
        }

        // Systems can be switched off, they are skipped until they are enabled again.
        if (WasPressed(keyboard, Keys.P))
        {
            _movementSystem.Enabled = !_movementSystem.Enabled;
        }

        if (WasPressed(keyboard, Keys.D))
        {
            _debugSystem.Enabled = !_debugSystem.Enabled;
        }
    }

    private bool WasPressed(KeyboardState keyboard, Keys key)
    {
        return keyboard.IsKeyDown(key) && _previousKeyboard.IsKeyUp(key);
    }

    /// <summary>
    ///     Shows how long each system took in the title of the window, once per interval.
    /// </summary>
    private void ShowProfile(GameTime gameTime)
    {
        if (gameTime.TotalGameTime - _lastProfile < ProfileInterval)
        {
            return;
        }

        _lastProfile = gameTime.TotalGameTime;
        Window.Title = $"{_world.Size} entities | {_profiler.CreateReport()}";
    }

    private static void RunPhases(ISystem<GameTime> systems, GameTime gameTime)
    {
        systems.BeforeUpdate(in gameTime);
        systems.Update(in gameTime);
        systems.AfterUpdate(in gameTime);
    }
}
