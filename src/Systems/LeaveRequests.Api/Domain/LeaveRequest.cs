namespace LeaveRequests.Api.Domain;

public enum LeaveType { Annual, Sick, Unpaid }

public enum LeaveStatus { Pending, Approved, Rejected, Cancelled }

public sealed class LeaveRequest
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string EmployeeId { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public string? EmployeeEmail { get; set; }
    public LeaveType Type { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }

    /// <summary>Working days taken, weekends excluded.</summary>
    public int Days { get; set; }

    public string Reason { get; set; } = string.Empty;
    public LeaveStatus Status { get; set; } = LeaveStatus.Pending;
    public string? DecidedBy { get; set; }
    public string? DecisionNote { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? DecidedAtUtc { get; set; }

    /// <summary>Pending and approved requests hold days; rejected and cancelled ones do not.</summary>
    public bool HoldsDays => Status is LeaveStatus.Pending or LeaveStatus.Approved;
}

/// <summary>The rules this organisation runs leave by. Bound from the <c>Leave</c> configuration section.</summary>
public sealed class LeaveOptions
{
    public const string SectionName = "Leave";

    public int AnnualAllowanceDays { get; set; } = 21;
    public int MaxDaysPerRequest { get; set; } = 30;
    public List<DayOfWeek> Weekend { get; set; } = [DayOfWeek.Friday, DayOfWeek.Saturday];
}

public static class LeaveCalendar
{
    /// <summary>Counts working days from <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    public static int WorkingDays(DateOnly from, DateOnly to, IReadOnlyCollection<DayOfWeek> weekend)
    {
        var days = 0;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (!weekend.Contains(day.DayOfWeek))
                days++;
        }
        return days;
    }
}
