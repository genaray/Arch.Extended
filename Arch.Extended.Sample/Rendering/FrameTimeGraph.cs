using Arch.LowLevel;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Rendering;

/// <summary>
///     The <see cref="FrameTimeGraph"/> class
///     draws how long the last frames took as a row of bars: green below 16 milliseconds, yellow below 33 and red above.
/// </summary>
/// <remarks>
///     The times are kept in a ring buffer in an <see cref="UnsafeArray{T}"/> from Arch.LowLevel, a fixed block of unmanaged memory that is written over and over and never reallocated.
/// </remarks>
public sealed class FrameTimeGraph : IDisposable
{
    private const float GreenBelowMilliseconds = 16.7f;
    private const float YellowBelowMilliseconds = 33.4f;
    private const float TopMilliseconds = 50f;

    private static readonly Color Background = new(0, 0, 0, 170);
    private static readonly Color Green = new(90, 220, 120);
    private static readonly Color Yellow = new(240, 210, 80);
    private static readonly Color Red = new(240, 90, 80);

    private readonly UnsafeArray<float> _milliseconds;
    private readonly Color[] _pixels;
    private int _next;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FrameTimeGraph"/> class.
    /// </summary>
    /// <param name="frames">How many frames the graph shows, one bar each.</param>
    /// <param name="height">The height of the graph in pixels.</param>
    public FrameTimeGraph(int frames, int height)
    {
        Width = frames;
        Height = height;
        _milliseconds = new UnsafeArray<float>(frames);
        _pixels = new Color[frames * height];
    }

    /// <summary>
    ///     The width of the graph in pixels.
    /// </summary>
    public int Width { get; }

    /// <summary>
    ///     The height of the graph in pixels.
    /// </summary>
    public int Height { get; }

    /// <summary>
    ///     Adds a frame, which replaces the oldest one.
    /// </summary>
    /// <param name="milliseconds">How long the frame took.</param>
    public void Add(float milliseconds)
    {
        _milliseconds[_next] = milliseconds;
        _next = (_next + 1) % _milliseconds.Length;
    }

    /// <summary>
    ///     Draws the bars, the newest on the right.
    /// </summary>
    /// <returns>The pixels, row by row.</returns>
    public Color[] Render()
    {
        global::System.Array.Fill(_pixels, Background);

        for (var column = 0; column < Width; column++)
        {
            var milliseconds = _milliseconds[(_next + column) % _milliseconds.Length];
            var barHeight = (int)(Math.Clamp(milliseconds / TopMilliseconds, 0f, 1f) * Height);
            var color = milliseconds < GreenBelowMilliseconds ? Green : milliseconds < YellowBelowMilliseconds ? Yellow : Red;

            for (var row = Height - barHeight; row < Height; row++)
            {
                _pixels[(row * Width) + column] = color;
            }
        }

        return _pixels;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _milliseconds.Dispose();
    }
}
