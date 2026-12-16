using System.Collections.Concurrent;
using HostPortal.Audit;
using HostPortal.Caching;
using HostPortal.Common.Contracts;
using HostPortal.Common.Paging;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Notifications;
using Microsoft.Extensions.Caching.Hybrid;

namespace SystemC.Api;

public sealed record Report(Guid Id, string Name, string RequestedBy, DateTimeOffset CreatedAt, int RowCount);

public sealed record GenerateReportRequest(string? Name);

/// <summary>A tiny in-memory report store. The point of System C is how it is called, not how it stores data.</summary>
public sealed class ReportStore
{
    private readonly ConcurrentDictionary<Guid, Report> _reports = new();

    public ReportStore(TimeProvider clock)
    {
        foreach (var name in new[] { "Monthly sales", "Open tickets", "Stock levels" })
        {
            var report = new Report(Guid.CreateVersion7(), name, "seed", clock.GetUtcNow().AddDays(-1), Random.Shared.Next(50, 500));
            _reports[report.Id] = report;
        }
    }

    public IEnumerable<Report> All => _reports.Values.OrderByDescending(r => r.CreatedAt);
    public Report? Find(Guid id) => _reports.GetValueOrDefault(id);
    public void Add(Report report) => _reports[report.Id] = report;
}

public static class ReportEndpoints
{
    public const string SystemId = "system-c";

    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization(Program.UserPolicy);

        api.MapGet("/me", (IUserContext user, HttpContext http) => new
        {
            userId = user.UserId,
            userName = user.UserName,
            callerClient = http.User.FindFirst(PortalClaimTypes.ClientId)?.Value,
            signedInWith = "API key added by the portal gateway",
        });

        api.MapGet("/reports", async ([AsParameters] PageRequest request, ReportStore store, HybridCache cache, CancellationToken ct) =>
            await cache.GetOrCreateAsync(
                CacheKeys.For(SystemId, "reports", request.Page.ToString(), request.PageSize.ToString()),
                _ => ValueTask.FromResult(store.All.ToPagedResult(request)),
                tags: [CacheTags.System(SystemId)],
                cancellationToken: ct));

        api.MapGet("/reports/{id:guid}", (Guid id, ReportStore store) =>
            store.Find(id) ?? throw new NotFoundException($"Report {id} does not exist.", "SYSTEM_C.REPORT_NOT_FOUND"));

        api.MapPost("/reports", async (GenerateReportRequest body, ReportStore store, IUserContext user, IAuditLogger audit,
            INotificationService notifications, HybridCache cache, TimeProvider clock, CancellationToken ct) =>
        {
            var name = body.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 100)
                throw new ValidationException(new Dictionary<string, string[]> { ["name"] = ["A name of 1 to 100 characters is required."] });

            var report = new Report(Guid.CreateVersion7(), name, user.UserName ?? user.UserId ?? "unknown", clock.GetUtcNow(), Random.Shared.Next(10, 1000));
            store.Add(report);

            await audit.WriteAsync("report.generated", "report", report.Id.ToString(),
                data: new Dictionary<string, string?> { ["name"] = report.Name, ["rows"] = report.RowCount.ToString() },
                cancellationToken: ct);
            await cache.RemoveByTagAsync(CacheTags.System(SystemId), ct);

            if (user.UserId is not null)
            {
                await notifications.SendAsync(new NotificationRecipient(user.UserId, user.Email), "Report ready",
                    $"{report.Name} is ready with {report.RowCount} rows.", severity: NotificationSeverity.Success,
                    link: "/systems/system-c/", cancellationToken: ct);
            }

            return Results.Created($"/api/reports/{report.Id}", report);
        });
    }
}
