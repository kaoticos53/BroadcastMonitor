using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Broadcast.Protocols.Snmp;
using Broadcast.Simulators.Profiles;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

namespace Broadcast.Simulators;

/// <summary>
/// Declarative SNMPv2c Agent + Trap sender driven strictly by /profiles/*.json via SnmpProfileParser.
/// Contains zero literal SNMP OIDs in C#.
/// </summary>
public sealed class SnmpAgentSimulator : IAsyncDisposable
{
    public const int DefaultSimulatedPort = 16100;

    private readonly IPAddress _bindAddress;
    private readonly string _community;
    private readonly string _profilePath;
    private readonly SnmpProfile _profile;
    private readonly string _trapTargetHost;
    private readonly int _trapTargetPort;
    private readonly int _walkRowCount;

    private readonly object _stateLock = new();
    private readonly List<MibEntry> _mibEntries = [];
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private int _boundPort;
    private int _trapRequestId;
    private int _requestCount;
    private DateTimeOffset? _lastRequestAt;
    private UdpClient? _udpClient;
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private int _disposed;

    public SnmpAgentSimulator(
        SnmpProfileOptions? options = null,
        int port = DefaultSimulatedPort,
        IPAddress? bindAddress = null,
        FaultInjectionOptions? faults = null)
    {
        options ??= new SnmpProfileOptions();
        if (port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        _boundPort = port;
        _bindAddress = bindAddress ?? IPAddress.Loopback;
        _community = string.IsNullOrWhiteSpace(options.Community) ? "public" : options.Community.Trim();
        _trapTargetHost = string.IsNullOrWhiteSpace(options.TrapTargetHost) ? "127.0.0.1" : options.TrapTargetHost.Trim();
        _trapTargetPort = options.TrapTargetPort is > 0 and <= 65535 ? options.TrapTargetPort : 162;
        _walkRowCount = Math.Clamp(options.WalkRowCount, 1, 64);
        Faults = new FaultInjector(faults);

        var (resolvedPath, profile) = LoadProfile(options);
        _profilePath = resolvedPath;
        _profile = profile;

        SeedMibFromProfile(options.InitialValues);
    }

    public FaultInjector Faults { get; }
    public ProtocolWireLog WireLog { get; } = new();
    public IPAddress BindAddress => _bindAddress;
    public int Port => Volatile.Read(ref _boundPort);
    public bool IsListening => _udpClient is not null;
    public int ConnectedClientCount => 0;

    public object GetStateSnapshot()
    {
        lock (_stateLock)
        {
            return new
            {
                protocol = "Snmp",
                profileId = _profile.ProfileId,
                profileName = _profile.Name,
                profilePath = Path.GetFileName(_profilePath),
                community = _community,
                trapTargetHost = _trapTargetHost,
                trapTargetPort = _trapTargetPort,
                requestCount = _requestCount,
                lastRequestAt = _lastRequestAt,
                metrics = _mibEntries
                    .Select(e => new
                    {
                        id = e.MetricId,
                        name = e.Name,
                        oid = e.Oid,
                        index = e.RowIndex,
                        dataType = e.DataType.ToString(),
                        unit = e.Unit,
                        value = ExtractPrimitiveValue(e.Data)
                    })
                    .ToArray(),
                traps = _profile.EffectiveTraps
                    .Select(t => new
                    {
                        trapOid = t.TrapOid,
                        alarmCode = t.AlarmCode,
                        severity = t.Severity.ToString(),
                        messageTemplate = t.MessageTemplate
                    })
                    .ToArray(),
                faults = Faults.GetSnapshot()
            };
        }
    }

    public void SetMetricValue(string metricIdOrOid, object value, int? index = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(metricIdOrOid);
        ArgumentNullException.ThrowIfNull(value);

        var target = metricIdOrOid.Trim();
        lock (_stateLock)
        {
            var entry = _mibEntries.FirstOrDefault(e =>
                (string.Equals(e.MetricId, target, StringComparison.OrdinalIgnoreCase) && (!index.HasValue || e.RowIndex == index.Value)) ||
                string.Equals(e.Oid, target, StringComparison.Ordinal));

            if (entry is null)
            {
                throw new ArgumentException($"Metric or OID '{metricIdOrOid}' not found in profile '{_profile.ProfileId}'.", nameof(metricIdOrOid));
            }

            entry.Data = ToSnmpData(value, entry.DataType);
            WireLog.Record("SYS", "front-panel", $"Set SNMP {entry.MetricId} ({entry.Oid}) = {value}");
        }
    }

    public async Task SendTrapAsync(
        string trapIdOrCode,
        IReadOnlyDictionary<string, string>? varbindValues = null,
        string? targetHost = null,
        int? targetPort = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(trapIdOrCode);
        var key = trapIdOrCode.Trim();

        var trapDef = _profile.EffectiveTraps.FirstOrDefault(t =>
            string.Equals(t.AlarmCode, key, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t.TrapOid, key, StringComparison.Ordinal));

        if (trapDef is null)
        {
            throw new ArgumentException($"Trap '{trapIdOrCode}' not found in profile '{_profile.ProfileId}'.", nameof(trapIdOrCode));
        }

        var variables = new List<Variable>();
        if (trapDef.VarbindMappings is not null)
        {
            foreach (var vb in trapDef.VarbindMappings)
            {
                ISnmpData data;
                if (varbindValues is not null &&
                    (varbindValues.TryGetValue(vb.Name, out var custom) || varbindValues.TryGetValue(vb.Oid, out custom)))
                {
                    data = int.TryParse(custom, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)
                        ? new Integer32(i)
                        : new OctetString(custom);
                }
                else
                {
                    data = new Integer32(1);
                }

                variables.Add(new Variable(new ObjectIdentifier(vb.Oid), data));
            }
        }

        var host = string.IsNullOrWhiteSpace(targetHost) ? _trapTargetHost : targetHost.Trim();
        var port = targetPort is > 0 and <= 65535 ? targetPort.Value : _trapTargetPort;
        var address = await ResolveAddressAsync(host, cancellationToken).ConfigureAwait(false);
        var destination = new IPEndPoint(address, port);

        var reqId = Interlocked.Increment(ref _trapRequestId);
        var trap = new TrapV2Message(
            requestId: reqId,
            version: VersionCode.V2,
            community: new OctetString(_community),
            enterprise: new ObjectIdentifier(trapDef.TrapOid),
            time: 0,
            variables: variables);

        var bytes = trap.ToBytes();
        using var sender = new UdpClient(destination.AddressFamily);
        await sender.SendAsync(bytes, destination, cancellationToken).ConfigureAwait(false);

        WireLog.Record("TX", destination.ToString(), $"TRAP {trapDef.AlarmCode} ({trapDef.TrapOid})", ProtocolWireLog.FormatHexPreview(bytes));
    }

    public async Task StartListeningAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
            if (_udpClient is not null)
            {
                return;
            }

            var udp = new UdpClient(new IPEndPoint(_bindAddress, _boundPort));
            _boundPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
            _udpClient = udp;
            _loopCts = new CancellationTokenSource();
            _loopTask = Task.Run(() => ReceiveLoopAsync(udp, _loopCts.Token), CancellationToken.None);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopListeningAndDropClientsAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopInternalAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _lifecycleLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await StopInternalAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
            _lifecycleLock.Dispose();
        }
    }

    private async Task StopInternalAsync(CancellationToken cancellationToken)
    {
        var cts = _loopCts;
        var task = _loopTask;
        var udp = _udpClient;

        _loopCts = null;
        _loopTask = null;
        _udpClient = null;

        if (cts is not null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        udp?.Dispose();

        if (task is not null)
        {
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown.
            }
        }

        cts?.Dispose();
    }

    private async Task ReceiveLoopAsync(UdpClient udp, CancellationToken cancellationToken)
    {
        var users = new UserRegistry();

        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult received;
            try
            {
                received = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                WireLog.Record("FAULT", "udp", $"SNMP UDP error: {ex.SocketErrorCode}");
                break;
            }

            var remote = received.RemoteEndPoint.ToString();
            if (Faults.ShouldDropPacket())
            {
                WireLog.Record("FAULT", remote, $"Packet loss dropped SNMP datagram ({received.Buffer.Length}B)");
                continue;
            }

            IList<ISnmpMessage> messages;
            try
            {
                messages = MessageFactory.ParseMessages(received.Buffer, users);
            }
            catch (Exception ex)
            {
                WireLog.Record("FAULT", remote, $"Malformed SNMP datagram: {ex.Message}");
                continue;
            }

            foreach (var message in messages)
            {
                await HandleMessageAsync(udp, received.RemoteEndPoint, message, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task HandleMessageAsync(
        UdpClient udp,
        IPEndPoint remoteEndPoint,
        ISnmpMessage message,
        CancellationToken cancellationToken)
    {
        var remote = remoteEndPoint.ToString();
        var sw = Stopwatch.StartNew();

        var community = message.Community()?.ToString() ?? string.Empty;
        if (!string.Equals(community, _community, StringComparison.Ordinal))
        {
            WireLog.Record("FAULT", remote, $"Rejected SNMP community '{community}'");
            return;
        }

        var typeName = message.TypeCode().ToString();
        var requestedOids = message.Variables().Select(v => v.Id.ToString()).ToArray();
        WireLog.Record("RX", remote, $"{typeName} {string.Join(", ", requestedOids)}");

        lock (_stateLock)
        {
            _requestCount++;
            _lastRequestAt = DateTimeOffset.UtcNow;
        }

        await Faults.ApplyResponseDelayAsync(cancellationToken).ConfigureAwait(false);
        if (Faults.TimeoutNoAck)
        {
            WireLog.Record("FAULT", remote, $"Timeout (no ACK) suppressed reply to {typeName}", latencyMs: sw.Elapsed.TotalMilliseconds);
            return;
        }

        var errorStatus = ErrorCode.NoError;
        List<Variable> responseVariables;

        if (Faults.ShouldInjectNak())
        {
            errorStatus = ErrorCode.GenError;
            responseVariables = message.Variables().ToList();
            WireLog.Record("FAULT", remote, $"Forced GenError on {typeName}", latencyMs: sw.Elapsed.TotalMilliseconds);
        }
        else
        {
            responseVariables = BuildResponseVariables(message);
        }

        var response = new ResponseMessage(
            message.RequestId(),
            message.Version,
            new OctetString(_community),
            errorStatus,
            0,
            responseVariables);

        var bytes = response.ToBytes();
        await udp.SendAsync(bytes, remoteEndPoint, cancellationToken).ConfigureAwait(false);
        WireLog.Record("TX", remote, $"RESPONSE ({responseVariables.Count} varbinds, {errorStatus})", ProtocolWireLog.FormatHexPreview(bytes), sw.Elapsed.TotalMilliseconds);
    }

    private List<Variable> BuildResponseVariables(ISnmpMessage message)
    {
        var result = new List<Variable>();
        lock (_stateLock)
        {
            switch (message)
            {
                case GetRequestMessage:
                    foreach (var v in message.Variables())
                    {
                        var oid = v.Id.ToString();
                        var found = _mibEntries.FirstOrDefault(e => string.Equals(e.Oid, oid, StringComparison.Ordinal));
                        result.Add(new Variable(v.Id, found is not null ? found.Data : new NoSuchInstance()));
                    }
                    break;

                case GetNextRequestMessage:
                    foreach (var v in message.Variables())
                    {
                        var next = FindNextEntry(v.Id.ToString());
                        result.Add(next is not null
                            ? new Variable(new ObjectIdentifier(next.Oid), next.Data)
                            : new Variable(v.Id, new EndOfMibView()));
                    }
                    break;

                case GetBulkRequestMessage bulk:
                {
                    var vars = bulk.Variables();
                    var nonRepeaters = Math.Clamp(bulk.Pdu().ErrorStatus.ToInt32(), 0, vars.Count);
                    var maxRepetitions = Math.Clamp(bulk.Pdu().ErrorIndex.ToInt32(), 0, 32);

                    for (var i = 0; i < nonRepeaters; i++)
                    {
                        var next = FindNextEntry(vars[i].Id.ToString());
                        result.Add(next is not null
                            ? new Variable(new ObjectIdentifier(next.Oid), next.Data)
                            : new Variable(vars[i].Id, new EndOfMibView()));
                    }

                    for (var i = nonRepeaters; i < vars.Count; i++)
                    {
                        var cursor = vars[i].Id.ToString();
                        for (var r = 0; r < maxRepetitions; r++)
                        {
                            var next = FindNextEntry(cursor);
                            if (next is null)
                            {
                                result.Add(new Variable(new ObjectIdentifier(cursor), new EndOfMibView()));
                                break;
                            }

                            result.Add(new Variable(new ObjectIdentifier(next.Oid), next.Data));
                            cursor = next.Oid;
                        }
                    }
                    break;
                }

                default:
                    foreach (var v in message.Variables())
                    {
                        result.Add(new Variable(v.Id, new NoSuchObject()));
                    }
                    break;
            }
        }

        return result;
    }

    private MibEntry? FindNextEntry(string oid)
    {
        foreach (var entry in _mibEntries)
        {
            if (CompareOids(entry.Oid, oid) > 0)
            {
                return entry;
            }
        }

        return null;
    }

    private void SeedMibFromProfile(IReadOnlyDictionary<string, string>? initialValues)
    {
        _mibEntries.Clear();

        foreach (var metric in _profile.EffectiveMetrics)
        {
            if (metric.Mode == SnmpQueryMode.Walk)
            {
                for (var row = 1; row <= _walkRowCount; row++)
                {
                    var oid = $"{metric.Oid.TrimStart('.')}.{row}";
                    var defaultVal = DefaultValueForMetric(metric, row);
                    if (initialValues is not null && initialValues.TryGetValue(oid, out var overrideVal))
                    {
                        defaultVal = overrideVal;
                    }

                    _mibEntries.Add(new MibEntry(
                        metricId: metric.Id,
                        name: $"{metric.Name} #{row}",
                        oid: oid,
                        rowIndex: row,
                        dataType: metric.DataType,
                        unit: metric.Unit,
                        data: ToSnmpData(defaultVal, metric.DataType)));
                }
            }
            else
            {
                var oid = metric.Oid.TrimStart('.');
                var defaultVal = DefaultValueForMetric(metric, 0);
                if (initialValues is not null &&
                    (initialValues.TryGetValue(metric.Id, out var overrideVal) || initialValues.TryGetValue(oid, out overrideVal)))
                {
                    defaultVal = overrideVal;
                }

                _mibEntries.Add(new MibEntry(
                    metricId: metric.Id,
                    name: metric.Name,
                    oid: oid,
                    rowIndex: 0,
                    dataType: metric.DataType,
                    unit: metric.Unit,
                    data: ToSnmpData(defaultVal, metric.DataType)));
            }
        }

        foreach (var param in _profile.EffectiveParameters)
        {
            var oid = param.Oid.TrimStart('.');
            if (_mibEntries.Any(e => string.Equals(e.Oid, oid, StringComparison.Ordinal)))
            {
                continue;
            }

            object defaultVal = param.DataType switch
            {
                SnmpDataType.String => $"{_profile.Name} (Simulated)",
                SnmpDataType.Boolean => 1,
                SnmpDataType.TimeTicks => 123456,
                _ => 0
            };

            _mibEntries.Add(new MibEntry(
                metricId: param.Id,
                name: param.Name,
                oid: oid,
                rowIndex: 0,
                dataType: param.DataType,
                unit: param.Unit,
                data: ToSnmpData(defaultVal, param.DataType)));
        }

        _mibEntries.Sort((a, b) => CompareOids(a.Oid, b.Oid));
    }

    private static object DefaultValueForMetric(SnmpMetricDefinition metric, int row)
    {
        if (metric.DataType == SnmpDataType.String)
        {
            return row > 0 ? $"Port {row}" : "Simulated Device";
        }

        if (metric.DataType == SnmpDataType.Enum && metric.EnumMap is { Count: > 0 })
        {
            return metric.EnumMap.Keys.First();
        }

        if (metric.DataType == SnmpDataType.Boolean)
        {
            return 1;
        }

        if (metric.DataType == SnmpDataType.TimeTicks)
        {
            return 360000;
        }

        return metric.Id.ToLowerInvariant() switch
        {
            var id when id.Contains("charge", StringComparison.Ordinal) => 95,
            var id when id.Contains("temp", StringComparison.Ordinal) => 28,
            var id when id.Contains("alarms_present", StringComparison.Ordinal) => 0,
            var id when id.Contains("optical_rx", StringComparison.Ordinal) => -65,
            var id when id.Contains("bitrate", StringComparison.Ordinal) => 2970,
            var id when id.Contains("crc", StringComparison.Ordinal) => 0,
            _ => 0
        };
    }

    private static ISnmpData ToSnmpData(object value, SnmpDataType dataType) => dataType switch
    {
        SnmpDataType.String => new OctetString(value.ToString() ?? string.Empty),
        SnmpDataType.TimeTicks => new TimeTicks((uint)Math.Max(0, Convert.ToInt64(value, CultureInfo.InvariantCulture))),
        SnmpDataType.Integer or SnmpDataType.Enum or SnmpDataType.Boolean or SnmpDataType.Double =>
            value is int i
                ? new Integer32(i)
                : int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedInt)
                    ? new Integer32(parsedInt)
                    : double.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedDbl)
                        ? new Integer32((int)Math.Round(parsedDbl))
                        : new OctetString(value.ToString() ?? string.Empty),
        _ => new OctetString(value.ToString() ?? string.Empty)
    };

    private static object? ExtractPrimitiveValue(ISnmpData data) => data switch
    {
        Integer32 i => i.ToInt32(),
        Counter32 c => c.ToUInt32(),
        Counter64 c64 => c64.ToUInt64(),
        Gauge32 g => g.ToUInt32(),
        TimeTicks t => t.ToUInt32(),
        OctetString s => s.ToString(),
        ObjectIdentifier oid => oid.ToString(),
        _ => data.ToString()
    };

    private static int CompareOids(string a, string b)
    {
        var aParts = a.TrimStart('.').Split('.', StringSplitOptions.RemoveEmptyEntries);
        var bParts = b.TrimStart('.').Split('.', StringSplitOptions.RemoveEmptyEntries);
        var min = Math.Min(aParts.Length, bParts.Length);
        for (var i = 0; i < min; i++)
        {
            if (int.TryParse(aParts[i], out var ai) && int.TryParse(bParts[i], out var bi))
            {
                var cmp = ai.CompareTo(bi);
                if (cmp != 0) return cmp;
            }
            else
            {
                var cmp = string.Compare(aParts[i], bParts[i], StringComparison.Ordinal);
                if (cmp != 0) return cmp;
            }
        }

        return aParts.Length.CompareTo(bParts.Length);
    }

    private static (string FullPath, SnmpProfile Profile) LoadProfile(SnmpProfileOptions options)
    {
        var rawPath = string.IsNullOrWhiteSpace(options.ProfilePath) ? "generic-mib2.json" : options.ProfilePath.Trim();
        var baseDir = !string.IsNullOrWhiteSpace(options.ProfilesDirectory)
            ? options.ProfilesDirectory.Trim()
            : Path.Combine(AppContext.BaseDirectory, "profiles");

        var fullBase = Path.GetFullPath(baseDir);
        var normalizedBase = fullBase.EndsWith(Path.DirectorySeparatorChar) ? fullBase : fullBase + Path.DirectorySeparatorChar;

        if (Path.IsPathRooted(rawPath))
        {
            throw new ArgumentException("SNMP profilePath must be relative to the profiles directory.", nameof(options));
        }

        var candidate = Path.GetFullPath(Path.Combine(normalizedBase, rawPath));
        if (!candidate.StartsWith(normalizedBase, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"SNMP profilePath '{rawPath}' escapes the profiles directory.", nameof(options));
        }

        if (!File.Exists(candidate))
        {
            throw new FileNotFoundException($"SNMP profile file '{rawPath}' was not found under '{normalizedBase}'.", candidate);
        }

        var json = File.ReadAllText(candidate);
        var profile = SnmpProfileParser.Parse(json);
        return (candidate, profile);
    }

    private static async Task<IPAddress> ResolveAddressAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var ip))
        {
            return ip;
        }

        var resolved = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        return resolved.Length > 0 ? resolved[0] : IPAddress.Loopback;
    }

    private sealed class MibEntry(
        string metricId,
        string name,
        string oid,
        int rowIndex,
        SnmpDataType dataType,
        string? unit,
        ISnmpData data)
    {
        public string MetricId { get; } = metricId;
        public string Name { get; } = name;
        public string Oid { get; } = oid;
        public int RowIndex { get; } = rowIndex;
        public SnmpDataType DataType { get; } = dataType;
        public string? Unit { get; } = unit;
        public ISnmpData Data { get; set; } = data;
    }
}
