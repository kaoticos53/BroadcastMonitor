using System.Text;
using System.Text.Json;
using Broadcast.Contracts;

namespace Broadcast.Protocols.Nmos;

public sealed class NmosJsonCodec : IProtocolCodec<NmosReceiverStageRequest>
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public ReadOnlyMemory<byte> Encode(NmosReceiverStageRequest message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Encoding.UTF8.GetBytes(SerializeReceiverStageRequest(message));
    }

    public bool TryDecode(ref ReadOnlyMemory<byte> buffer, out NmosReceiverStageRequest? message)
    {
        message = null;
        if (buffer.IsEmpty)
        {
            return false;
        }

        var json = Encoding.UTF8.GetString(buffer.Span);
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            message = JsonSerializer.Deserialize<NmosReceiverStageRequest>(json, SerializerOptions)
                ?? throw new FormatException("NMOS receiver stage request JSON deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid NMOS receiver stage request JSON: {ex.Message}", ex);
        }

        buffer = ReadOnlyMemory<byte>.Empty;
        return true;
    }

    public IReadOnlyList<NmosNode> DeserializeNodes(string json)
    {
        var nodes = DeserializeList<NmosNode>(json, "nodes");
        foreach (var node in nodes)
        {
            RequireId(node.Id, "node");
        }

        return nodes;
    }

    public IReadOnlyList<NmosDevice> DeserializeDevices(string json)
    {
        var devices = DeserializeList<NmosDevice>(json, "devices");
        foreach (var device in devices)
        {
            RequireId(device.Id, "device");
        }

        return devices;
    }

    public IReadOnlyList<NmosSender> DeserializeSenders(string json)
    {
        var senders = DeserializeList<NmosSender>(json, "senders");
        foreach (var sender in senders)
        {
            RequireId(sender.Id, "sender");
        }

        return senders;
    }

    public IReadOnlyList<NmosReceiver> DeserializeReceivers(string json)
    {
        var receivers = DeserializeList<NmosReceiver>(json, "receivers");
        foreach (var receiver in receivers)
        {
            RequireId(receiver.Id, "receiver");
        }

        return receivers;
    }

    public NmosReceiverStageRequest CreateImmediateActivationRequest(
        string senderId,
        string? sdpContent,
        string transportFileType = NmosConstants.SdpMediaType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(senderId);

        var transportFile = sdpContent is null
            ? null
            : new NmosTransportFile(sdpContent, transportFileType);

        return new NmosReceiverStageRequest(
            SenderId: senderId,
            MasterEnable: true,
            Activation: new NmosActivationRequest(NmosConstants.ActivationModeImmediate, RequestedTime: null),
            TransportFile: transportFile);
    }

    public NmosReceiverStageRequest CreateDisconnectRequest() =>
        new(
            SenderId: null,
            MasterEnable: false,
            Activation: new NmosActivationRequest(NmosConstants.ActivationModeImmediate, RequestedTime: null),
            TransportFile: new NmosTransportFile(Data: null, Type: null));

    public string SerializeSubscriptionRequest(NmosSubscriptionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var normalized = request.Params is null
            ? request with { Params = new Dictionary<string, string>() }
            : request;
        return JsonSerializer.Serialize(normalized, SerializerOptions);
    }

    public NmosSubscriptionResponse DeserializeSubscriptionResponse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("NMOS subscription response JSON cannot be empty.");
        }

        NmosSubscriptionResponse? response;
        try
        {
            response = JsonSerializer.Deserialize<NmosSubscriptionResponse>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid NMOS subscription response JSON: {ex.Message}", ex);
        }

        if (response is null || string.IsNullOrWhiteSpace(response.Id) || string.IsNullOrWhiteSpace(response.WsHref))
        {
            throw new FormatException("NMOS subscription response is missing required 'id' or 'ws_href'.");
        }

        return response;
    }

    public NmosGrainEnvelope DeserializeGrainEnvelope(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("NMOS grain envelope JSON cannot be empty.");
        }

        NmosGrainEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<NmosGrainEnvelope>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid NMOS grain envelope JSON: {ex.Message}", ex);
        }

        if (envelope?.Grain is null ||
            string.IsNullOrWhiteSpace(envelope.Grain.Topic) ||
            envelope.Grain.Data is null)
        {
            throw new FormatException("NMOS grain envelope is missing required 'grain.topic' or 'grain.data'.");
        }

        return envelope;
    }

    public T DeserializeElement<T>(JsonElement element)
    {
        try
        {
            return element.Deserialize<T>(SerializerOptions)
                ?? throw new FormatException($"NMOS grain element deserialized to null for type '{typeof(T).Name}'.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid NMOS grain element JSON for type '{typeof(T).Name}': {ex.Message}", ex);
        }
    }

    public string SerializeReceiverStageRequest(NmosReceiverStageRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return JsonSerializer.Serialize(request, SerializerOptions);
    }

    public NmosReceiverConnectionState DeserializeReceiverConnectionState(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException("NMOS receiver connection state JSON cannot be empty.");
        }

        try
        {
            return JsonSerializer.Deserialize<NmosReceiverConnectionState>(json, SerializerOptions)
                ?? throw new FormatException("NMOS receiver connection state JSON deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid NMOS receiver connection state JSON: {ex.Message}", ex);
        }
    }

    public static string BuildQueryPath(
        string resource,
        string apiVersion = NmosConstants.DefaultQueryApiVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resource);
        var normalizedVersion = NormalizeVersion(apiVersion, NmosConstants.DefaultQueryApiVersion);
        var normalizedResource = resource.Trim().Trim('/');
        return $"/x-nmos/query/{normalizedVersion}/{normalizedResource}";
    }

    public static Uri? ResolveConnectionControlUri(
        NmosDevice device,
        string preferredVersion = NmosConstants.DefaultConnectionApiVersion)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (device.Controls is null || device.Controls.Count == 0)
        {
            return null;
        }

        var normalizedVersion = NormalizeVersion(preferredVersion, NmosConstants.DefaultConnectionApiVersion);
        var preferredType = $"{NmosConstants.ConnectionControlTypePrefix}{normalizedVersion}";

        var candidates = device.Controls
            .Where(c => !string.IsNullOrWhiteSpace(c.Type) &&
                        !string.IsNullOrWhiteSpace(c.Href) &&
                        c.Type.StartsWith(NmosConstants.ConnectionControlTypePrefix, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (candidates.Length == 0)
        {
            return null;
        }

        var selected = candidates.FirstOrDefault(c =>
                           string.Equals(c.Type, preferredType, StringComparison.OrdinalIgnoreCase))
                       ?? candidates
                           .OrderByDescending(c => c.Type, StringComparer.OrdinalIgnoreCase)
                           .First();

        if (!Uri.TryCreate(EnsureTrailingSlash(selected.Href.Trim()), UriKind.Absolute, out var uri))
        {
            throw new FormatException($"Invalid NMOS IS-05 control href '{selected.Href}' on device '{device.Id}'.");
        }

        return uri;
    }

    public static Uri ResolveReceiverStagedUri(
        NmosDevice device,
        string receiverId,
        string preferredVersion = NmosConstants.DefaultConnectionApiVersion)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentException.ThrowIfNullOrWhiteSpace(receiverId);

        var baseUri = ResolveConnectionControlUri(device, preferredVersion)
            ?? throw new InvalidOperationException(
                $"NMOS device '{device.Id}' does not expose an IS-05 connection control endpoint ({NmosConstants.ConnectionControlTypePrefix}*).");

        return new Uri(baseUri, $"single/receivers/{Uri.EscapeDataString(receiverId)}/staged");
    }

    public static Uri? ResolveSenderTransportFileUri(
        NmosSender sender,
        NmosDevice? senderDevice = null,
        string preferredVersion = NmosConstants.DefaultConnectionApiVersion)
    {
        ArgumentNullException.ThrowIfNull(sender);

        if (!string.IsNullOrWhiteSpace(sender.ManifestHref) &&
            Uri.TryCreate(sender.ManifestHref.Trim(), UriKind.Absolute, out var manifestUri))
        {
            return manifestUri;
        }

        if (senderDevice is null)
        {
            return null;
        }

        var controlUri = ResolveConnectionControlUri(senderDevice, preferredVersion);
        if (controlUri is null)
        {
            return null;
        }

        return new Uri(controlUri, $"single/senders/{Uri.EscapeDataString(sender.Id)}/transportfile");
    }

    public static string? MapFormatToLevel(string? formatUrn)
    {
        if (string.IsNullOrWhiteSpace(formatUrn))
        {
            return null;
        }

        var trimmed = formatUrn.Trim();
        if (string.Equals(trimmed, NmosConstants.FormatVideo, StringComparison.OrdinalIgnoreCase))
        {
            return "Video";
        }

        if (string.Equals(trimmed, NmosConstants.FormatAudio, StringComparison.OrdinalIgnoreCase))
        {
            return "Audio";
        }

        if (string.Equals(trimmed, NmosConstants.FormatData, StringComparison.OrdinalIgnoreCase))
        {
            return "Data";
        }

        if (string.Equals(trimmed, NmosConstants.FormatMux, StringComparison.OrdinalIgnoreCase))
        {
            return "Mux";
        }

        return null;
    }

    private static IReadOnlyList<T> DeserializeList<T>(string json, string resourceName)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new FormatException($"NMOS {resourceName} JSON cannot be empty.");
        }

        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, SerializerOptions)
                ?? throw new FormatException($"NMOS {resourceName} JSON deserialized to null.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid NMOS {resourceName} JSON: {ex.Message}", ex);
        }
    }

    private static void RequireId(string? id, string entityName)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new FormatException($"NMOS {entityName} is missing required property 'id'.");
        }
    }

    private static string NormalizeVersion(string? version, string fallback)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return fallback;
        }

        var trimmed = version.Trim().Trim('/');
        return trimmed.StartsWith('v') || trimmed.StartsWith('V')
            ? "v" + trimmed[1..]
            : "v" + trimmed;
    }

    private static string EnsureTrailingSlash(string href) =>
        href.EndsWith('/') ? href : href + "/";
}
