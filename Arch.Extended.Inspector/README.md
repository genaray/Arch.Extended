# Arch.Extended.Inspector

Analysis and diagnostics for [Arch](https://github.com/genaray/Arch) 3.2.0 and the ZeroAllocJobScheduler 2.0.1.
Everything is pull-based and free while unused: nothing runs in your frame unless you ask for it.

| Package | Needs | Gives you |
|---|---|---|
| `Arch.Extended.Inspector` | Arch | World memory layout, advisor, cache model, churn, execution trace, JobScheduler tracing, metrics |
| `Arch.Extended.Inspector.Systems` | Arch.System | System profiler, system tree, per-entity insights, system advisor, `InspectorSession` |
| `Arch.Extended.Inspector.Web` | ASP.NET Core 8 | A dashboard served from inside your game |

## Packages and releases

The Release workflow can publish each of the three packages above to NuGet.org and GitHub Packages, including symbols for NuGet.org. The core and Systems packages target .NET 8 and .NET Standard 2.1; Web needs ASP.NET Core 8.

For the 3.0.0 release, publish the core first, then Systems, then Web, each with version 3.0.0. Arch 3.2.0 or newer is required; Systems also depends on `Arch.System` 3.0.0 or newer. The versions in the project files define dependency versions, independently of the version entered for the selected release.

## Dashboard

```cs
// after all systems were added to the groups
using var session = new InspectorSession<GameTime>(world, new[] { updateGroup, drawGroup });
using var server = new InspectorServer(session);          // http://localhost:5180
server.Start();

// once per frame, on the game thread, while no system runs
session.Tick();
```

The `Arch.Extended.Sample` does exactly this, start it and open <http://localhost:5180>.

| Tab | Shows |
|---|---|
| Overview | Four key figures with their trend, one large chart with tabs (time, allocations, entities, changes, frames, garbage collector) and a short list of what needs attention: the findings and the systems that had slow runs lately. A click on a frame opens it in the timeline |
| Systems | The group tree with timings, what each system allocates and how many entities it creates, destroys or moves per update. A system of a `ParallelGroup` opens to show why it runs when it does (the systems it waits for and why: a conflict in access, an ordering, or a system that runs alone) and its slow runs. The plan comes from `ParallelGroup.GetSchedule()`, the dashboard only words it. The Details button adds what it touches, p95, max, nanoseconds per entity and cache level |
| Timeline | What ran on which thread and core, with zoom and pan down to microseconds. Nested spans lie in rows, the threads of a pool are one lane, slow runs are outlined. Below it, tabs for the slow runs, the threads and the cores |
| World | Tabs for the memory (treemap), the archetypes, the archetype graph, every chunk as a square, and the components. A component opens to show how it lies in memory: its bytes as a bar with the unused ones hatched, the offset of every field, and what that means for the cache |
| Entities | Browse the entities of the game, filter them by components and by values (`Position.X > 500`), and look into one: every component with all its values, live, with changed values marked, and where Arch stores it (archetype, chunk, slot). Two entities can be pinned and compared value by value |
| Findings | What the world and system advisors found, with a suggested fix |
| Metrics | Every exported metric with its current value, copy-paste setup for Prometheus, OpenTelemetry and dotnet-counters, and the Grafana dashboard to download |

The **Share** menu in the top bar saves the current state as a file, opens such a file later, even without the game, and copies a Markdown report for a pull request or bug report.

Keys: `Ctrl+K` opens the command palette (go to a view, pause, switch theme, show the entities with a component), `1` to `7` switch the view, `P` pauses.
A link to an entity, for example `#entities/53574.1`, opens it, which is handy in a bug report. A number in the inspector can be watched, a button next to it draws its course over the last minute. The theme follows the operating system, the button in the header changes it, `?theme=dark` or `?theme=light` forces one for a link.

The server only reads the state the session published, it never touches the world and costs the frame nothing.
It listens on `localhost` only and rejects other host names, the dashboard has no login. See `InspectorServerOptions` before exposing it.
The dashboard is plain JavaScript embedded in the assembly, it needs no build step, no Node and no internet.

| Endpoint | Serves |
|---|---|
| `GET /` | The dashboard |
| `GET /api/state` | The state as JSON, see `StateDto`, with the history of the last minutes. It has an `ETag`, a request with `If-None-Match` gets `304` without a body until a new state is published |
| `GET /api/entities` | A page of entities: `with`, `any` and `without` take full component type names, `where` filters by a value and is written `Component\|Field\|operator\|value` (repeat it for more), `skip` and `take` page. `400` with the reason if a filter makes no sense |
| `GET /api/fields?component=` | The fields of a component that `where` can use: numbers, booleans, enums and texts, also inside nested structs |
| `GET /api/entities/{id}/{version}` | One entity with all its components, `404` if it does not exist (anymore) |
| `GET /api/trace.json` | The execution trace, open it in <https://ui.perfetto.dev> |
| `GET /metrics` | The metrics in the Prometheus text format, scrape it with Prometheus or Grafana Alloy |
| `GET /api/metrics` | The same metrics as JSON, with their instrument names and units |
| `GET /api/grafana-dashboard.json` | A Grafana dashboard for these metrics, import it and pick your Prometheus |

The Prometheus exporter (`PrometheusExporter`) lives in `Arch.Extended.Inspector` and does not need the web server, use it to expose the metrics from your own endpoint.

### Looking at entities

The dashboard never reads the world itself, that is not safe while the game runs. A request waits in a queue and the game thread answers it in `InspectorSession.Tick()`, between two frames, so the answer is at most one frame old and costs the frame only what the request needs.
If the game does not tick, for example because it is paused in a debugger, the dashboard says so after two seconds.

- An entity is identified by its id **and** its version. Arch reuses ids after an entity was destroyed, the version tells them apart, so the inspector never shows another entity under the old id.
- Structs are opened up to five levels. References to other objects, such as a texture, are named but not looked into: reading an engine object by reflection is slow and can have side effects.
- Inspecting uses reflection and is meant for debugging. It is not for every frame of every entity, and it does not work with trimming or AOT.
- A filter on values reads that value of every entity it has to look at, with compiled access instead of reflection per entity. To keep a huge world from stalling the frame it looks at 250,000 entities at most and says so (`truncated`) if it had to stop. Put component filters first, they skip whole archetypes at no cost.
- The inspector only reads. Editing values is left out on purpose.

### Allocations and slow runs

Every system run is measured twice: how long it took, and how much memory the thread allocated meanwhile (`GC.GetAllocatedBytesForCurrentThread`).
The profiler needs to know when a run **starts** for that, which is what `ISystemObserver.OnSystemExecuting` is for. It is a default method, observers written before it keep working.

- Allocations are counted on the thread that ran the system. What a system allocates on other threads, for example in jobs it started, is not part of it.
- A group allocates what its systems allocate. The advisor reports systems only (`ARCH-SYSTEM-ALLOCATES`, from 1 KiB per update, a warning from 16 KiB).
- A **slow run** is a run that took at least three times the median of its system and half a millisecond longer (`SystemProfiler.SpikeFactor`, `SpikeMinimum`, `SpikeMinSamples`). The latest 256 are kept.
  Each says what probably made it slow: a garbage collection during the run (and of which generation), or a large allocation. The timeline shows them outlined, and a click on one in a list pauses the dashboard and zooms to it.
- The timeline reaches back as far as the trace window, a slow run that is older stays in the list but can not be shown there.

### Layout of components

`StructLayoutMapper.Map(type)` asks the runtime where every field of a struct lies, with generated code that reads the address of each field, instead of calculating it. That makes it right for structs that hold references, which the runtime orders as it likes
(a reference comes first, the `int` declared before it moves behind it), and for structs with an explicit layout. Structs inside structs are mapped up to three levels, the offsets of their fields are from the start of their own struct.
Bytes that no field uses are reported as gaps, fields that overlap do not make gaps. `StructLayout` also tells how many elements of an array of the struct fit into a cache line of 64 bytes and whether some straddle two lines, which is the case unless the size divides 64.
Like the rest of the layout analysis it uses reflection and does not work with trimming or AOT.

### Frames, the garbage collector and structural changes

- **Frames:** `InspectorSession.Tick()` ends a frame every time it is called, so call it once per frame. A frame is how long it took, and what each system contributed to it. The last 300 are kept (`FrameHistoryLength`).
  The part of a frame that no system accounts for, drawing and waiting for the display, is shown in grey. A hitch is a frame that took one and a half times the usual one and four milliseconds more.
- **Garbage collector:** the heap, the collections since the sample before, by the oldest generation they cleaned, and the time the game was stopped (`GC.GetTotalPauseDuration`, .NET 7 and later). All of it is for the whole process.
- **Structural changes per system:** the profiler is given a counter (`() => WorldChanges.Count(world)`, which the session does for you) and reads it when a system starts and ends. Systems of a `ParallelGroup` that record commands in a command buffer
  do not change the world while they run, the group applies the commands right before the next system that runs alone and when the phase ends, in the order the systems were added. `ISystemObserver.OnCommandsPlayingBack` and `OnCommandsPlayedBack` report that, so those changes are counted for the system that recorded them.
  Systems of a plain group, and systems that run alone, apply their commands while they run. Changes made by other threads while a system runs are counted for it as well, so with systems that really run at the same time the numbers are an upper bound.
- **Advisor:** `ARCH-SYSTEM-CHURN` for systems that change more than 100 entities per update, `ARCH-EXCESS-CHUNKS` for archetypes that keep chunks no entity needs (Arch does not give them back, `World.TrimExcess()` does), `ARCH-TINY-ARCHETYPES` for worlds that are mostly archetypes with a handful of entities.

### Performance budget in a test

```cs
var budget = new PerformanceBudget()
    .MaxMean("MovementSystem", TimeSpan.FromMilliseconds(1))
    .MaxP95("MovementSystem", TimeSpan.FromMilliseconds(2))
    .MaxAllocatedPerUpdate("MovementSystem", 0)
    .MaxStructuralChangesPerUpdate("SpawnSystem", 50);

// run the game for a few seconds, then
budget.AssertWithin(session.Refresh());   // throws a BudgetExceededException that lists everything that is over its limit
```

A system that was not measured counts as over its limit, so a misspelled name fails the test instead of passing unnoticed.

### The dashboard code

Plain JavaScript modules and CSS, embedded in the assembly, with the fonts Inter and JetBrains Mono (SIL Open Font License, see `wwwroot/fonts`): `wwwroot/css` holds the design tokens (colors from the Arch logo, a 4 px grid, a type scale, two themes) and the components, `wwwroot/lib` the building blocks, `wwwroot/views` one file per tab.
The logic that does not need a browser (formatting, sorting, the treemap layout, chart scales, the timeline's zoom and rows, the archetype graph layout, entity diffs, colors) has tests that run without any dependency:

```console
cd Arch.Extended.Inspector.Web
node --test dashboard-tests/*.test.mjs
```

The Arch logo is taken from the [Arch repository](https://github.com/genaray/Arch), designed by TwistableGolf.

## World

```cs
var monitor = new WorldMonitor(world, TimeSpan.FromSeconds(1));
using var metrics = new WorldMetrics(monitor);   // System.Diagnostics.Metrics, readable by OpenTelemetry, Prometheus, dotnet-counters

// once per frame, on the thread that updates the world
monitor.RefreshIfDue();

foreach (var finding in monitor.Latest!.Findings)
    Console.WriteLine($"[{finding.Severity}] {finding.Message}\n  -> {finding.Suggestion}");
```

`WorldSnapshotter.Capture(world)` is cheap, it costs per chunk and not per entity. The snapshot no longer references the world, analyze it anywhere.
Structural churn comes from `Archetype.Version`, which Arch 3.0.0 increases on every create, destroy and move.

## Systems and jobs

```cs
var trace = new ExecutionTrace();
using var profiler = new SystemProfiler<float>(trace);
profiler.Attach(rootGroup);                       // after all systems were added

// jobs of the JobScheduler, no allocation
var handle = scheduler.ScheduleParallelForBatchTraced(new MyJob(), count, batchSize, trace, "MyJob");

var tree = SystemTree.Describe(rootGroup);
var findings = SystemAdvisor.CreateDefault().Analyze(tree, profiler.Capture());
var insights = SystemInsights.Compute(tree, profiler.Capture(), WorldSnapshotter.Capture(world));

File.WriteAllText("trace.json", ChromeTraceExporter.ToJson(trace.Capture()));   // open in https://ui.perfetto.dev
```

## Metrics

Subscribe to the meter `Arch.Extended.Inspector` (`InspectorMeter.Name`).

| Instrument | Meaning |
|---|---|
| `arch.world.entities`, `.archetypes`, `.chunks`, `.chunk.size` | Size of the world |
| `arch.world.memory.allocated` / `.used` / `.wasted` | Chunk memory in bytes |
| `arch.world.structural_changes` (+ `.rate`) | Entities created, destroyed or moved |
| `arch.archetype.*`, `arch.component.*` | Per archetype and component, limited to the biggest N |
| `arch.advisor.findings{severity}` | Findings of the world advisor |
| `arch.system.duration{arch.system.name,arch.system.phase}` | Histogram in seconds |
| `arch.trace.parallelism`, `.load_imbalance`, `.thread.utilization`, `.core.utilization` | How work spread over threads and cores |
| `arch.scheduler.threads` | Worker threads of the JobScheduler |

## Where to find what

The solution has three projects. Read them in this order, each one only uses the one before:

| Project | Is about | Start reading at |
|---|---|---|
| `Arch.Extended.Inspector` | The world: snapshots, advisor, struct layouts, cache model, execution trace, metrics. Needs only Arch. | `Monitoring/WorldMonitor.cs` (one refresh of everything about the world) |
| `Arch.Extended.Inspector.Systems` | The systems: profiler, system tree, frames, spikes, budgets, and the session that ties it all together. | `Session/InspectorSession.cs` (`Tick` -> `Refresh` -> publish) |
| `Arch.Extended.Inspector.Web` | The server and the dashboard. Reads the published state, never touches the world. | `InspectorServer.cs` (the endpoints), then `wwwroot/app.js` |

What is in the folders of `Arch.Extended.Inspector`:

| File or folder | What it holds |
|---|---|
| `Snapshots/` | `WorldSnapshot` (archetypes, chunks, components at one moment), `WorldSnapshotter` (takes it), `WorldChurn` (what changed between two), `ComponentFilter` (picks archetypes like a query) |
| `Analysis/WorldAdvisor.cs`, `WorldAdvisorRules.cs` | The advisor, its options and `Finding`, and the built-in rules |
| `StructLayout.cs` | The memory layout of a component struct: offsets, gaps, padding |
| `QueryMemoryEstimator.cs` | The CPU cache model: how much memory a query touches and which cache level it fits in |
| `Entities/` | Browsing entities: `EntityBrowser` (pages and filters), `EntityBrowserModels.cs` (request and result types), `ObjectInspector` (values of a component), `ValueFilters.cs` (`Position.X > 500`) |
| `Tracing/` | `ExecutionTrace` (what ran when, on which thread), `TraceAnalysis.cs`, `ChromeTraceExporter`, `JobSchedulerTracing` |
| `Monitoring/` | The monitors that refresh a report (`WorldMonitor`, `TraceMonitor`), `WorldMetrics` (the instruments), `GameThreadQueue` |
| `Prometheus/` | `PrometheusExporter` and the text format of the `/metrics` endpoint |
| `Statistics/` | `DurationHistogram` |

And in `Arch.Extended.Inspector.Systems`:

| File or folder | What it holds |
|---|---|
| `Session/InspectorSession.cs`, `InspectorState.cs` | The session, and the immutable state it publishes (`InspectorState`, `SystemsReport`, `HistorySample`) |
| `Session/StateHistory.cs`, `SystemsReporter.cs` | The history of the last minutes, and the report about the systems |
| `Profiling/` | `SystemProfiler` (measures every system run), `SystemTiming.cs`, `SystemSpike.cs` (slow runs), `FrameRecorder.cs` |
| `Analysis/` | `SystemAdvisor.cs` (the system rules), `SystemInsights.cs`, `PerformanceBudget.cs` (limits for tests) |
| `Structure/SystemTree.cs` | The tree of groups and systems, what each system touches, and what the systems of a `ParallelGroup` wait for |

In the dashboard, `wwwroot/app.js` explains how the pieces fit, `lib/` holds the building blocks (`components.js` the parts of a page, `charts.js`, `format.js`, `theme.js`; `system-tree.js`, `entity-queries.js`, `health.js`, `timeline-zoom.js` and `timeline-lanes.js` are pure logic with tests), and `views/` has one file per tab.

## Good to know

- **Arch 3.0.0:** `Chunk.IsEmpty` returns `true` for every chunk that is not full, the inspector derives the state from `Count`.
- **JobScheduler 2.0.1:** offers no hooks. Only jobs scheduled through `JobSchedulerTracing` are traced, the jobs Arch schedules for its own parallel queries stay invisible.
  `Schedule(job, parent)` is fork-join, to run a job after another one use `AddDependency`. `IJobParallelForBatch.Execute` receives a count, not an end index.
- **Cores:** the processor is sampled when a span ends, a thread may have moved while it ran. `-1` on platforms that do not tell.
- **Cache model:** an estimate. Sizes default to 32 KiB / 1 MiB / 32 MiB, pass your own `CacheTopology`.
- **Layout analysis** uses reflection and does not work with trimming or AOT.
