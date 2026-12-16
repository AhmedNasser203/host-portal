using HostPortal.Audit;
using HostPortal.Common.Results;
using HostPortal.Common.Security;
using LeaveRequests.Api.Data;
using LeaveRequests.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LeaveRequests.Api.Application;

public sealed record SubmitLeaveRequest(string? Type, DateOnly? From, DateOnly? To, string? Reason);

public sealed record DecisionRequest(string? Note);

public sealed record LeaveRequestDto(
    Guid Id, string EmployeeName, string Type, DateOnly From, DateOnly To, int Days, string Reason,
    string Status, string? DecidedBy, string? DecisionNote, DateTime CreatedAtUtc)
{
    public static LeaveRequestDto Of(LeaveRequest r) => new(
        r.Id, r.EmployeeName, r.Type.ToString(), r.From, r.To, r.Days, r.Reason,
        r.Status.ToString(), r.DecidedBy, r.DecisionNote, r.CreatedAtUtc);
}

public sealed record BalanceDto(int Year, int Allowance, int Approved, int Pending, int Remaining);

/// <summary>Stable error codes for this system. The shell shows the message; clients branch on the code.</summary>
public static class LeaveErrors
{
    public static Error NotFound(Guid id) => Error.NotFound("LEAVE.NOT_FOUND", $"Leave request {id} does not exist.");
    public static Error NotPending => Error.Conflict("LEAVE.NOT_PENDING", "Only a pending request can be changed.");
    public static Error Overlaps => Error.Conflict("LEAVE.OVERLAPS", "You already have leave booked on some of these days.");
    public static Error NotEnoughBalance(int remaining) =>
        Error.Conflict("LEAVE.NOT_ENOUGH_BALANCE", $"You have {remaining} annual leave days left this year.");
    public static Error SelfApproval => Error.Forbidden("LEAVE.SELF_APPROVAL", "You cannot decide on your own request.");
    public static Error NotYours => Error.Forbidden("LEAVE.NOT_YOURS", "You can only cancel your own requests.");
}

