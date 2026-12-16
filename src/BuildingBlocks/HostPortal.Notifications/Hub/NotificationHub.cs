using HostPortal.Common.Contracts;
using HostPortal.Common.Security;
using HostPortal.Notifications.Channels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace HostPortal.Notifications.Hub;

/// <summary>The shell's live connection. Each user receives only their own notifications.</summary>
[Authorize]
public sealed class NotificationHub : Microsoft.AspNetCore.SignalR.Hub
{
    public const string Path = "/hubs/notifications";
    public const string ClientMethod = "notification";
}

/// <summary>SignalR addresses users by the OIDC <c>sub</c> claim, the same id every system uses.</summary>
public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User.FindFirst(PortalClaimTypes.Subject)?.Value;
}

/// <summary>Used inside the host portal: pushes straight to the hub.</summary>
public sealed class HubInAppPublisher(IHubContext<NotificationHub> hub) : IInAppPublisher
{
    public Task PublishAsync(PortalNotification notification, CancellationToken cancellationToken) =>
        hub.Clients.User(notification.UserId).SendAsync(NotificationHub.ClientMethod, notification, cancellationToken);
}
