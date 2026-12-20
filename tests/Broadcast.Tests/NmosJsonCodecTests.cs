using System.Text;
using System.Text.Json;
using Broadcast.Contracts;
using Broadcast.Protocols.Nmos;

namespace Broadcast.Tests;

public sealed class NmosJsonCodecTests
{
    private const string SampleNodesJson = """
        [
          {
            "id": "11111111-1111-4111-8111-111111111111",
            "version": "1700000000:000000000",
            "label": "Studio A Node",
            "description": "Primary ST 2110 node",
            "href": "http://10.0.0.10:8080/",
            "hostname": "node-a.local"
          }
        ]
        """;

    private const string SampleDevicesJson = """
        [
          {
            "id": "22222222-2222-4222-8222-222222222222",
            "version": "1700000000:000000001",
            "label": "CAM 1 Device",
            "description": "UHD Camera",
            "type": "urn:x-nmos:device:generic",
            "node_id": "11111111-1111-4111-8111-111111111111",
            "senders": ["33333333-3333-4333-8333-333333333333"],
            "receivers": ["44444444-4444-4444-8444-444444444444"],
            "controls": [
              {
                "type": "urn:x-nmos:control:sr-ctrl/v1.0",
                "href": "http://10.0.0.10:8080/x-nmos/connection/v1.0"
              },
              {
                "type": "urn:x-nmos:control:sr-ctrl/v1.1",
                "href": "http://10.0.0.10:8080/x-nmos/connection/v1.1",
                "authorization": false
              }
            ]
          }
        ]
        """;

    private const string SampleSendersJson = """
        [
          {
            "id": "33333333-3333-4333-8333-333333333333",
            "version": "1700000000:000000002",
            "label": "CAM 1 Video TX",
            "description": "ST 2110-20 1080p50",
            "flow_id": "55555555-5555-4555-8555-555555555555",
            "transport": "urn:x-nmos:transport:rtp.mcast",
            "device_id": "22222222-2222-4222-8222-222222222222",
            "manifest_href": "http://10.0.0.10:8080/x-nmos/connection/v1.1/single/senders/33333333-3333-4333-8333-333333333333/transportfile",
            "interface_bindings": ["eth0"],
            "subscription": {
              "receiver_id": null,
              "active": true
            }
          }
        ]
        """;

    private const string SampleReceiversJson = """
        [
          {
            "id": "44444444-4444-4444-8444-444444444444",
            "version": "1700000000:000000003",
            "label": "MV 1 Video RX",
            "description": "Multiviewer PIP 1",
            "format": "urn:x-nmos:format:video",
            "transport": "urn:x-nmos:transport:rtp.mcast",
            "device_id": "22222222-2222-4222-8222-222222222222",
            "interface_bindings": ["eth0"],
            "subscription": {
              "sender_id": "33333333-3333-4333-8333-333333333333",
              "active": true
            }
          },
          {
            "id": "44444444-4444-4444-8444-444444444445",
            "label": "PGM Audio RX",
            "format": "urn:x-nmos:format:audio",
            "device_id": "22222222-2222-4222-8222-222222222222",
            "subscription": {
              "sender_id": null,
              "active": false
            }
          },
          {
            "id": "44444444-4444-4444-8444-444444444446",
            "label": "ANC Data RX",
            "format": "urn:x-nmos:format:data",
            "device_id": "22222222-2222-4222-8222-222222222222"
          }
        ]
        """;

    [Fact]
    public void DeserializeIs04Resources_ParsesAllFieldsAccurately()
    {
        var codec = new NmosJsonCodec();

        var nodes = codec.DeserializeNodes(SampleNodesJson);
        Assert.Single(nodes);
        Assert.Equal("Studio A Node", nodes[0].Label);
        Assert.Equal("http://10.0.0.10:8080/", nodes[0].Href);

        var devices = codec.DeserializeDevices(SampleDevicesJson);
        Assert.Single(devices);
        Assert.Equal(2, devices[0].Controls!.Count);

        var senders = codec.DeserializeSenders(SampleSendersJson);
        Assert.Single(senders);
        Assert.Equal("CAM 1 Video TX", senders[0].Label);
        Assert.Equal("ST 2110-20 1080p50", senders[0].Description);
        Assert.Contains("/transportfile", senders[0].ManifestHref);
        Assert.True(senders[0].Subscription!.Active);

        var receivers = codec.DeserializeReceivers(SampleReceiversJson);
        Assert.Equal(3, receivers.Count);
        Assert.Equal("urn:x-nmos:format:video", receivers[0].Format);
        Assert.Equal("33333333-3333-4333-8333-333333333333", receivers[0].Subscription!.SenderId);
        Assert.True(receivers[0].Subscription!.Active);
        Assert.Equal("Audio", NmosJsonCodec.MapFormatToLevel(receivers[1].Format));
        Assert.Equal("Data", NmosJsonCodec.MapFormatToLevel(receivers[2].Format));
    }

