namespace Broadcast.Core;

public enum UserRole
{
    Viewer = 0,
    Operator = 1,
    Admin = 2
}

public sealed record AuditLogEntry(
    long Id,
    DateTimeOffset Timestamp,
    string Actor,
    string Role,
    string Action,
    string TargetId,
    string? Details,
    bool Succeeded);
