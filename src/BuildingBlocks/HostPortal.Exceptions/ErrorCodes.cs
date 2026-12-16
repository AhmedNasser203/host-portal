namespace HostPortal.Exceptions;

/// <summary>
/// Error codes shared by every system. The shell shows messages by code, so a code once released never changes.
/// Format: <c>AREA.REASON</c>. Systems add their own codes with their system prefix, for example <c>SYSTEM_A.ORDER_LOCKED</c>.
/// </summary>
public static class ErrorCodes
{
    public const string Unexpected = "PORTAL.UNEXPECTED";
    public const string Validation = "PORTAL.VALIDATION";
    public const string NotFound = "PORTAL.NOT_FOUND";
    public const string Conflict = "PORTAL.CONFLICT";
    public const string Unauthorized = "PORTAL.UNAUTHORIZED";
    public const string Forbidden = "PORTAL.FORBIDDEN";
    public const string BadRequest = "PORTAL.BAD_REQUEST";
    public const string DownstreamUnavailable = "PORTAL.DOWNSTREAM_UNAVAILABLE";
    public const string RequestCancelled = "PORTAL.REQUEST_CANCELLED";
}
