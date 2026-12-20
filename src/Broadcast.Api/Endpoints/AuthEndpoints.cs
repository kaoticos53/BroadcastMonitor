using System.Security.Claims;
using Broadcast.Api.Models;
using Broadcast.Api.Security;
using Broadcast.Contracts.Persistence;
using Broadcast.Core;
using Microsoft.Extensions.Options;

namespace Broadcast.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").AllowAnonymous();
        auth.MapPost("/login", LoginAsync);
        auth.MapGet("/me", GetCurrentUser);
        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        IOptions<AuthOptions> authOptions,
        JwtTokenService tokenService,
        IAuditLogRepository auditLogRepository,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var settings = authOptions.Value;
        if (!settings.Enabled)
        {
            var devToken = tokenService.IssueToken("anonymous", nameof(UserRole.Admin));
            return Results.Ok(new LoginResponse(devToken.Token, devToken.Username, devToken.Role, devToken.ExpiresAt));
        }

        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Results.Unauthorized();
        }

        var matched = settings.Users.FirstOrDefault(u =>
            string.Equals(u.Username, request.Username.Trim(), StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(u.Password) &&
            JwtTokenService.FixedTimeEquals(request.Password, u.Password));

        if (matched is null)
        {
            await auditLogRepository.AppendAsync(
                    new AuditLogEntry(
                        0,
                        timeProvider.GetUtcNow(),
                        request.Username.Trim(),
                        "Unknown",
                        "AUTH_LOGIN",
                        request.Username.Trim(),
                        "Invalid credentials",
                        Succeeded: false),
                    cancellationToken)
                .ConfigureAwait(false);
            return Results.Unauthorized();
        }

        var normalizedRole = BroadcastAuthHandler.NormalizeRole(matched.Role);
        var issued = tokenService.IssueToken(matched.Username, normalizedRole);

        await auditLogRepository.AppendAsync(
                new AuditLogEntry(
                    0,
                    timeProvider.GetUtcNow(),
                    issued.Username,
                    issued.Role,
                    "AUTH_LOGIN",
                    issued.Username,
                    "Issued JWT token",
                    Succeeded: true),
                cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(new LoginResponse(issued.Token, issued.Username, issued.Role, issued.ExpiresAt));
    }

    private static IResult GetCurrentUser(
        HttpContext context,
        IOptions<AuthOptions> authOptions)
    {
        var settings = authOptions.Value;
        if (!settings.Enabled)
        {
            return Results.Ok(new AuthStatusDto(false, true, "anonymous", nameof(UserRole.Admin)));
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var username = context.User.FindFirstValue(ClaimTypes.Name) ?? "unknown";
            var role = context.User.FindFirstValue(ClaimTypes.Role) ?? nameof(UserRole.Viewer);
            return Results.Ok(new AuthStatusDto(true, true, username, role));
        }

        return Results.Ok(new AuthStatusDto(true, false, null, null));
    }
}
