using HostPortal.Notifications.Channels;
using HostPortal.Notifications.Hub;
using HostPortal.Security;
using HostPortal.Security.ServiceTokens;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace HostPortal.Notifications;

public static class NotificationsExtensions
{
    /// <summary>
    /// Registers <see cref="INotificationService"/> with the in-app and email channels. In-app notifications are
    /// posted to the host portal at <c>Notifications:HostUrl</c> with a service token. Email goes through SMTP when
    /// <c>Notifications:Email:SmtpHost</c> is set and is only logged otherwise.
    /// </summary>
    public static IHostApplicationBuilder AddPortalNotifications(this IHostApplicationBuilder builder, string systemName)
    {
        var section = builder.Configuration.GetSection(NotificationOptions.SectionName);
        builder.Services.AddOptions<NotificationOptions>()
            .Bind(section)
            .PostConfigure(o => o.SourceSystem = string.IsNullOrEmpty(o.SourceSystem) ? systemName : o.SourceSystem);

        builder.Services.TryAddScoped<INotificationService, NotificationService>();
        builder.Services.AddScoped<INotificationChannel, InAppNotificationChannel>();
        builder.Services.AddScoped<INotificationChannel, EmailNotificationChannel>();

        if (string.IsNullOrWhiteSpace(section["Email:SmtpHost"]))
            builder.Services.TryAddSingleton<IEmailSender, LoggingEmailSender>();
        else
            builder.Services.TryAddSingleton<IEmailSender, SmtpEmailSender>();

        builder.Services.AddPortalServiceTokens(builder.Configuration);
        builder.Services.AddHttpClient<IInAppPublisher, HttpInAppPublisher>(HttpInAppPublisher.HttpClientName, client =>
            {
                var url = section[nameof(NotificationOptions.HostUrl)];
                if (!string.IsNullOrEmpty(url))
                    client.BaseAddress = new Uri(url);
            })
            .AddHttpMessageHandler<ServiceTokenHandler>();

        return builder;
    }

    /// <summary>For the host portal only: hosts the SignalR hub and publishes in-app notifications to it directly.</summary>
    public static IHostApplicationBuilder AddPortalNotificationHub(this IHostApplicationBuilder builder)
    {
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<IUserIdProvider, SubjectUserIdProvider>();
        builder.Services.Replace(ServiceDescriptor.Scoped<IInAppPublisher, HubInAppPublisher>());
        return builder;
    }

    public static IEndpointConventionBuilder MapPortalNotificationHub(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapHub<NotificationHub>(NotificationHub.Path);
}
