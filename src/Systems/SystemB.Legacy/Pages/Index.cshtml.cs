using HostPortal.Audit;
using HostPortal.Common.Contracts;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Notifications;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using SystemB.Legacy.Data;
using SystemB.Legacy.Legacy;

namespace SystemB.Legacy.Pages;

public sealed class IndexModel(LegacyDbContext db, IAuditLogger audit, INotificationService notifications, IUserContext user) : PageModel
{
    public string AccountNumber => User.FindFirst(LegacyClaimTypes.AccountNumber)?.Value ?? "?";
    public string? SignedInVia => User.FindFirst(LegacyClaimTypes.SignedInVia)?.Value;
    public IReadOnlyList<ArchiveRecord> Records { get; private set; } = [];

    [TempData]
    public string? Message { get; set; }

    public async Task OnGetAsync(CancellationToken ct) =>
        Records = await db.Records.Where(r => r.OwnerAccount == AccountNumber).OrderBy(r => r.Id).ToListAsync(ct);

    public async Task<IActionResult> OnPostArchiveAsync(int id, CancellationToken ct)
    {
        var record = await db.Records.FirstOrDefaultAsync(r => r.Id == id && r.OwnerAccount == AccountNumber, ct)
            ?? throw new NotFoundException($"Record {id} does not exist.", "SYSTEM_B.RECORD_NOT_FOUND");

        record.IsArchived = true;
        audit.Record("record.archived", "record", id.ToString(),
            data: new Dictionary<string, string?> { ["legacyAccount"] = AccountNumber });
        await db.SaveChangesAsync(ct);

        // Only portal users have a shell to receive in-app notifications.
        if (SignedInVia == "portal" && user.UserId is not null)
        {
            await notifications.SendAsync(new NotificationRecipient(user.UserId, user.Email),
                "Record archived", $"{record.Title} was archived in System B.", severity: NotificationSeverity.Info, cancellationToken: ct);
        }

        Message = $"{record.Title} archived.";
        return RedirectToPage();
    }
}
