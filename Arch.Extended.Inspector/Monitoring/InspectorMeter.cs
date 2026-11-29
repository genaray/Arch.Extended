namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="InspectorMeter"/> class
///     names the <see cref="System.Diagnostics.Metrics.Meter"/> all instruments of the inspector belong to.
/// </summary>
public static class InspectorMeter
{
    /// <summary>
    ///     The name to subscribe to, for example in OpenTelemetry <c>AddMeter</c>.
    /// </summary>
    public const string Name = "Arch.Extended.Inspector";
}
