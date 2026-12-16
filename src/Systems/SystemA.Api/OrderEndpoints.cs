using HostPortal.Audit;
using HostPortal.Caching;
using HostPortal.Common.Paging;
using HostPortal.Common.Results;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using SystemA.Api.Data;

namespace SystemA.Api;

public sealed record OrderDto(int Id, string Customer, decimal Amount, string Status, string? ApprovedBy);

/// <summary>System A's API. It shows each shared package in use: paging, caching, Result, errors, audit and notifications.</summary>
public static class OrderEndpoints
{
    public const string SystemId = "system-a";
    private static readonly string OrdersTag = CacheTags.System(SystemId) + ":orders";

    public static class Errors
    {
        public static Error AlreadyApproved(int id) =>
            Error.Conflict("SYSTEM_A.ORDER_ALREADY_APPROVED", $"Order {id} is already approved.");
    }

    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/api").RequireAuthorization(Program.UserPolicy);

        api.MapGet("/me", (IUserContext user) => new
        {
            user.UserId, user.UserName, user.Email, user.Roles, user.ClientId,
            signedInWith = "OIDC access token (exchanged by the gateway, audience system-a)",
        });

        api.MapGet("/orders", async (int? page, int? pageSize, OrdersDbContext db, HybridCache cache, CancellationToken ct) =>
        {
            var request = new PageRequest(page ?? 1, pageSize ?? PageRequest.DefaultPageSize);
            return await cache.GetOrCreateAsync(
                CacheKeys.For(SystemId, "orders", request.Page.ToString(), request.PageSize.ToString()),
                async cancel =>
                {
                    var query = db.Orders.AsNoTracking().OrderBy(o => o.Id);
                    var total = await query.LongCountAsync(cancel);
                    var items = await query.Skip(request.Skip).Take(request.PageSize)
                        .Select(o => new OrderDto(o.Id, o.Customer, o.Amount, o.Status, o.ApprovedBy))
                        .ToListAsync(cancel);
                    return new PagedResult<OrderDto>(items, request.Page, request.PageSize, total);
                },
                new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(2), LocalCacheExpiration = TimeSpan.FromSeconds(30) },
                tags: [OrdersTag],
                cancellationToken: ct);
        });

        api.MapGet("/orders/{id:int}", async (int id, OrdersDbContext db, CancellationToken ct) =>
        {
            var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, ct)
                ?? throw new NotFoundException($"Order {id} does not exist.", "SYSTEM_A.ORDER_NOT_FOUND");
            return new OrderDto(order.Id, order.Customer, order.Amount, order.Status, order.ApprovedBy);
        });

        api.MapPost("/orders/{id:int}/approve", async (int id, HttpContext http, OrdersDbContext db, IAuditLogger audit,
            INotificationService notifications, IUserContext user, HybridCache cache, CancellationToken ct) =>
        {
            var result = await ApproveAsync(id, db, audit, user, ct);
            if (result.IsSuccess)
            {
                await cache.RemoveByTagAsync(OrdersTag, ct);
                await notifications.SendAsync(new NotificationRecipient(user.UserId!, user.Email),
                    "Order approved", $"Order {id} for {result.Value.Customer} is approved.",
                    severity: HostPortal.Common.Contracts.NotificationSeverity.Success,
                    link: $"/#/{SystemId}", cancellationToken: ct);
            }
            return result.ToHttpResult(http);
        });

        return endpoints;
    }

    /// <summary>Business rule in Result style: an expected failure is a value, not an exception.</summary>
    public static async Task<Result<OrderDto>> ApproveAsync(int id, OrdersDbContext db, IAuditLogger audit, IUserContext user, CancellationToken ct)
    {
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
            return Error.NotFound("SYSTEM_A.ORDER_NOT_FOUND", $"Order {id} does not exist.");
        if (order.Status == OrderStatus.Approved)
            return Errors.AlreadyApproved(id);

        order.Status = OrderStatus.Approved;
        order.ApprovedBy = user.UserName;

        // Saved by the same SaveChanges as the order: both or neither.
        audit.Record("order.approved", "order", id.ToString(), data: new Dictionary<string, string?>
        {
            ["amount"] = order.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        await db.SaveChangesAsync(ct);

        return new OrderDto(order.Id, order.Customer, order.Amount, order.Status, order.ApprovedBy);
    }
}
