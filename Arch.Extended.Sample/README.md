# Arch.Extended particle showcase

The particle world of the Arch sample, built with what Arch.Extended adds on top of Arch. A few hundred thousand particles, each one an entity, simulated by systems and drawn with MonoGame.

```
dotnet run -c Release -p:ArchSource=local                        # the interactive showcase
dotnet run -c Release -p:ArchSource=local -- --benchmark         # the simulation without a window, prints timings
dotnet run -c Release -p:ArchSource=local -- --benchmark 500000  # the same with another amount of particles
```

`-p:ArchSource=local` builds everything against the checkout of Arch next to this repository, because the sample uses the structural queries of Arch, which are not released yet.
The inspector needs the ASP.NET Core runtime of .NET 8.

## Controls

| Input         | Action                                         |
|---------------|------------------------------------------------|
| Left mouse    | Attract the particles                          |
| Right mouse   | Repel them                                     |
| Space         | Emit a burst of short lived particles          |
| F / G         | Freeze / thaw the particles near the mouse     |
| Up / Down     | Add / remove 50 000 particles                  |
| 1 2 3 4       | Move the particles in another way              |
| P             | Disable / enable the movement system           |
| F5 / F9       | Save / load the world to a file                |
| R, H          | Reset, hide the display                        |

While it runs, the inspector is served at <http://localhost:5180>.

## What it shows, and where

| Package                       | Where to look                                                                                       | What                                                                                                                                                       |
|-------------------------------|-----------------------------------------------------------------------------------------------------|------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `Arch.System`                 | `Simulation/ParticleSimulation.cs`, `Simulation/Systems/`                                           | Systems derive from `BaseSystem`, a `ParallelGroup` runs them, `[UpdateAfter]` orders them, `Enabled` switches one off, a `SystemProfiler` observes them     |
| `Arch.System.SourceGenerator` | `MovementSystem`, `ForceSystem`, `BounceSystem`, `ColorSystem`, `FreezeSystem`, `LifetimeSystem`     | Queries written as methods with `[Query]`: sequential, parallel (`Parallel = true`), with `[Data]`, with filters, and structural ones (`[StructuralChange]`) |
| `Arch.LowLevel`               | `Simulation/HeatPalette.cs`, `Rendering/FrameTimeGraph.cs`                                          | `UnsafeArray`: a color table that parallel jobs read without allocating, and the ring buffer of the frame time graph                                       |
| `Arch.Persistence`            | `Saving/`                                                                                           | The whole world is saved to a file and loaded back with the binary serializer, with a formatter for the one component MonoGame's color is part of         |
| `Arch.Extended.Inspector`     | `Monitoring/InspectorHost.cs`                                                                       | A dashboard in the browser with the world, its archetypes, the systems and their timings                                                                   |

### Systems that run at the same time

`ColorSystem`, `SpeedStatisticsSystem` and `CentroidSystem` are systems that are nothing but a `[Query]` method. The source generator writes what each of them reads and writes, and the `ParallelGroup` works out from that what may run at the same time:
the colors write the tint and read the velocity, the speed statistics only read the velocity, the centroid only reads the positions. Nobody writes what another reads, so all three run at once after the bounce.
The display marks them with `||` and shows how long the group took next to all systems added up, the benchmark prints the plan. With 200 000 particles that is about 0.75 ms for the group and 1.5 ms for the systems added up.

The four movement modes (keys 1 to 4) do the same work and show what each way costs: a delegate query, a generated query, a generated parallel query and a hand written SIMD chunk query.

## Structure

* `Simulation/` is the world, its components and systems. It knows nothing about a window, which is why it also runs in the headless benchmark.
* `Rendering/` draws the particles, the on-screen display and the frame time graph, with a small built-in font and no content files.
* `Saving/` and `Monitoring/` connect the simulation with Arch.Persistence and the inspector.
* `Showcase/` is the MonoGame game and the input.
* `Benchmark/` is the headless benchmark, which also checks that saving and loading lose nothing.
