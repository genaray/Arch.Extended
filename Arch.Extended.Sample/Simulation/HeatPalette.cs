using Arch.LowLevel;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Simulation;

/// <summary>
///     The <see cref="HeatPalette"/> class
///     is a table of colors from cool blue to glowing orange, which the <see cref="Systems.ColorSystem"/> looks the color of a particle up in.
/// </summary>
/// <remarks>
///     It shows what Arch.LowLevel is for: the colors live in an <see cref="UnsafeArray{T}"/>, unmanaged memory that the garbage collector does not know about.
///     The array is a struct that only holds a pointer, so a system or a job on another thread can read it, also at the same time, without a lock and without any allocation.
///     The memory has to be freed by hand, which is what <see cref="Dispose"/> does.
/// </remarks>
public sealed class HeatPalette : IDisposable
{
    private static readonly Color Slow = new(70, 120, 255);
    private static readonly Color Fast = new(255, 170, 60);

    /// <summary>
    ///     Initializes a new instance of the <see cref="HeatPalette"/> class.
    /// </summary>
    /// <param name="steps">How many colors the table has.</param>
    public HeatPalette(int steps = 256)
    {
        Colors = new UnsafeArray<Color>(steps);
        for (var step = 0; step < steps; step++)
        {
            Colors[step] = Color.Lerp(Slow, Fast, step / (float)(steps - 1));
        }
    }

    /// <summary>
    ///     The colors, from the coolest to the hottest.
    /// </summary>
    public UnsafeArray<Color> Colors { get; }

    /// <summary>
    ///     Looks up the color of a heat.
    /// </summary>
    /// <param name="colors">The <see cref="Colors"/>, passed in so that a job can use it without a reference to the palette.</param>
    /// <param name="heat">The heat from zero to one, values outside of it are clamped.</param>
    /// <returns>The color.</returns>
    public static Color Lookup(UnsafeArray<Color> colors, float heat)
    {
        var step = (int)(MathHelper.Clamp(heat, 0f, 1f) * (colors.Length - 1));
        return colors[step];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Colors.Dispose();
    }
}
