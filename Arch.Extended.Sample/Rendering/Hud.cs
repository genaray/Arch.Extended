using Arch.Extended.Sample.Simulation;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Arch.Extended.Sample.Rendering;

/// <summary>
///     The <see cref="Hud"/> class
///     shows how the simulation performs and what the user can do. The text is drawn into a texture that is only updated a few times per second.
/// </summary>
/// <remarks>
///     Besides the numbers it shows the address of the inspector, and a message for a few seconds after something happened, for example that the world was saved.
/// </remarks>
public sealed class Hud : IDisposable
{
    private const int TextScale = 2;
    private const float RefreshSeconds = 0.25f;

    private static readonly Color Background = new(0, 0, 0, 170);
    private static readonly Color Title = new(255, 200, 90);
    private static readonly Color Heading = new(120, 170, 255);
    private static readonly Color Text = new(235, 235, 235);
    private static readonly Color Dim = new(150, 150, 160);

    private static readonly string[] Controls =
    {
        "LEFT MOUSE   ATTRACT",
        "RIGHT MOUSE  REPEL",
        "SPACE        EMIT A BURST",
        "F / G        FREEZE / THAW",
        "UP / DOWN    +/- 50000 PARTICLES",
        "1 2 3 4      MOVEMENT MODE",
        "P            PAUSE THE MOVEMENT SYSTEM",
        "F5 / F9      SAVE / LOAD THE WORLD",
        "R            RESET   H  HIDE THIS",
    };

    private const float MessageSeconds = 4f;

    private const int GraphFrames = 240;
    private const int GraphHeight = 60;
    private const int GraphScale = 2;

    private readonly GraphicsDevice _device;
    private readonly FrameTimeGraph _graph = new(GraphFrames, GraphHeight);
    private readonly Texture2D _graphTexture;
    private Texture2D? _texture;
    private float _secondsSinceRefresh = RefreshSeconds;
    private string _message = string.Empty;
    private float _messageSecondsLeft;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Hud"/> class.
    /// </summary>
    /// <param name="device">The <see cref="GraphicsDevice"/> the texture is created on.</param>
    public Hud(GraphicsDevice device)
    {
        _device = device;
        _graphTexture = new Texture2D(device, GraphFrames, GraphHeight);
    }

    /// <summary>
    ///     If the display is shown.
    /// </summary>
    public bool IsVisible { get; set; } = true;

    /// <summary>
    ///     The address of the inspector, shown while it is not <see langword="null"/>.
    /// </summary>
    public string? InspectorUrl { get; set; }

    /// <summary>
    ///     Shows a message for a few seconds.
    /// </summary>
    /// <param name="message">The message.</param>
    public void Notify(string message)
    {
        _message = message;
        _messageSecondsLeft = MessageSeconds;
        _secondsSinceRefresh = RefreshSeconds;
    }

    /// <summary>
    ///     Redraws the text if it is time to, which is a few times per second.
    /// </summary>
    /// <param name="deltaSeconds">The seconds since the last frame.</param>
    /// <param name="simulation">The simulation to report.</param>
    /// <param name="frames">The measurements of the frames.</param>
    public void Update(float deltaSeconds, ParticleSimulation simulation, FrameStatistics frames)
    {
        _graph.Add(deltaSeconds * 1000f);
        _graphTexture.SetData(_graph.Render());

        _secondsSinceRefresh += deltaSeconds;
        _messageSecondsLeft = MathF.Max(0f, _messageSecondsLeft - deltaSeconds);
        if (_secondsSinceRefresh < RefreshSeconds)
        {
            return;
        }

        _secondsSinceRefresh = 0f;
        UpdateTexture(PixelFont.Render(BuildLines(simulation, frames), TextScale, Background));
    }

    /// <summary>
    ///     Draws the display into the corner of the screen.
    /// </summary>
    /// <param name="batch">The <see cref="SpriteBatch"/> to draw with.</param>
    public void Draw(SpriteBatch batch)
    {
        if (!IsVisible || _texture is null)
        {
            return;
        }

        batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
        batch.Draw(_texture, new Vector2(12, 12), Color.White);
        batch.Draw(_graphTexture, new Vector2(12, 12 + _texture.Height + 8), null, Color.White, 0f, Vector2.Zero, GraphScale, SpriteEffects.None, 0f);
        batch.End();
    }

    /// <summary>
    ///     Writes a system with the time it takes. Systems that may run at the same time as others are marked with two bars.
    /// </summary>
    private static HudLine CreateTimingLine(SystemTiming timing, bool isPaused)
    {
        var marker = timing.RunsAlone ? "  " : "||";
        var color = timing.Name.StartsWith("MOVEMENT") && isPaused ? Dim : Text;
        return new HudLine($"{marker} {timing.Name,-44}{timing.Milliseconds,6:0.00} MS", color);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _texture?.Dispose();
        _graphTexture.Dispose();
        _graph.Dispose();
    }

    private List<HudLine> BuildLines(ParticleSimulation simulation, FrameStatistics frames)
    {
        var statistics = simulation.TakeStatistics();
        var lines = new List<HudLine>
        {
            new("ARCH.EXTENDED PARTICLE SHOWCASE", Title),
            new($"PARTICLES {simulation.ParticleCount}   FROZEN {simulation.FrozenCount}   BURST {simulation.BurstCount}", Text),
            new($"AVERAGE SPEED {statistics.AverageSpeed:0} PX/S   CENTER {statistics.Center.X:0} / {statistics.Center.Y:0}", Text),
            new($"{frames.FramesPerSecond:0} FPS   UPDATE {frames.UpdateMilliseconds:0.00} MS   DRAW {frames.DrawMilliseconds:0.00} MS", Text),
            new(string.Empty, Text),
            new("SYSTEMS", Heading)
        };

        lines.AddRange(simulation.GetTimings().Select(timing => CreateTimingLine(timing, simulation.IsPaused)));
        lines.Add(new HudLine($"{"GROUP",-47}{simulation.Profiler.WallMilliseconds,6:0.00} MS", Title));
        lines.Add(new HudLine($"ADDED UP {simulation.Profiler.TotalMilliseconds:0.00} MS   (|| MAY RUN TOGETHER)", Dim));

        lines.Add(new HudLine(string.Empty, Text));
        lines.Add(new HudLine("CONTROLS", Heading));
        lines.AddRange(Controls.Select(control => new HudLine(control, Dim)));

        if (InspectorUrl is not null)
        {
            lines.Add(new HudLine(string.Empty, Text));
            lines.Add(new HudLine($"INSPECTOR  {InspectorUrl}", Heading));
        }

        if (_messageSecondsLeft > 0f)
        {
            lines.Add(new HudLine(_message, Title));
        }

        return lines;
    }

    private void UpdateTexture(TextBitmap bitmap)
    {
        if (_texture is null || _texture.Width != bitmap.Width || _texture.Height != bitmap.Height)
        {
            _texture?.Dispose();
            _texture = new Texture2D(_device, bitmap.Width, bitmap.Height);
        }

        _texture.SetData(bitmap.Pixels);
    }
}
