using HostPortal.Audit;
using HostPortal.Common.Contracts;
using HostPortal.Common.Paging;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Host.Auth;
using HostPortal.Host.AuditStore;
using HostPortal.Notifications.Channels;

namespace HostPortal.Host.Endpoints;

/// <summary>
/// The API systems call as themselves (client credentials, scope <c>portal.internal</c>): the central audit store and
/// in-app notifications. Plus the admin view of the audit store.
/// </summary>
public static class InternalEndpoints
{
    public static IEndpointRouteBuilder MapInternalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var internalApi = endpoints.MapGroup("/internal").RequireAuthorization(PortalAuthSchemes.InternalPolicy);

        internalApi.MapPost("/audit/events", async (List<AuditEvent> events, IUserContext caller, CentralAuditStore store, CancellationToken ct) =>
        {
            // A service may only write events for its own system: client "system-a-service" writes "system-a".
            var clientId = caller.ClientId ?? caller.UserId ?? string.Empty;
            var system = clientId.EndsWith("-service", StringComparison.Ordinal) ? clientId[..^"-service".Length] : clientId;
            var foreign = events.Where(e => !string.Equals(e.SourceSystem, system, StringComparison.Ordinal)).Select(e => e.SourceSystem).Distinct().ToList();
            if (foreign.Count > 0)
                throw new ForbiddenException($"Client '{clientId}' cannot write audit events for: {string.Join(", ", foreign)}.");

            var stored = await store.IngestAsync(events, clientId, ct);
            return Results.Ok(new { received = events.Count, stored });
        });

        internalApi.MapPost("/notifications", async (PortalNotification notification, IInAppPublisher publisher, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(notification.UserId))
                throw new ValidationException(nameof(notification.UserId), "A notification needs a user id.");
            await publisher.PublishAsync(notification, ct);
            return Results.Accepted();
        });

        endpoints.MapGet("/api/audit", async ([AsParameters] AuditQuery query, CentralAuditStore store, CancellationToken ct) =>
        {
            PagedResult<AuditRecord> page = await store.QueryAsync(query, ct);
            return Results.Ok(page);
        }).RequireAuthorization(PortalAuthSchemes.AdminPolicy);

        return endpoints;
    }
}
