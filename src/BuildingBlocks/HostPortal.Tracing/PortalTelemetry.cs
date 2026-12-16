using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace HostPortal.Tracing;

/// <summary>
/// The portal's own activity source and meter. Shared packages (audit, notifications, caching, gateway) start
/// spans from here, so one trace shows the whole path of a user action. Systems can start their own spans too.
/// </summary>
public static class PortalTelemetry
{
    public const string SourceName = "HostPortal";

    public static readonly ActivitySource ActivitySource = new(SourceName, "1.0.0");
    public static readonly Meter Meter = new(SourceName, "1.0.0");

    public static readonly Counter<long> AuditEventsWritten =
        Meter.CreateCounter<long>("portal.audit.events_written", description: "Audit events written to the outbox");
    public static readonly Counter<long> AuditEventsDispatched =
        Meter.CreateCounter<long>("portal.audit.events_dispatched", description: "Audit events delivered to the central store");
    public static readonly Counter<long> NotificationsSent =
        Meter.CreateCounter<long>("portal.notifications.sent", description: "Notifications sent, by channel");
    public static readonly Counter<long> GatewayTokenExchanges =
        Meter.CreateCounter<long>("portal.gateway.token_exchanges", description: "Tokens exchanged by the gateway for a system");

    /// <summary>Starts a span named <paramref name="name"/> if anyone is listening.</summary>
    public static Activity? StartActivity(string name, ActivityKind kind = ActivityKind.Internal) =>
        ActivitySource.StartActivity(name, kind);
}
