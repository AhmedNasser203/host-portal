using System.Net.Http.Json;
using HostPortal.Common.Contracts;

namespace HostPortal.Notifications.Channels;

/// <summary>Delivers a notification to the user's open shell. How it gets to the hub depends on where the code runs.</summary>
public interface IInAppPublisher
{
    Task PublishAsync(PortalNotification notification, CancellationToken cancellationToken);
}

internal sealed class InAppNotificationChannel(IInAppPublisher publisher) : INotificationChannel
{
    public NotificationChannels Channel => NotificationChannels.InApp;

    public Task SendAsync(PortalNotification notification, NotificationRecipient recipient, CancellationToken cancellationToken) =>
        publisher.PublishAsync(notification, cancellationToken);
}

/// <summary>Used by systems: posts the notification to the host portal, which pushes it to the user's shell.</summary>
public sealed class HttpInAppPublisher(HttpClient httpClient) : IInAppPublisher
{
    public const string HttpClientName = "portal-notifications";
    public const string PublishPath = "/internal/notifications";

    public async Task PublishAsync(PortalNotification notification, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(PublishPath, notification, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
