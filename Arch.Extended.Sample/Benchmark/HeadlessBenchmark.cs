using System.Diagnostics;
using Arch.Extended.Sample.Saving;
using Arch.Extended.Sample.Simulation;
using Arch.Extended.Sample.Simulation.Systems;
using Microsoft.Xna.Framework;

namespace Arch.Extended.Sample.Benchmark;

/// <summary>
///     The <see cref="HeadlessBenchmark"/> class
///     runs the simulation without a window and prints how long its systems take. Rendering is left out, so it measures what Arch does and not what the graphics card does.
/// </summary>
public static class HeadlessBenchmark
{
    private const int WarmupFrames = 60;
    private const int MeasuredFrames = 300;
    private const float FrameSeconds = 1f / 60f;

    private static readonly Rectangle Area = new(0, 0, 1600, 900);
    private static readonly Vector2 Pointer = new(800, 450);

    /// <summary>
    ///     Runs the benchmark and prints its results.
    /// </summary>
    /// <param name="particles">How many particles the simulation starts with.</param>
    public static void Run(int particles)
    {
        Console.WriteLine($"Arch.Extended particle showcase, headless: {particles:N0} particles, {Environment.ProcessorCount} cores, {MeasuredFrames} frames per run");
        Console.WriteLine();

        CompareMovementModes(particles);
        ShowSystemsRunningTogether(particles);
        RunInteractiveScenario(particles);
        RunPersistenceRoundTrip(particles);
    }

    private static void CompareMovementModes(int particles)
    {
        Console.WriteLine("Moving the particles, the same work done four ways");
        Console.WriteLine($"{"mode",-24}{"movement ms",14}{"whole frame ms",18}");

        foreach (var mode in Enum.GetValues<MovementMode>())
        {
            using var simulation = new ParticleSimulation(particles, Area, seed: 1) { MovementMode = mode };
            var frameMilliseconds = RunFrames(simulation, new FrameInput(FrameSeconds, Area, Pointer));

            var movement = simulation.GetTimings().First(timing => timing.Name.StartsWith("MOVEMENT"));
            Console.WriteLine($"{mode,-24}{movement.Milliseconds,14:0.000}{frameMilliseconds,18:0.000}");
        }

        Console.WriteLine();
    }

    /// <summary>
    ///     Runs a frame in which nobody does anything and shows how the systems of the group were scheduled: the ones that only read, or write different things, run at the same time,
    ///     which is why the group takes less time than all of its systems added up.
    /// </summary>
    private static void ShowSystemsRunningTogether(int particles)
    {
        Console.WriteLine("Systems that run at the same time, worked out by the group from what each of them reads and writes");

        using var simulation = new ParticleSimulation(particles, Area, seed: 1);
        var frameMilliseconds = RunFrames(simulation, new FrameInput(FrameSeconds, Area, Pointer));

        PrintTimings(simulation, frameMilliseconds);
        Console.WriteLine();
        Console.Write(simulation.DescribePlan());
        Console.WriteLine();
    }

    private static void RunInteractiveScenario(int particles)
    {
        Console.WriteLine("With a user: attracting, emitting bursts and freezing particles every frame");

        using var simulation = new ParticleSimulation(particles, Area, seed: 1);
        var frameMilliseconds = RunFrames(simulation, new FrameInput(FrameSeconds, Area, Pointer, Attract: true, Emit: true, Freeze: true));

        PrintTimings(simulation, frameMilliseconds);
        Console.WriteLine($"{simulation.ParticleCount:N0} particles, {simulation.FrozenCount:N0} of them frozen, {simulation.BurstCount:N0} in a burst");

        RunFrames(simulation, new FrameInput(FrameSeconds, Area, Pointer, Thaw: true), frames: 1);
        Console.WriteLine($"{simulation.FrozenCount:N0} frozen after thawing them");
    }

    private static void PrintTimings(ParticleSimulation simulation, double frameMilliseconds)
    {
        Console.WriteLine($"{"system",-44}{"ms",8}");
        foreach (var timing in simulation.GetTimings())
        {
            Console.WriteLine($"{(timing.RunsAlone ? "  " : "||")} {timing.Name,-41}{timing.Milliseconds,8:0.000}");
        }

        Console.WriteLine($"{"all systems added up",-44}{simulation.Profiler.TotalMilliseconds,8:0.000}");
        Console.WriteLine($"{"the group, from start to end",-44}{simulation.Profiler.WallMilliseconds,8:0.000}");
        Console.WriteLine($"{"whole frame",-44}{frameMilliseconds,8:0.000}");
    }

    /// <summary>
    ///     Saves the world to a file and loads it into a new simulation, to show how fast Arch.Persistence is and that nothing is lost.
    /// </summary>
    private static void RunPersistenceRoundTrip(int particles)
    {
        Console.WriteLine();
        Console.WriteLine("Saving the world and loading it back with Arch.Persistence");

        using var simulation = new ParticleSimulation(particles, Area, seed: 1);
        var saveFile = new ParticleSaveFile(Path.Combine(Path.GetTempPath(), "arch-showcase-benchmark.arch"));

        var saved = saveFile.Save(simulation.World);
        simulation.ReplaceWorld(saveFile.Load(out var loaded));
        File.Delete(saveFile.Path);

        Console.WriteLine($"saved   {saved.Entities,10:N0} entities, {saved.Bytes / 1024.0 / 1024.0,6:0.0} MB, {saved.Milliseconds,7:0.0} ms");
        Console.WriteLine($"loaded  {loaded.Entities,10:N0} entities, {loaded.Bytes / 1024.0 / 1024.0,6:0.0} MB, {loaded.Milliseconds,7:0.0} ms");
        Console.WriteLine($"the simulation continues with {simulation.ParticleCount:N0} particles");
    }

    /// <summary>
    ///     Runs a number of frames with the same input, after a warm up that lets the JIT optimize the code.
    /// </summary>
    /// <returns>The average milliseconds a frame took.</returns>
    private static double RunFrames(ParticleSimulation simulation, in FrameInput input, int frames = MeasuredFrames)
    {
        for (var frame = 0; frame < WarmupFrames; frame++)
        {
            simulation.Update(in input);
        }

        var start = Stopwatch.GetTimestamp();
        for (var frame = 0; frame < frames; frame++)
        {
            simulation.Update(in input);
        }

        return Stopwatch.GetElapsedTime(start).TotalMilliseconds / frames;
    }
}
