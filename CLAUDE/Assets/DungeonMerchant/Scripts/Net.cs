using System;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

public enum NetMode { None, Solo, Host, Client }

/// 접속과 메시지 전달만 맡는다. 혼자 할 때는 네트워크를 열지 않는다.
/// 규칙: 호스트가 장물·적·돈·체력을 정하고, 각자는 자기 몸의 위치만 정한다.
public static class Net
{
    public const ushort Port = 7777;
    public const int MaxPlayers = 4;
    private const string ReqMsg = "dm.req", StateMsg = "dm.state", SnapMsg = "dm.snap";

    public static NetMode Mode = NetMode.None;
    public static bool Connected;
    private static NetworkManager nm;

    public static bool IsHost => Mode == NetMode.Solo || Mode == NetMode.Host;
    public static ulong LocalId => nm ? nm.LocalClientId : 0;

    public static bool Start(NetMode mode, string address, out string error)
    {
        error = null; Connected = false;
        if (mode == NetMode.Solo) { Mode = mode; Connected = true; return true; }
        var root = new GameObject("네트워크");
        root.SetActive(false);
        var transport = root.AddComponent<UnityTransport>();
        nm = root.AddComponent<NetworkManager>();
        nm.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport, ProtocolVersion = 6, EnableSceneManagement = false,
            ConnectionApproval = true, TickRate = 30, ForceSamePrefabs = false
        };
        bool host = mode == NetMode.Host;
        transport.SetConnectionData(host ? "127.0.0.1" : address, Port, host ? "0.0.0.0" : null);
        root.SetActive(true);
        UnityEngine.Object.DontDestroyOnLoad(root);
        if (host) nm.ConnectionApprovalCallback = (request, response) =>
        {
            response.Approved = nm.ConnectedClientsIds.Count < MaxPlayers || request.ClientNetworkId == NetworkManager.ServerClientId;
            response.CreatePlayerObject = false;
            response.Reason = response.Approved ? null : "방이 가득 찼다.";
        };
        nm.OnClientConnectedCallback += OnConnected;
        nm.OnClientDisconnectCallback += OnDisconnected;
        try
        {
            if (!(host ? nm.StartHost() : nm.StartClient())) { Stop(); error = "연결을 시작하지 못했다. 주소와 포트를 확인한다."; return false; }
            var messages = nm.CustomMessagingManager;
            if (host)
            {
                messages.RegisterNamedMessageHandler(ReqMsg, (sender, reader) => Game.I.HandleRequest(sender, Req.Read(reader)));
                messages.RegisterNamedMessageHandler(StateMsg, (sender, reader) => Game.I.ReadMercState(sender, reader));
                Connected = true;
            }
            else messages.RegisterNamedMessageHandler(SnapMsg, (sender, reader) => Game.I.ReadSnapshot(reader));
        }
        catch (Exception e)
        {
            Debug.LogException(e); Stop(); error = "네트워크를 시작하지 못했다. Console을 확인한다."; return false;
        }
        Mode = mode;
        return true;
    }

    public static void Stop()
    {
        Mode = NetMode.None; Connected = false;
        if (!nm) return;
        nm.OnClientConnectedCallback -= OnConnected;
        nm.OnClientDisconnectCallback -= OnDisconnected;
        nm.Shutdown();
        UnityEngine.Object.Destroy(nm.gameObject);
        nm = null;
    }

    private static void OnConnected(ulong id)
    {
        if (Mode == NetMode.Host) { if (id != NetworkManager.ServerClientId) Game.I.OnJoined(id); }
        else Connected = true;
    }

    private static void OnDisconnected(ulong id)
    {
        if (Mode == NetMode.Host) { if (id != NetworkManager.ServerClientId) Game.I.OnLeft(id); }
        else Game.I.EndSession(nm && !string.IsNullOrEmpty(nm.DisconnectReason) ? nm.DisconnectReason : "호스트와의 연결이 끊겼다.");
    }

    public static void SendRequest(Req r)
    {
        if (Mode != NetMode.Client || !Connected) return;
        using var w = new FastBufferWriter(64, Allocator.Temp);
        r.Write(w);
        nm.CustomMessagingManager.SendNamedMessage(ReqMsg, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
    }

    public static void SendState(Action<FastBufferWriter> write)
    {
        if (Mode != NetMode.Client || !Connected) return;
        using var w = new FastBufferWriter(128, Allocator.Temp);
        write(w);
        nm.CustomMessagingManager.SendNamedMessage(StateMsg, NetworkManager.ServerClientId, w, NetworkDelivery.UnreliableSequenced);
    }

    public static void SendSnapshot(Action<FastBufferWriter> write)
    {
        if (Mode != NetMode.Host) return;
        bool any = false;
        foreach (var id in nm.ConnectedClientsIds) if (id != NetworkManager.ServerClientId) any = true;
        if (!any) return;
        using var w = new FastBufferWriter(2048, Allocator.Temp, 60000);
        write(w);
        foreach (var id in nm.ConnectedClientsIds)
            if (id != NetworkManager.ServerClientId)
                nm.CustomMessagingManager.SendNamedMessage(SnapMsg, id, w, NetworkDelivery.ReliableFragmentedSequenced);
    }
}

/// 참가자가 호스트에게 보내는 요청 한 건.
public struct Req
{
    public const byte Hire = 1, Quest = 2, Depart = 3, Appraise = 4, List = 5, Tribute = 6, Bankrupt = 7,
        Pickup = 8, Drop = 9, Swing = 10, Lever = 11, Door = 12, Chest = 13, Shove = 14, Ask = 15, QuickSell = 16;
    public byte type; public int a; public Vector3 p, v;

    public Req(byte type, int a = 0, Vector3 p = default, Vector3 v = default) { this.type = type; this.a = a; this.p = p; this.v = v; }

    public void Write(FastBufferWriter w)
    {
        w.WriteValueSafe(type); w.WriteValueSafe(a); w.WriteValueSafe(p); w.WriteValueSafe(v);
    }

    public static Req Read(FastBufferReader r)
    {
        var q = new Req();
        r.ReadValueSafe(out q.type); r.ReadValueSafe(out q.a); r.ReadValueSafe(out q.p); r.ReadValueSafe(out q.v);
        return q;
    }
}
