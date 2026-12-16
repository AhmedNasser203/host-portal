using HostPortal.Caching;
using HostPortal.Common.Contracts;
using HostPortal.Common.Paging;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Notifications;
using LeaveRequests.Api.Application;
using LeaveRequests.Api.Data;
using LeaveRequests.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace LeaveRequests.Api;

public static class LeaveEndpoints
{
    public const string SystemId = "leave-requests";
    public const string UserRole = "leave-requests-user";
    public const string ApproverRole = "leave-requests-approver";
    public const string UserPolicy = "leave-user";
    public const string ApproverPolicy = "leave-approver";

    private static readonly string SummaryTag = CacheTags.System(SystemId) + ":summary";

    public static IEndpointRouteBuilder MapLeaveEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api").RequireAuthorization(UserPolicy);

        api.MapGet("/me", async (IUserContext user, LeaveService leave, TimeProvider clock, CancellationToken ct) => new
        {
            user.UserId,
            user.UserName,
            user.Email,
            isApprover = user.IsInRole(ApproverRole),
            balance = await leave.GetBalanceAsync(user.UserId!, clock.GetLocalNow().Year, ct),
        });

        api.MapGet("/requests/mine", async (int? page, int? pageSize, IUserContext user, LeaveDbContext db, CancellationToken ct) =>
        {
            var request = new PageRequest(page ?? 1, pageSize ?? 10);
            var query = db.Requests.AsNoTracking().Where(r => r.EmployeeId == user.UserId)
                .OrderByDescending(r => r.From).ThenByDescending(r => r.CreatedAtUtc);
            return await PageAsync(query, request, ct);
        });

        api.MapPost("/requests", async (SubmitLeaveRequest body, LeaveService leave, IUserContext user,
            INotificationService notifications, HybridCache cache, HttpContext http, CancellationToken ct) =>
        {
            var result = await leave.SubmitAsync(body, ct);
            if (result.IsFailure)
                return result.ToHttpResult(http);

            await cache.RemoveByTagAsync(SummaryTag, ct);
            var created = result.Value;
            await notifications.SendAsync(new NotificationRecipient(user.UserId!, user.Email), "Leave request sent",
                $"{created.Type} leave from {created.From:d MMM} to {created.To:d MMM} ({created.Days} days) is waiting for approval.",
                link: $"/#/{SystemId}", cancellationToken: ct);
            return Results.Created($"api/requests/{created.Id}", created);
        });

        api.MapPost("/requests/{id:guid}/cancel", async (Guid id, LeaveService leave, HybridCache cache, HttpContext http, CancellationToken ct) =>
        {
            var result = await leave.CancelAsync(id, ct);
            if (result.IsSuccess)
                await cache.RemoveByTagAsync(SummaryTag, ct);
            return result.ToHttpResult(http);
        });

        var approvals = api.MapGroup("/approvals").RequireAuthorization(ApproverPolicy);

        approvals.MapGet("/pending", async (int? page, int? pageSize, LeaveDbContext db, CancellationToken ct) =>
        {
            var request = new PageRequest(page ?? 1, pageSize ?? 10);
            var query = db.Requests.AsNoTracking().Where(r => r.Status == LeaveStatus.Pending)
                .OrderBy(r => r.From).ThenBy(r => r.CreatedAtUtc);
            return await PageAsync(query, request, ct);
        });

        approvals.MapGet("/summary", async (LeaveDbContext db, HybridCache cache, CancellationToken ct) =>
            await cache.GetOrCreateAsync(CacheKeys.For(SystemId, "summary"), async cancel =>
                {
                    var counts = await db.Requests.AsNoTracking().GroupBy(r => r.Status)
                        .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(cancel);
                    return Enum.GetValues<LeaveStatus>().ToDictionary(
                        s => s.ToString(), s => counts.FirstOrDefault(c => c.Status == s)?.Count ?? 0);
                },
                new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(5) },
                tags: [SummaryTag], cancellationToken: ct));

        approvals.MapPost("/{id:guid}/approve", (Guid id, DecisionRequest? body, LeaveService leave, INotificationService notifications,
            HybridCache cache, HttpContext http, CancellationToken ct) =>
            DecideAsync(id, approve: true, body?.Note, leave, notifications, cache, http, ct));

        approvals.MapPost("/{id:guid}/reject", (Guid id, DecisionRequest? body, LeaveService leave, INotificationService notifications,
            HybridCache cache, HttpContext http, CancellationToken ct) =>
            DecideAsync(id, approve: false, body?.Note, leave, notifications, cache, http, ct));

        return endpoints;
    }

    private static async Task<IResult> DecideAsync(Guid id, bool approve, string? note, LeaveService leave,
        INotificationService notifications, HybridCache cache, HttpContext http, CancellationToken ct)
    {
        var result = await leave.DecideAsync(id, approve, note, ct);
        if (result.IsFailure)
            return result.ToHttpResult(http);

        var request = result.Value;
        await cache.RemoveByTagAsync(SummaryTag, ct);

        // The employee hears about the decision in the portal and by email.
        var verdict = approve ? "approved" : "rejected";
        await notifications.SendAsync(new NotificationRecipient(request.EmployeeId, request.EmployeeEmail),
            $"Leave request {verdict}",
            $"Your {request.Type.ToString().ToLowerInvariant()} leave from {request.From:d MMM} to {request.To:d MMM} was {verdict} by {request.DecidedBy}."
                + (request.DecisionNote is null ? string.Empty : $" Note: {request.DecisionNote}"),
            NotificationChannels.InApp | NotificationChannels.Email,
            approve ? NotificationSeverity.Success : NotificationSeverity.Warning,
            link: $"/#/{SystemId}", cancellationToken: ct);

        return Results.Ok(LeaveRequestDto.Of(request));
    }

    private static async Task<PagedResult<LeaveRequestDto>> PageAsync(IQueryable<LeaveRequest> query, PageRequest request, CancellationToken ct)
    {
        var total = await query.LongCountAsync(ct);
        var items = await query.Skip(request.Skip).Take(request.PageSize).ToListAsync(ct);
        return new PagedResult<LeaveRequestDto>(items.Select(LeaveRequestDto.Of).ToList(), request.Page, request.PageSize, total);
    }
}
