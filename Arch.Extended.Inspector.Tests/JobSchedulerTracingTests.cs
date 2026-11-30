using Arch.Extended.Inspector.Tracing;
using NUnit.Framework;
using Schedulers;
using Schedulers.Idle;
using Schedulers.Utils;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class JobSchedulerTracingTests
{
    private JobScheduler _scheduler = null!;
    private ExecutionTrace _trace = null!;

    [SetUp]
    public void SetUp()
    {
        _scheduler = new JobScheduler(2, new FixedIdleSpinPolicy(TimeSpan.FromMilliseconds(1)));
        _trace = new ExecutionTrace();
    }

    [TearDown]
    public void TearDown()
    {
        _scheduler.Dispose();
    }

    [Test]
    public void TracesEveryScheduledJob()
    {
        var counter = new int[1];
        var handles = Enumerable.Range(0, 20).Select(_ => _scheduler.ScheduleTraced(new CountJob(counter), _trace, "count")).ToArray();

        _scheduler.Flush(handles);
        _scheduler.Wait(handles);

        var events = _trace.Capture();

        Assert.That(counter[0], Is.EqualTo(20));
        Assert.That(events, Has.Count.EqualTo(20));
        Assert.That(events.Select(e => e.Name), Is.All.EqualTo("count"));
        Assert.That(events.All(e => e.EndTimestamp >= e.StartTimestamp), Is.True);
    }

    [Test]
    public void TracesJobsThatDependOnOthers()
    {
        var counter = new int[1];

        var first = _scheduler.ScheduleTraced(new SlowJob(counter), _trace, "first");
        var second = _scheduler.ScheduleTraced(new SlowJob(counter), _trace, "second");
        _scheduler.AddDependency(second, first);
        _scheduler.Flush(first);
        _scheduler.Wait(second);

        var events = _trace.Capture().ToDictionary(e => e.Name);

        Assert.That(events["second"].StartTimestamp, Is.GreaterThanOrEqualTo(events["first"].EndTimestamp));
    }

    [Test]
    public void TracesChildJobs()
    {
        var counter = new int[1];

        var parent = _scheduler.ScheduleTraced(new CountJob(counter), _trace, "parent");
        var child = _scheduler.ScheduleTraced(new CountJob(counter), parent, _trace, "child");
        _scheduler.Flush(parent);
        _scheduler.Flush(child);
        _scheduler.Wait(parent);

        Assert.That(counter[0], Is.EqualTo(2));
        Assert.That(_trace.Capture().Select(e => e.Name), Is.EquivalentTo(new[] { "parent", "child" }));
    }

    [Test]
    public void TracesEveryBatchOfAParallelJob()
    {
        var processed = new int[100];

        var handle = _scheduler.ScheduleParallelForBatchTraced(new FillJob(processed), 100, 10, _trace, "fill");
        _scheduler.Flush(handle);
        _scheduler.Wait(handle);

        Assert.That(processed, Is.All.EqualTo(1));
        Assert.That(_trace.Capture(), Has.Count.EqualTo(10));
    }

    [Test]
    public void TracesAJobThatThrows()
    {
        var wrapped = new TracedJob<ThrowingJob>(default, _trace, "throwing");

        Assert.Throws<InvalidOperationException>(() => wrapped.Execute());
        Assert.That(_trace.Capture().Single().Name, Is.EqualTo("throwing"));
    }

    private readonly struct CountJob : IJob
    {
        private readonly int[] _counter;

        public CountJob(int[] counter)
        {
            _counter = counter;
        }

        public void Execute()
        {
            Interlocked.Increment(ref _counter[0]);
        }
    }

    private readonly struct SlowJob : IJob
    {
        private readonly int[] _counter;

        public SlowJob(int[] counter)
        {
            _counter = counter;
        }

        public void Execute()
        {
            Thread.Sleep(20);
            Interlocked.Increment(ref _counter[0]);
        }
    }

    private readonly struct FillJob : IJobParallelForBatch
    {
        private readonly int[] _values;

        public FillJob(int[] values)
        {
            _values = values;
        }

        public void Execute(int start, int count)
        {
            for (var index = start; index < start + count; index++)
            {
                _values[index] = 1;
            }
        }
    }

    private struct ThrowingJob : IJob
    {
        public void Execute()
        {
            throw new InvalidOperationException();
        }
    }
}
