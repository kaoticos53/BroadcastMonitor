namespace Broadcast.Infrastructure.Snmp;

public sealed class SnmpTrapOptions
{
    public const string SectionName = "SnmpTraps";

    public bool Enabled { get; set; }
    public int Port { get; set; } = 162;
    public string BindAddress { get; set; } = "0.0.0.0";
    public string[]? AllowedCommunities { get; set; }
}
