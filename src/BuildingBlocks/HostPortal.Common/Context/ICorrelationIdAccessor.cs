namespace HostPortal.Common.Context;

/// <summary>
/// Gives the correlation id of the current request. One id follows a user action from the shell,
/// through the gateway, into every system it touches, and into logs, traces and audit events.
/// </summary>
public interface ICorrelationIdAccessor
{
    string? CorrelationId { get; }
}
