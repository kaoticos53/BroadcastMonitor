using System.Text.Json;
using System.Text.Json.Serialization;

namespace Broadcast.Protocols.Nmos;

public static class NmosConstants
{
    public const int DefaultPort = 80;
    public const string DefaultQueryApiVersion = "v1.3";
    public const string DefaultConnectionApiVersion = "v1.1";

    public const string ConnectionControlTypePrefix = "urn:x-nmos:control:sr-ctrl/";
    public const string ConnectionControlTypeV11 = "urn:x-nmos:control:sr-ctrl/v1.1";
    public const string ConnectionControlTypeV10 = "urn:x-nmos:control:sr-ctrl/v1.0";

    public const string FormatVideo = "urn:x-nmos:format:video";
    public const string FormatAudio = "urn:x-nmos:format:audio";
    public const string FormatData = "urn:x-nmos:format:data";
    public const string FormatMux = "urn:x-nmos:format:mux";

    public const string SdpMediaType = "application/sdp";

    public const string ActivationModeImmediate = "activate_immediate";
    public const string ActivationModeScheduledAbsolute = "activate_scheduled_absolute";
    public const string ActivationModeScheduledRelative = "activate_scheduled_relative";
}

public sealed record NmosNode(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] string? Version = null,
    [property: JsonPropertyName("label")] string? Label = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("href")] string? Href = null,
    [property: JsonPropertyName("hostname")] string? Hostname = null,
    [property: JsonPropertyName("tags")] IReadOnlyDictionary<string, IReadOnlyList<string>>? Tags = null);

public sealed record NmosDeviceControl(
    [property: JsonPropertyName("href")] string Href,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("authorization")] bool? Authorization = null);

public sealed record NmosDevice(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] string? Version = null,
    [property: JsonPropertyName("label")] string? Label = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("type")] string? Type = null,
    [property: JsonPropertyName("node_id")] string? NodeId = null,
    [property: JsonPropertyName("senders")] IReadOnlyList<string>? Senders = null,
    [property: JsonPropertyName("receivers")] IReadOnlyList<string>? Receivers = null,
    [property: JsonPropertyName("controls")] IReadOnlyList<NmosDeviceControl>? Controls = null,
    [property: JsonPropertyName("tags")] IReadOnlyDictionary<string, IReadOnlyList<string>>? Tags = null);

public sealed record NmosSenderSubscription(
    [property: JsonPropertyName("receiver_id")] string? ReceiverId = null,
    [property: JsonPropertyName("active")] bool Active = false);

public sealed record NmosSender(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] string? Version = null,
    [property: JsonPropertyName("label")] string? Label = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("flow_id")] string? FlowId = null,
    [property: JsonPropertyName("transport")] string? Transport = null,
    [property: JsonPropertyName("device_id")] string? DeviceId = null,
    [property: JsonPropertyName("manifest_href")] string? ManifestHref = null,
    [property: JsonPropertyName("interface_bindings")] IReadOnlyList<string>? InterfaceBindings = null,
    [property: JsonPropertyName("subscription")] NmosSenderSubscription? Subscription = null,
    [property: JsonPropertyName("format")] string? Format = null,
    [property: JsonPropertyName("tags")] IReadOnlyDictionary<string, IReadOnlyList<string>>? Tags = null);

public sealed record NmosReceiverSubscription(
    [property: JsonPropertyName("sender_id")] string? SenderId = null,
    [property: JsonPropertyName("active")] bool Active = false);

public sealed record NmosReceiver(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("version")] string? Version = null,
    [property: JsonPropertyName("label")] string? Label = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("format")] string? Format = null,
    [property: JsonPropertyName("transport")] string? Transport = null,
    [property: JsonPropertyName("device_id")] string? DeviceId = null,
    [property: JsonPropertyName("interface_bindings")] IReadOnlyList<string>? InterfaceBindings = null,
    [property: JsonPropertyName("subscription")] NmosReceiverSubscription? Subscription = null,
    [property: JsonPropertyName("tags")] IReadOnlyDictionary<string, IReadOnlyList<string>>? Tags = null);

public sealed record NmosActivationRequest(
    [property: JsonPropertyName("mode")] string? Mode,
    [property: JsonPropertyName("requested_time")] string? RequestedTime = null);

public sealed record NmosActivationResponse(
    [property: JsonPropertyName("mode")] string? Mode = null,
    [property: JsonPropertyName("requested_time")] string? RequestedTime = null,
    [property: JsonPropertyName("activation_time")] string? ActivationTime = null);

public sealed record NmosTransportFile(
    [property: JsonPropertyName("data")] string? Data,
    [property: JsonPropertyName("type")] string? Type);

public sealed record NmosReceiverStageRequest(
    [property: JsonPropertyName("sender_id")] string? SenderId,
    [property: JsonPropertyName("master_enable"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MasterEnable = null,
    [property: JsonPropertyName("activation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NmosActivationRequest? Activation = null,
    [property: JsonPropertyName("transport_file"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NmosTransportFile? TransportFile = null,
    [property: JsonPropertyName("transport_params"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<JsonElement>? TransportParams = null);

public sealed record NmosReceiverConnectionState(
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("sender_id")] string? SenderId = null,
    [property: JsonPropertyName("master_enable")] bool MasterEnable = false,
    [property: JsonPropertyName("activation")] NmosActivationResponse? Activation = null,
    [property: JsonPropertyName("transport_file")] NmosTransportFile? TransportFile = null,
    [property: JsonPropertyName("transport_params")] IReadOnlyList<JsonElement>? TransportParams = null);

public sealed record NmosSubscriptionRequest(
    [property: JsonPropertyName("resource_path")] string ResourcePath,
    [property: JsonPropertyName("max_update_rate_ms")] int MaxUpdateRateMs = 100,
    [property: JsonPropertyName("params")] IReadOnlyDictionary<string, string>? Params = null,
    [property: JsonPropertyName("persist")] bool Persist = false,
    [property: JsonPropertyName("secure")] bool Secure = false);

public sealed record NmosSubscriptionResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("ws_href")] string WsHref,
    [property: JsonPropertyName("max_update_rate_ms")] int MaxUpdateRateMs = 100,
    [property: JsonPropertyName("resource_path")] string? ResourcePath = null,
    [property: JsonPropertyName("persist")] bool Persist = false,
    [property: JsonPropertyName("secure")] bool Secure = false);

public sealed record NmosGrainChange(
    [property: JsonPropertyName("path")] string? Path = null,
    [property: JsonPropertyName("pre")] JsonElement? Pre = null,
    [property: JsonPropertyName("post")] JsonElement? Post = null);

public sealed record NmosGrainPayload(
    [property: JsonPropertyName("type")] string? Type = null,
    [property: JsonPropertyName("topic")] string? Topic = null,
    [property: JsonPropertyName("data")] IReadOnlyList<NmosGrainChange>? Data = null);

public sealed record NmosGrainEnvelope(
    [property: JsonPropertyName("grain_type")] string? GrainType = null,
    [property: JsonPropertyName("source_id")] string? SourceId = null,
    [property: JsonPropertyName("flow_id")] string? FlowId = null,
    [property: JsonPropertyName("origin_timestamp")] string? OriginTimestamp = null,
    [property: JsonPropertyName("sync_timestamp")] string? SyncTimestamp = null,
    [property: JsonPropertyName("creation_timestamp")] string? CreationTimestamp = null,
    [property: JsonPropertyName("grain")] NmosGrainPayload? Grain = null);
