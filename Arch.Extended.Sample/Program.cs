using Arch.Extended.Sample.Benchmark;
using Arch.Extended.Sample.Showcase;
using Arch.Extended.Sample.Simulation;

// Arch.Extended particle showcase.
//
// The same particle world as the Arch sample, built with what Arch.Extended adds on top of Arch:
//   Arch.System                  systems, groups that run them (at the same time where they do not write what the others touch), ordering, enabling and observing them
//   Arch.System.SourceGenerator  queries that are written as plain methods marked with [Query], including parallel ones and structural ones ([StructuralChange])
//   Arch.LowLevel                unmanaged arrays and lists, used by a color palette that parallel jobs read and by the frame time graph
//   Arch.Persistence             saving the whole world to a file and loading it back (F5 / F9)
//   Arch.Extended.Inspector      a dashboard in the browser that shows the world, the systems and their timings while the sample runs
//
//   dotnet run -c Release -p:ArchSource=local                       the interactive showcase, the controls are shown on the screen
//   dotnet run -c Release -p:ArchSource=local -- --benchmark        the simulation without a window, prints how long its systems take
//   dotnet run -c Release -p:ArchSource=local -- --benchmark 500000 the same with another amount of particles

if (args.Contains("--benchmark"))
{
    var particles = args.Select(argument => int.TryParse(argument, out var amount) ? amount : 0).FirstOrDefault(amount => amount > 0);
    HeadlessBenchmark.Run(particles > 0 ? particles : SimulationSettings.InitialParticles);
    return;
}

using var game = new ShowcaseGame();
game.Run();