/// <summary>
/// The leave rules. Expected failures come back as <see cref="Result"/> values; each change and its audit event are
/// saved by one <c>SaveChanges</c>.
/// </summary>
public sealed class LeaveService(
    LeaveDbContext db, IAuditLogger audit, IUserContext user, TimeProvider clock, IOptions<LeaveOptions> options)
{
    private readonly LeaveOptions _options = options.Value;

    private DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<Result<LeaveRequestDto>> SubmitAsync(SubmitLeaveRequest input, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.TryParse<LeaveType>(input.Type, ignoreCase: true, out var type) || !Enum.IsDefined(type))
            errors["type"] = ["Choose Annual, Sick or Unpaid."];
        if (input.From is null)
            errors["from"] = ["A start date is required."];
        if (input.To is null)
            errors["to"] = ["An end date is required."];
        var reason = input.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 3 or > 500)
            errors["reason"] = ["A reason of 3 to 500 characters is required."];

        var days = 0;
        if (input.From is { } from && input.To is { } to)
        {
            if (to < from)
                errors["to"] = ["The end date is before the start date."];
            else if (from < Today && type != LeaveType.Sick)
                errors["from"] = ["Only sick leave can start in the past."];
            else
            {
                days = LeaveCalendar.WorkingDays(from, to, _options.Weekend);
                if (days == 0)
                    errors["to"] = ["These dates are all weekend days."];
                else if (days > _options.MaxDaysPerRequest)
                    errors["to"] = [$"A request can cover at most {_options.MaxDaysPerRequest} working days."];
            }
        }

        if (errors.Count > 0)
            return Error.Validation("LEAVE.INVALID", "Some fields need attention.", errors);

        var start = input.From!.Value;
        var end = input.To!.Value;
        var me = user.UserId!;

        var overlaps = await db.Requests.AnyAsync(r => r.EmployeeId == me
            && (r.Status == LeaveStatus.Pending || r.Status == LeaveStatus.Approved)
            && r.From <= end && r.To >= start, ct);
        if (overlaps)
            return LeaveErrors.Overlaps;

        if (type == LeaveType.Annual)
        {
            var balance = await GetBalanceAsync(me, start.Year, ct);
            if (days > balance.Remaining)
                return LeaveErrors.NotEnoughBalance(balance.Remaining);
        }

        var request = new LeaveRequest
        {
            EmployeeId = me,
            EmployeeName = user.UserName ?? me,
            EmployeeEmail = user.Email,
            Type = type,
            From = start,
            To = end,
            Days = days,
            Reason = reason,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
        };
        db.Requests.Add(request);
        audit.Record("leave.submitted", "leave_request", request.Id.ToString(), data: new Dictionary<string, string?>
        {
            ["type"] = type.ToString(), ["from"] = start.ToString("O"), ["to"] = end.ToString("O"), ["days"] = days.ToString(),
        });
        await db.SaveChangesAsync(ct);
        return LeaveRequestDto.Of(request);
    }

    public async Task<Result<LeaveRequestDto>> CancelAsync(Guid id, CancellationToken ct)
    {
        var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null)
            return LeaveErrors.NotFound(id);
        if (request.EmployeeId != user.UserId)
            return LeaveErrors.NotYours;
        if (request.Status != LeaveStatus.Pending)
            return LeaveErrors.NotPending;

        request.Status = LeaveStatus.Cancelled;
        audit.Record("leave.cancelled", "leave_request", id.ToString());
        await db.SaveChangesAsync(ct);
        return LeaveRequestDto.Of(request);
    }

    public async Task<Result<LeaveRequest>> DecideAsync(Guid id, bool approve, string? note, CancellationToken ct)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (!approve && note is null)
            return Error.Validation("LEAVE.INVALID", "Some fields need attention.",
                new Dictionary<string, string[]> { ["note"] = ["Say why the request is rejected."] });
        if (note is { Length: > 500 })
            return Error.Validation("LEAVE.INVALID", "Some fields need attention.",
                new Dictionary<string, string[]> { ["note"] = ["Keep the note under 500 characters."] });

        var request = await db.Requests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null)
            return LeaveErrors.NotFound(id);
        if (request.EmployeeId == user.UserId)
            return LeaveErrors.SelfApproval;
        if (request.Status != LeaveStatus.Pending)
            return LeaveErrors.NotPending;

        request.Status = approve ? LeaveStatus.Approved : LeaveStatus.Rejected;
        request.DecidedBy = user.UserName;
        request.DecisionNote = note;
        request.DecidedAtUtc = clock.GetUtcNow().UtcDateTime;
        audit.Record(approve ? "leave.approved" : "leave.rejected", "leave_request", id.ToString(),
            data: new Dictionary<string, string?> { ["employeeId"] = request.EmployeeId, ["days"] = request.Days.ToString() });
        await db.SaveChangesAsync(ct);
        return request;
    }

    public async Task<BalanceDto> GetBalanceAsync(string employeeId, int year, CancellationToken ct)
    {
        var first = new DateOnly(year, 1, 1);
        var last = new DateOnly(year, 12, 31);
        var held = await db.Requests.AsNoTracking()
            .Where(r => r.EmployeeId == employeeId && r.Type == LeaveType.Annual && r.From >= first && r.From <= last
                && (r.Status == LeaveStatus.Pending || r.Status == LeaveStatus.Approved))
            .Select(r => new { r.Status, r.Days })
            .ToListAsync(ct);
        var approved = held.Where(r => r.Status == LeaveStatus.Approved).Sum(r => r.Days);
        var pending = held.Where(r => r.Status == LeaveStatus.Pending).Sum(r => r.Days);
        return new BalanceDto(year, _options.AnnualAllowanceDays, approved, pending,
            Math.Max(0, _options.AnnualAllowanceDays - approved - pending));
    }
}
