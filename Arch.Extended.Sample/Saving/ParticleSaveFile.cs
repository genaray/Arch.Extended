using System.Diagnostics;
using Arch.Core;
using Arch.Persistence;

namespace Arch.Extended.Sample.Saving;

/// <summary>
///     The <see cref="SaveResult"/> record
///     tells what saving or loading a world took.
/// </summary>
/// <param name="Bytes">The size of the file.</param>
/// <param name="Entities">The amount of entities that were saved or loaded.</param>
/// <param name="Milliseconds">How long it took.</param>
public readonly record struct SaveResult(long Bytes, int Entities, double Milliseconds);

/// <summary>
///     The <see cref="ParticleSaveFile"/> class
///     saves a whole <see cref="World"/> to a file and loads it back, with Arch.Persistence.
/// </summary>
/// <remarks>
///     <para>
///         The <see cref="ArchBinarySerializer"/> writes archetype by archetype, chunk by chunk, which is how the world is laid out in memory, so it is fast and the file is small.
///         There is also an <c>ArchJsonSerializer</c> that writes readable files, with the same interface.
///     </para>
///     <para>
///         Loading does not fill an existing world, it creates a new one with the same entities, components and archetypes. The caller continues with that world.
///     </para>
/// </remarks>
public sealed class ParticleSaveFile
{
    private readonly ArchBinarySerializer _serializer = new(new TintFormatter());

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParticleSaveFile"/> class.
    /// </summary>
    /// <param name="path">The file that is written and read.</param>
    public ParticleSaveFile(string path)
    {
        Path = path;
    }

    /// <summary>
    ///     The file that is written and read.
    /// </summary>
    public string Path { get; }

    /// <summary>
    ///     If the file exists, which is when there is something to load.
    /// </summary>
    public bool Exists => File.Exists(Path);

    /// <summary>
    ///     Saves a world.
    /// </summary>
    /// <param name="world">The <see cref="World"/> to save.</param>
    /// <returns>What it took.</returns>
    public SaveResult Save(World world)
    {
        var start = Stopwatch.GetTimestamp();
        File.WriteAllBytes(Path, _serializer.Serialize(world));
        return new SaveResult(new FileInfo(Path).Length, world.Size, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    /// <summary>
    ///     Loads a world.
    /// </summary>
    /// <param name="result">What it took.</param>
    /// <returns>The new <see cref="World"/>, which the caller has to dispose.</returns>
    public World Load(out SaveResult result)
    {
        var start = Stopwatch.GetTimestamp();
        var world = _serializer.Deserialize(File.ReadAllBytes(Path));
        result = new SaveResult(new FileInfo(Path).Length, world.Size, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        return world;
    }
}
