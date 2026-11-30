using Arch.Core;
using NUnit.Framework;
using Schedulers;

namespace Arch.System.Tests;

/// <summary>
///     What every <see cref="IParallelExecutor"/> has to do, checked for each implementation.
/// </summary>
internal abstract class ExecutorContractTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    protected IParallelExecutor Executor { get; private set; } = null!;

    protected abstract IParallelExecutor CreateExecutor();

    [SetUp]
    public void SetUp()
    {
        Executor = CreateExecutor();
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(50)]
    public void RunsEveryIndexExactlyOnce(int count)
    {
        var calls = new int[Math.Max(count, 1)];

        Executor.Run(count, Waits.None(count), index => Interlocked.Increment(ref calls[index]));

        Assert.That(calls.Take(count), Has.All.EqualTo(1));
    }

    [Test]
    public void RunsAtTheSameTime()
    {
        using var barrier = new Barrier(2);
        var reached = new bool[2];

        Executor.Run(2, Waits.None(2), index => reached[index] = barrier.SignalAndWait(Timeout));

        Assert.That(reached, Is.EqualTo(new[] { true, true }));
    }

    [Test]
    public void CanBeUsedAgainAndAgain()
    {
        var total = 0;

        for (var round = 0; round < 500; round++)
        {
            Executor.Run(4, Waits.None(4), _ => Interlocked.Increment(ref total));
        }

        Assert.That(total, Is.EqualTo(2000));
    }

    [Test]
    public void Exceptions_AreThrownInAnAggregateException()
    {
        var exception = Assert.Throws<AggregateException>(() => Executor.Run(4, Waits.None(4), index =>
        {
            if (index == 1)
            {
                throw new InvalidOperationException("failed");
            }
        }));

        Assert.That(exception!.InnerExceptions, Has.One.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void Chain_RunsInOrder()
    {
        var order = new List<int>();

        Executor.Run(20, Waits.Chain(20), index =>
        {
            lock (order)
            {
                order.Add(index);
            }
        });

        Assert.That(order, Is.EqualTo(Enumerable.Range(0, 20)));
    }

    [Test]
    public void RunsAnIndex_OnlyAfterTheIndicesItWaitsFor()
    {
        const int count = 40;
        var random = new Random(7);
        var waitsFor = new int[count][];
        for (var index = 0; index < count; index++)
        {
            waitsFor[index] = Enumerable.Range(0, index).Where(_ => random.Next(5) == 0).ToArray();
        }

        for (var round = 0; round < 50; round++)
        {
            var finished = new int[count];
            var violations = 0;

            Executor.Run(count, waitsFor, index =>
            {
                foreach (var earlier in waitsFor[index])
                {
                    if (Volatile.Read(ref finished[earlier]) == 0)
                    {
                        Interlocked.Increment(ref violations);
                    }
                }

                Thread.SpinWait(50);
                Volatile.Write(ref finished[index], 1);
            });

            Assert.That(violations, Is.EqualTo(0), $"Round {round}");
            Assert.That(finished, Has.All.EqualTo(1), $"Round {round}");
        }
    }

    [Test]
    public void IndexThatWaitsForAFailedOne_StillRuns_AndAllExceptionsAreThrownTogether()
    {
        var ran = new int[3];

        var exception = Assert.Throws<AggregateException>(() => Executor.Run(3, new[] { Array.Empty<int>(), new[] { 0 }, new[] { 0, 1 } }, index =>
        {
            ran[index] = 1;
            if (index != 1)
            {
                throw new InvalidOperationException($"failed {index}");
            }
        }));

        Assert.That(ran, Is.EqualTo(new[] { 1, 1, 1 }));
        Assert.That(exception!.InnerExceptions, Has.Count.EqualTo(2));
    }
}

/// <summary>
///     The waits of simple graphs.
/// </summary>
internal static class Waits
{
    /// <summary>
    ///     Indices that wait for nothing.
    /// </summary>
    public static int[][] None(int count)
    {
        return Enumerable.Range(0, count).Select(_ => Array.Empty<int>()).ToArray();
    }

    /// <summary>
    ///     Every index waits for the one before it.
    /// </summary>
    public static int[][] Chain(int count)
    {
        return Enumerable.Range(0, count).Select(index => index == 0 ? Array.Empty<int>() : new[] { index - 1 }).ToArray();
    }
}

[TestFixture]
internal sealed class JobSchedulerExecutorContractTests : ExecutorContractTests
{
    private JobScheduler _scheduler = null!;

    protected override IParallelExecutor CreateExecutor()
    {
        _scheduler = new JobScheduler(2);
        return new JobSchedulerExecutor(_scheduler);
    }

    [TearDown]
    public void TearDown()
    {
        _scheduler.Dispose();
    }
}

[TestFixture]
internal sealed class ParallelForExecutorContractTests : ExecutorContractTests
{
    protected override IParallelExecutor CreateExecutor() => new ParallelForExecutor();

    [Test]
    public void MaxDegreeOfParallelism_LimitsHowManyRunAtTheSameTime()
    {
        var running = 0;
        var maximum = 0;

        new ParallelForExecutor(2).Run(20, Waits.None(20), _ =>
        {
            var now = Interlocked.Increment(ref running);
            int seen;
            while ((seen = Volatile.Read(ref maximum)) < now)
            {
                Interlocked.CompareExchange(ref maximum, now, seen);
            }

            Thread.SpinWait(2000);
            Interlocked.Decrement(ref running);
        });

        Assert.That(maximum, Is.LessThanOrEqualTo(2));
    }
}

[TestFixture]
internal sealed class JobSchedulerExecutorTests
{
    [TearDown]
    public void TearDown()
    {
        World.SharedJobScheduler = null;
    }

    [Test]
    public void WithoutAScheduler_ExplainsWhatIsMissing()
    {
        World.SharedJobScheduler = null;

        var exception = Assert.Throws<InvalidOperationException>(() => JobSchedulerExecutor.Default.Run(2, Waits.None(2), _ => { }));

        Assert.That(exception!.Message, Does.Contain(nameof(World.SharedJobScheduler)));
    }

    [Test]
    public void NothingToRun_NeedsNoScheduler()
    {
        World.SharedJobScheduler = null;
        var called = false;

        JobSchedulerExecutor.Default.Run(0, Array.Empty<int[]>(), _ => called = true);

        Assert.That(called, Is.False);
    }

    [Test]
    public void Default_UsesTheSharedSchedulerAssignedLater()
    {
        var executor = JobSchedulerExecutor.Default;
        using var scheduler = new JobScheduler(2);
        World.SharedJobScheduler = scheduler;
        var calls = 0;

        executor.Run(8, Waits.None(8), _ => Interlocked.Increment(ref calls));

        Assert.That(calls, Is.EqualTo(8));
    }

    [Test]
    public void PassedScheduler_WinsOverTheSharedOne()
    {
        using var shared = new JobScheduler(2);
        using var own = new JobScheduler(2);
        World.SharedJobScheduler = shared;
        var threads = new HashSet<string?>();

        new JobSchedulerExecutor(own).Run(16, Waits.None(16), _ =>
        {
            lock (threads)
            {
                threads.Add(Thread.CurrentThread.Name);
            }
        });

        Assert.That(threads, Has.None.Matches<string?>(name => name is not null && name.Contains("shared")));
    }

    [Test]
    public void FailingCalls_DoNotStopTheOthers_AndAreThrownTogether()
    {
        using var scheduler = new JobScheduler(2);
        var finished = 0;

        var exception = Assert.Throws<AggregateException>(() => new JobSchedulerExecutor(scheduler).Run(4, Waits.None(4), index =>
        {
            if (index < 2)
            {
                throw new InvalidOperationException($"failed {index}");
            }

            Thread.Sleep(20);
            Interlocked.Increment(ref finished);
        }));

        Assert.That(exception!.InnerExceptions, Has.Count.EqualTo(2));
        Assert.That(finished, Is.EqualTo(2));
    }

    [Test]
    public void Running_DoesNotAllocateOnTheCallingThread()
    {
        using var scheduler = new JobScheduler(2);
        var executor = new JobSchedulerExecutor(scheduler);
        var waitsFor = new[] { Array.Empty<int>(), Array.Empty<int>(), new[] { 0 }, new[] { 0, 1 }, new[] { 3 } };
        Action<int> run = _ => { };

        for (var warmup = 0; warmup < 200; warmup++)
        {
            executor.Run(waitsFor.Length, waitsFor, run);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var round = 0; round < 1000; round++)
        {
            executor.Run(waitsFor.Length, waitsFor, run);
        }

        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.LessThan(4096));
    }
}
