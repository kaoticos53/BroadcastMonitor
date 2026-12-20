using System.Security.Claims;
using System.Text.Encodings.Web;
using Broadcast.Core;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Broadcast.Api.Security;

public sealed class BroadcastAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<AuthOptions> authOptions,
    JwtTokenService tokenService)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var settings = authOptions.Value;

        if (!settings.Enabled)
        {
            return Task.FromResult(AuthenticateResult.Success(CreateTicket("anonymous", nameof(UserRole.Admin))));
        }

        string? bearerToken = null;
        if (Request.Headers.TryGetValue("Authorization", out var authHeader))
        {
            var raw = authHeader.ToString();
            if (raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                bearerToken = raw["Bearer ".Length..].Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(bearerToken) &&
            Request.Query.TryGetValue("access_token", out var queryToken))
        {
            bearerToken = queryToken.ToString().Trim();
        }

        if (!string.IsNullOrWhiteSpace(bearerToken))
        {
            var claims = tokenService.ValidateToken(bearerToken);
            if (claims is null)
            {
                return Task.FromResult(AuthenticateResult.Fail("Invalid or expired bearer token."));
            }

            return Task.FromResult(AuthenticateResult.Success(CreateTicket(claims.Username, claims.Role)));
        }

        if (Request.Headers.TryGetValue(BroadcastAuthDefaults.ApiKeyHeader, out var apiKeyHeader))
        {
            var providedKey = apiKeyHeader.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(providedKey))
            {
                foreach (var configured in settings.ApiKeys)
                {
                    if (!string.IsNullOrWhiteSpace(configured.Key) &&
                        JwtTokenService.FixedTimeEquals(providedKey, configured.Key))
                    {
                        var actor = string.IsNullOrWhiteSpace(configured.Name) ? "api-key" : configured.Name;
                        var role = NormalizeRole(configured.Role);
                        return Task.FromResult(AuthenticateResult.Success(CreateTicket(actor, role)));
                    }
                }

                return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));
            }
        }

        return Task.FromResult(AuthenticateResult.NoResult());
    }

    private AuthenticationTicket CreateTicket(string username, string role)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, NormalizeRole(role))
        };

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        return new AuthenticationTicket(principal, Scheme.Name);
    }

    internal static string NormalizeRole(string? role) =>
        Enum.TryParse<UserRole>(role, ignoreCase: true, out var parsed)
            ? parsed.ToString()
            : nameof(UserRole.Viewer);
}