    [Fact]
    public void CreateAndSerializeImmediateActivation_MatchesIs05v11Schema()
    {
        var codec = new NmosJsonCodec();
        const string senderId = "33333333-3333-4333-8333-333333333333";
        const string sdp = "v=0\r\no=- 1 1 IN IP4 10.0.0.10\r\ns=CAM1\r\n";

        var request = codec.CreateImmediateActivationRequest(senderId, sdp);
        var json = codec.SerializeReceiverStageRequest(request);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(senderId, root.GetProperty("sender_id").GetString());
        Assert.True(root.GetProperty("master_enable").GetBoolean());
        Assert.Equal("activate_immediate", root.GetProperty("activation").GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("activation").GetProperty("requested_time").ValueKind);
        Assert.Equal("application/sdp", root.GetProperty("transport_file").GetProperty("type").GetString());
        Assert.Equal(sdp, root.GetProperty("transport_file").GetProperty("data").GetString());
    }

    [Fact]
    public void DeserializeReceiverConnectionState_ParsesActiveAndStagedResponses()
    {
        var codec = new NmosJsonCodec();
        const string activeJson = """
            {
              "sender_id": "33333333-3333-4333-8333-333333333333",
              "master_enable": true,
              "activation": {
                "mode": "activate_immediate",
                "requested_time": null,
                "activation_time": "1700000010:123456789"
              },
              "transport_file": {
                "data": "v=0\r\ns=Test\r\n",
                "type": "application/sdp"
              },
              "transport_params": [
                { "rtp_enabled": true, "destination_port": 20000 }
              ]
            }
            """;

        var state = codec.DeserializeReceiverConnectionState(activeJson);
        Assert.Equal("33333333-3333-4333-8333-333333333333", state.SenderId);
        Assert.True(state.MasterEnable);
        Assert.Equal("activate_immediate", state.Activation!.Mode);
        Assert.Equal("1700000010:123456789", state.Activation.ActivationTime);
        Assert.Equal("application/sdp", state.TransportFile!.Type);
        Assert.Single(state.TransportParams!);
    }

    [Fact]
    public void ProtocolCodec_EncodeAndTryDecode_RoundtripsStageRequest()
    {
        IProtocolCodec<NmosReceiverStageRequest> codec = new NmosJsonCodec();
        var original = new NmosReceiverStageRequest(
            SenderId: "sender-123",
            MasterEnable: true,
            Activation: new NmosActivationRequest(NmosConstants.ActivationModeImmediate, null),
            TransportFile: new NmosTransportFile("v=0\r\n", NmosConstants.SdpMediaType));

        var encoded = codec.Encode(original);
        var buffer = encoded;

        Assert.True(codec.TryDecode(ref buffer, out var decoded));
        Assert.True(buffer.IsEmpty);
        Assert.NotNull(decoded);
        Assert.Equal(original.SenderId, decoded.SenderId);
        Assert.Equal(original.MasterEnable, decoded.MasterEnable);
        Assert.Equal(original.Activation!.Mode, decoded.Activation!.Mode);
        Assert.Equal(original.TransportFile!.Data, decoded.TransportFile!.Data);
    }

