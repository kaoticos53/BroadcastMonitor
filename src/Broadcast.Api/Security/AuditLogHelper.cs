using System.Security.Claims;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;

namespace Broadcast.Api.Security;

internal static class AuditLogHelper
{
    public static (string Actor, string Role) ResolveActor(HttpContext context)
    {
        var actor = context.User.FindFirstValue(ClaimTypes.Name);
        var role = context.User.FindFirstValue(ClaimTypes.Role);
        return (
            string.IsNullOrWhiteSpace(actor) ? "anonymous" : actor,
            string.IsNullOrWhiteSpace(role) ? "Unknown" : role);
    }

    public static Task RecordAsync(
        IAuditLogRepository repository,
        HttpContext context,
        TimeProvider timeProvider,
        string action,
        string targetId,
        string? details,
        bool succeeded,
        CancellationToken cancellationToken)
    {
        var (actor, role) = ResolveActor(context);
        return repository.AppendAsync(
            new AuditLogEntry(
                Id: 0,
                Timestamp: timeProvider.GetUtcNow(),
                Actor: actor,
                Role: role,
                Action: action,
                TargetId: targetId,
                Details: details,
                Succeeded: succeeded),
            cancellationToken);
    }
}
