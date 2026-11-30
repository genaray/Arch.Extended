using System.Diagnostics.Metrics;
using Arch.Extended.Inspector.Monitoring;

namespace Arch.Extended.Inspector.Tests;

internal sealed record Recorded(string Name, double Value, IReadOnlyDictionary<string, object?> Tags);

/// <summary>
///     Reads all instruments of the inspector once, like a metrics exporter would.
/// </summary>
internal static class MetricsCollector
{
    public static List<Recorded> Collect()
    {
        var recorded = new List<Recorded>();
        using var listener = new MeterListener();

        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == InspectorMeter.Name)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Record(recorded, instrument, value, tags));
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(recorded, instrument, value, tags));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(recorded, instrument, value, tags));
        listener.Start();
        listener.RecordObservableInstruments();

        return recorded;
    }

    private static void Record(List<Recorded> recorded, Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        recorded.Add(new Recorded(instrument.Name, value, tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value)));
    }
}
