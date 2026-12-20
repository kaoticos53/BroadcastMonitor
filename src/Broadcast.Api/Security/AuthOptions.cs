using Broadcast.Core;

namespace Broadcast.Api.Security;

public static class BroadcastAuthDefaults
{
    public const string Scheme = "BroadcastAuth";
    public const string ApiKeyHeader = "X-Api-Key";
}

public static class BroadcastPolicies
{
    public const string Viewer = nameof(UserRole.Viewer);
    public const string Operator = nameof(UserRole.Operator);
    public const string Admin = nameof(UserRole.Admin);
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public bool Enabled { get; set; }
    public string SigningKey { get; set; } = string.Empty;
    public int TokenLifetimeMinutes { get; set; } = 480;
    public List<AuthUserOption> Users { get; set; } = [];
    public List<AuthApiKeyOption> ApiKeys { get; set; } = [];
}

public sealed class AuthUserOption
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Role { get; set; } = nameof(UserRole.Viewer);
}

public sealed class AuthApiKeyOption
{
    public string Name { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Role { get; set; } = nameof(UserRole.Operator);
}
