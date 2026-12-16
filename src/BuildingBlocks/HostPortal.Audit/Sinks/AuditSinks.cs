using System.Net.Http.Json;

namespace HostPortal.Audit;

/// <summary>Where the dispatcher delivers audit events. The central store must accept the same event twice without duplicating it.</summary>
public interface IAuditSink
{
    Task SendAsync(IReadOnlyList<AuditEvent> events, CancellationToken cancellationToken);
}

/// <summary>Sends audit events to the host portal's central audit store over HTTP, as the system itself.</summary>
public sealed class HttpAuditSink(HttpClient httpClient) : IAuditSink
{
    public const string HttpClientName = "portal-audit";
    public const string IngestPath = "/internal/audit/events";

    public async Task SendAsync(IReadOnlyList<AuditEvent> events, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(IngestPath, events, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
