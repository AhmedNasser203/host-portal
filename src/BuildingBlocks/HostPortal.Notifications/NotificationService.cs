using HostPortal.Common.Contracts;
using HostPortal.Notifications.Channels;
using HostPortal.Tracing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HostPortal.Notifications;

/// <summary>Which channels a notification goes out on. Combine them, for example <c>InApp | Email</c>.</summary>
[Flags]
public enum NotificationChannels
{
    InApp = 1,
    Email = 2,
}

/// <summary>Who receives a notification. The email address is only needed for the email channel.</summary>
public sealed record NotificationRecipient(string UserId, string? Email = null);

/// <summary>The one entry point systems use to notify users.</summary>
public interface INotificationService
{
    Task SendAsync(NotificationRecipient recipient, string title, string message,
        NotificationChannels channels = NotificationChannels.InApp,
        string severity = NotificationSeverity.Info, string? link = null,
        CancellationToken cancellationToken = default);
}

/// <summary>One way of delivering a notification.</summary>
public interface INotificationChannel
{
    NotificationChannels Channel { get; }
    Task SendAsync(PortalNotification notification, NotificationRecipient recipient, CancellationToken cancellationToken);
}

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    /// <summary>This system's id, shown in the shell next to each notification.</summary>
    public string SourceSystem { get; set; } = string.Empty;

    /// <summary>Base address of the host portal, which owns the SignalR hub. Supports Aspire service names.</summary>
    public string HostUrl { get; set; } = string.Empty;

    public EmailOptions Email { get; set; } = new();
}

/// <summary>
/// Sends a notification on every requested channel. A failing channel is logged and does not stop the others,
/// because a notification is never worth failing the user's action for.
/// </summary>
internal sealed partial class NotificationService(
    IEnumerable<INotificationChannel> channels,
    IOptions<NotificationOptions> options,
    ILogger<NotificationService> logger) : INotificationService
{
    public async Task SendAsync(NotificationRecipient recipient, string title, string message,
        NotificationChannels requested = NotificationChannels.InApp,
        string severity = NotificationSeverity.Info, string? link = null,
        CancellationToken cancellationToken = default)
    {
        var notification = new PortalNotification
        {
            UserId = recipient.UserId,
            Title = title,
            Message = message,
            Severity = severity,
            Link = link,
            SourceSystem = options.Value.SourceSystem,
        };

        using var activity = PortalTelemetry.StartActivity("notification.send");
        activity?.SetTag("portal.notification.id", notification.Id);

        foreach (var channel in channels.Where(c => requested.HasFlag(c.Channel)))
        {
            try
            {
                await channel.SendAsync(notification, recipient, cancellationToken);
                PortalTelemetry.NotificationsSent.Add(1, new KeyValuePair<string, object?>("channel", channel.Channel.ToString()));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogChannelFailed(logger, ex, channel.Channel, notification.Id);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification channel {Channel} failed for notification {NotificationId}")]
    private static partial void LogChannelFailed(ILogger logger, Exception exception, NotificationChannels channel, Guid notificationId);
}