    [Fact]
    public void ResolveUris_PrefersSrCtrlV11_AndFallsBackToTransportFile()
    {
        var codec = new NmosJsonCodec();
        var device = codec.DeserializeDevices(SampleDevicesJson)[0];

        var stagedUri = NmosJsonCodec.ResolveReceiverStagedUri(device, "rx-1", "v1.1");
        Assert.Equal("http://10.0.0.10:8080/x-nmos/connection/v1.1/single/receivers/rx-1/staged", stagedUri.ToString());

        var senderWithoutManifest = new NmosSender(Id: "tx-9", DeviceId: device.Id, ManifestHref: null);
        var fallbackUri = NmosJsonCodec.ResolveSenderTransportFileUri(senderWithoutManifest, device, "v1.1");
        Assert.Equal("http://10.0.0.10:8080/x-nmos/connection/v1.1/single/senders/tx-9/transportfile", fallbackUri!.ToString());

        Assert.Equal("/x-nmos/query/v1.3/senders", NmosJsonCodec.BuildQueryPath("senders", "1.3"));
    }

    [Fact]
    public void Deserialize_RejectsInvalidJsonAndMissingId()
    {
        var codec = new NmosJsonCodec();

        Assert.Throws<FormatException>(() => codec.DeserializeSenders(""));
        Assert.Throws<FormatException>(() => codec.DeserializeSenders("{bad json"));
        Assert.Throws<FormatException>(() => codec.DeserializeSenders("[{\"label\":\"no id\"}]"));
        Assert.Throws<FormatException>(() => codec.DeserializeReceivers("[{\"id\":\"\"}]"));
        Assert.Throws<FormatException>(() => codec.DeserializeReceiverConnectionState("{bad"));
    }

    [Fact]
    public void CreateDisconnectRequest_SerializesNullSenderMasterDisableImmediate()
    {
        var codec = new NmosJsonCodec();
        var request = codec.CreateDisconnectRequest();
        var json = codec.SerializeReceiverStageRequest(request);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(JsonValueKind.Null, root.GetProperty("sender_id").ValueKind);
        Assert.False(root.GetProperty("master_enable").GetBoolean());
        Assert.Equal("activate_immediate", root.GetProperty("activation").GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("transport_file").GetProperty("data").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("transport_file").GetProperty("type").ValueKind);
    }

    [Fact]
    public void SubscriptionAndGrainCodec_ParsesIs04v13Payloads()
    {
        var codec = new NmosJsonCodec();

        var subJson = codec.SerializeSubscriptionRequest(new NmosSubscriptionRequest("/senders", 100));
        using (var doc = JsonDocument.Parse(subJson))
        {
            Assert.Equal("/senders", doc.RootElement.GetProperty("resource_path").GetString());
            Assert.Equal(100, doc.RootElement.GetProperty("max_update_rate_ms").GetInt32());
            Assert.Equal(JsonValueKind.Object, doc.RootElement.GetProperty("params").ValueKind);
            Assert.False(doc.RootElement.GetProperty("persist").GetBoolean());
        }

        const string subResponseJson = """
            {
              "id": "sub-1",
              "ws_href": "ws://10.0.0.5:8080/x-nmos/query/v1.3/subscriptions/sub-1",
              "max_update_rate_ms": 100,
              "resource_path": "/senders",
              "persist": false,
              "secure": false
            }
            """;
        var subResponse = codec.DeserializeSubscriptionResponse(subResponseJson);
        Assert.Equal("sub-1", subResponse.Id);
        Assert.StartsWith("ws://", subResponse.WsHref);

        const string grainJson = """
            {
              "grain_type": "event",
              "source_id": "reg-1",
              "flow_id": "flow-1",
              "grain": {
                "type": "urn:x-nmos:format:data.event",
                "topic": "/senders/",
                "data": [
                  {
                    "path": "tx-3",
                    "post": {
                      "id": "tx-3",
                      "label": "LIVE CAM 3",
                      "device_id": "dev-1"
                    }
                  }
                ]
              }
            }
            """;
        var envelope = codec.DeserializeGrainEnvelope(grainJson);
        Assert.Equal("/senders/", envelope.Grain!.Topic);
        Assert.Single(envelope.Grain.Data!);
        var sender = codec.DeserializeElement<NmosSender>(envelope.Grain.Data![0].Post!.Value);
        Assert.Equal("tx-3", sender.Id);
        Assert.Equal("LIVE CAM 3", sender.Label);

        Assert.Throws<FormatException>(() => codec.DeserializeSubscriptionResponse("{\"id\":\"sub-1\"}"));
        Assert.Throws<FormatException>(() => codec.DeserializeGrainEnvelope("{\"grain_type\":\"event\"}"));
    }
}
