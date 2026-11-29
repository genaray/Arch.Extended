using Arch.Extended.Inspector.Statistics;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class DurationHistogramTests
{
    [Test]
    public void IsEmptyInitially()
    {
        var histogram = new DurationHistogram();

        Assert.That(histogram.Count, Is.Zero);
        Assert.That(histogram.Min, Is.EqualTo(TimeSpan.Zero));
        Assert.That(histogram.Max, Is.EqualTo(TimeSpan.Zero));
        Assert.That(histogram.Mean, Is.EqualTo(TimeSpan.Zero));
        Assert.That(histogram.Percentile(0.95), Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public void TracksCountTotalMinMaxAndMean()
    {
        var histogram = new DurationHistogram();

        histogram.Add(TimeSpan.FromMilliseconds(1));
        histogram.Add(TimeSpan.FromMilliseconds(3));
        histogram.Add(TimeSpan.FromMilliseconds(8));

        Assert.That(histogram.Count, Is.EqualTo(3));
        Assert.That(histogram.Total, Is.EqualTo(TimeSpan.FromMilliseconds(12)));
        Assert.That(histogram.Min, Is.EqualTo(TimeSpan.FromMilliseconds(1)));
        Assert.That(histogram.Max, Is.EqualTo(TimeSpan.FromMilliseconds(8)));
        Assert.That(histogram.Mean, Is.EqualTo(TimeSpan.FromMilliseconds(4)));
    }

    [Test]
    public void EstimatesPercentilesWithinTheBucketResolution()
    {
        var histogram = new DurationHistogram();
        for (var microseconds = 1; microseconds <= 1000; microseconds++)
        {
            histogram.Add(TimeSpan.FromTicks(microseconds * 10));
        }

        AssertWithin(histogram.Percentile(0.50), TimeSpan.FromMicroseconds(500));
        AssertWithin(histogram.Percentile(0.95), TimeSpan.FromMicroseconds(950));
        AssertWithin(histogram.Percentile(0.99), TimeSpan.FromMicroseconds(990));
    }

    [Test]
    public void NeverEstimatesBeyondTheObservedRange()
    {
        var histogram = new DurationHistogram();
        histogram.Add(TimeSpan.FromMilliseconds(5));

        Assert.That(histogram.Percentile(0), Is.EqualTo(TimeSpan.FromMilliseconds(5)));
        Assert.That(histogram.Percentile(1), Is.EqualTo(TimeSpan.FromMilliseconds(5)));
        Assert.That(histogram.Percentile(7), Is.EqualTo(TimeSpan.FromMilliseconds(5)));
    }

    [Test]
    public void SeesASingleSlowOutlierInTheHighPercentiles()
    {
        var histogram = new DurationHistogram();
        for (var index = 0; index < 99; index++)
        {
            histogram.Add(TimeSpan.FromMilliseconds(1));
        }

        histogram.Add(TimeSpan.FromMilliseconds(100));

        AssertWithin(histogram.Percentile(0.50), TimeSpan.FromMilliseconds(1));
        AssertWithin(histogram.Percentile(1), TimeSpan.FromMilliseconds(100));
    }

    [Test]
    public void TreatsNegativeDurationsAsZero()
    {
        var histogram = new DurationHistogram();

        histogram.Add(TimeSpan.FromMilliseconds(-5));

        Assert.That(histogram.Count, Is.EqualTo(1));
        Assert.That(histogram.Max, Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public void CopesWithVeryLongDurations()
    {
        var histogram = new DurationHistogram();

        histogram.Add(TimeSpan.FromDays(300));

        Assert.That(histogram.Percentile(0.5), Is.EqualTo(TimeSpan.FromDays(300)));
    }

    [Test]
    public void ClearForgetsEverything()
    {
        var histogram = new DurationHistogram();
        histogram.Add(TimeSpan.FromMilliseconds(5));

        histogram.Clear();

        Assert.That(histogram.Count, Is.Zero);
        Assert.That(histogram.Percentile(0.5), Is.EqualTo(TimeSpan.Zero));
        Assert.That(histogram.Min, Is.EqualTo(TimeSpan.Zero));
    }

    private static void AssertWithin(TimeSpan actual, TimeSpan expected)
    {
        Assert.That(actual.TotalMilliseconds, Is.EqualTo(expected.TotalMilliseconds).Within(25).Percent, $"{actual} is not close to {expected}");
    }
}
