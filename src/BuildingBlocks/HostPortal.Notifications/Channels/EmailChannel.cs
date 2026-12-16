using HostPortal.Common.Contracts;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace HostPortal.Notifications.Channels;

public sealed class EmailOptions
{
    /// <summary>SMTP server. Leave empty to only log emails (the default for local development).</summary>
    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@host-portal.local";
    public string FromName { get; set; } = "Host portal";
}

public sealed record EmailMessage(string To, string Subject, string TextBody);

/// <summary>Sends an email. Swap the implementation to use a provider's API instead of SMTP.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

internal sealed partial class EmailNotificationChannel(IEmailSender sender, ILogger<EmailNotificationChannel> logger) : INotificationChannel
{
    public NotificationChannels Channel => NotificationChannels.Email;

    public async Task SendAsync(PortalNotification notification, NotificationRecipient recipient, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(recipient.Email))
        {
            LogNoAddress(logger, notification.Id);
            return;
        }

        var body = notification.Message + (notification.Link is null ? string.Empty : $"\n\nOpen in the portal: {notification.Link}");
        await sender.SendAsync(new EmailMessage(recipient.Email, notification.Title, body), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipped email for notification {NotificationId}: the recipient has no email address")]
    private static partial void LogNoAddress(ILogger logger, Guid notificationId);
}

/// <summary>Sends through an SMTP server with MailKit.</summary>
public sealed class SmtpEmailSender(IOptions<NotificationOptions> options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var settings = options.Value.Email;
        if (string.IsNullOrWhiteSpace(settings.SmtpHost))
            throw new InvalidOperationException("Notifications:Email:SmtpHost is not configured.");

        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(settings.FromName, settings.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new TextPart("plain") { Text = message.TextBody };

        using var client = new SmtpClient();
        await client.ConnectAsync(settings.SmtpHost, settings.SmtpPort,
            settings.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto, cancellationToken);
        if (!string.IsNullOrEmpty(settings.UserName))
            await client.AuthenticateAsync(settings.UserName, settings.Password ?? string.Empty, cancellationToken);
        await client.SendAsync(mime, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}

/// <summary>Writes the email to the log instead of sending it. Used when no SMTP server is configured.</summary>
public sealed partial class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        LogEmail(logger, message.Subject);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Email not sent (no SMTP server configured): {Subject}")]
    private static partial void LogEmail(ILogger logger, string subject);
}
