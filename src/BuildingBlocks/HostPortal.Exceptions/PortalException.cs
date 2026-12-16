using System.Net;
using HostPortal.Common.Results;

namespace HostPortal.Exceptions;

/// <summary>
/// Base type for expected failures. The exception handler turns it into a ProblemDetails response
/// with its <see cref="Code"/> and <see cref="StatusCode"/>. Anything else becomes a 500 with <see cref="ErrorCodes.Unexpected"/>.
/// </summary>
public class PortalException(string code, string message, HttpStatusCode statusCode = HttpStatusCode.BadRequest, Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;
    public HttpStatusCode StatusCode { get; } = statusCode;

    /// <summary>Field level errors, shown next to inputs by the shell.</summary>
    public IReadOnlyDictionary<string, string[]>? Details { get; init; }

    /// <summary>Raises the error carried by a failed <see cref="Result"/>.</summary>
    public static PortalException FromError(Error error) => new(error.Code, error.Message, error.Type.ToStatusCode())
    {
        Details = error.Details,
    };
}

public sealed class NotFoundException(string message, string code = ErrorCodes.NotFound)
    : PortalException(code, message, HttpStatusCode.NotFound);

public sealed class ConflictException(string message, string code = ErrorCodes.Conflict)
    : PortalException(code, message, HttpStatusCode.Conflict);

public sealed class ForbiddenException(string message = "You do not have access to this resource.", string code = ErrorCodes.Forbidden)
    : PortalException(code, message, HttpStatusCode.Forbidden);

public sealed class ValidationException : PortalException
{
    public ValidationException(IReadOnlyDictionary<string, string[]> errors, string message = "One or more fields are invalid.")
        : base(ErrorCodes.Validation, message, HttpStatusCode.BadRequest)
    {
        Details = errors;
    }

    public ValidationException(string field, string error) : this(new Dictionary<string, string[]> { [field] = [error] })
    {
    }
}

public static class ErrorTypeExtensions
{
    public static HttpStatusCode ToStatusCode(this ErrorType type) => type switch
    {
        ErrorType.Validation => HttpStatusCode.BadRequest,
        ErrorType.NotFound => HttpStatusCode.NotFound,
        ErrorType.Conflict => HttpStatusCode.Conflict,
        ErrorType.Unauthorized => HttpStatusCode.Unauthorized,
        ErrorType.Forbidden => HttpStatusCode.Forbidden,
        _ => HttpStatusCode.UnprocessableEntity,
    };
}
