using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;

public sealed class Party : MonoBehaviour
{
    const int Count = 4, Port = 7777;
    const string Handshake = "v2", Welcome = "w2:";
    const float StandingEye = 1.57f, CrouchEye = 0.91f;
    public int LocalId { get; private set; }
    public bool Authority { get; private set; }
    public bool Connected { get; private set; }
    public string Status { get; private set; } = "";
    public string HostAddress { get; private set; } = "127.0.0.1";
    public bool[] Present { get; } = new bool[Count];
    public bool[] Alive { get; } = new bool[Count];
    public Vector3[] Positions { get; } = new Vector3[Count];
    public Quaternion[] Aims { get; } = new Quaternion[Count];
    public float[] EyeHeights { get; } = new float[Count];
    public bool[] Sprinting { get; } = new bool[Count];
    public bool InDungeon { get; set; }
    public float Stamina { get; private set; } = 1;
    public Camera View { get; private set; }
    public Action<int, string, float> OnAction;
    public Action<string> OnSnapshot;
    public Action<string,int> OnFeedback;
    public Action<int,Vector3,string> OnWorldSound;
    public Func<int,bool> LanternAvailable;
    public Action<int> OnJoined, OnLeft;

    [Serializable] class Pose
    {
        public int epoch;
        public Vector3 p;
        public Quaternion q;
        public float h;
        public bool lit, alive, sprint;
    }
    [Serializable] class Roster { public Pose[] members = new Pose[Count]; public bool[] present; }
    [Serializable] class Command { public int epoch; public string action; public float value; }
    [Serializable] class Feedback { public string kind; public int hp; }
    [Serializable] class SoundEvent { public int epoch; public Vector3 at; public string kind; }

    readonly PartyWire[] peers = new PartyWire[Count];
    readonly bool[] lit = new bool[Count];
    readonly int[] epochs = new int[Count];
    readonly Vector3[] spawns = new Vector3[Count];
    readonly float[] lastMove = new float[Count];
    readonly PartyFigure[] figures = new PartyFigure[Count];
    readonly Collider[] headroom = new Collider[12];
    TcpListener listener;
    TcpClient connecting;
    IAsyncResult connection;
    PartyWire server;
    CharacterController walker;
    AudioListener ears;
    GameObject handLamp;
    bool inputEnabled;
    float nextUpdate, connectDeadline, yaw, pitch, fallSpeed;
    int spectating;
    bool winded;
    float recoverAt;

    public Vector3 Eye(int id) => Positions[id] + Vector3.up * EyeHeights[id];

    void Awake()
    {
        Application.runInBackground = true;
        var cameraObject = new GameObject("상인의 시점");
        cameraObject.transform.SetParent(transform, false);
        cameraObject.tag = "MainCamera";
        View = cameraObject.AddComponent<Camera>();
        ears = cameraObject.AddComponent<AudioListener>();
        View.enabled = ears.enabled = false;
        View.nearClipPlane = 0.055f;
        View.fieldOfView = 72;
        var body = new GameObject("내 용병 · 보행 충돌");
        body.transform.SetParent(transform, false);
        walker = body.AddComponent<CharacterController>();
        walker.radius = 0.29f;
        walker.height = 1.78f;
        walker.center = Vector3.up * 0.89f;
        walker.stepOffset = 0.29f;
        walker.skinWidth = 0.032f;
        walker.enabled = false;
        for (int i = 0; i < Count; ++i)
        {
            figures[i] = new PartyFigure(i, transform);
            Aims[i] = Quaternion.identity;
            EyeHeights[i] = StandingEye;
        }
        handLamp = PartyFigure.Lantern(View.transform, new Vector3(.28f, -.25f, .46f), true);
        handLamp.SetActive(false);
    }

    public void Solo()
    {
        Stop();
        BeginLocal("혼자 탐험");
    }

    public bool Host()
    {
        Stop();
        try
        {
            listener = new TcpListener(IPAddress.Any, Port);
            listener.Start(Count);
            HostAddress = LocalAddress();
            BeginLocal("방 개설 · " + HostAddress);
            return true;
        }
        catch (Exception e) when (e is SocketException || e is NetworkInformationException)
        {
            Stop();
            Status = "방을 열 수 없습니다. 같은 포트를 쓰는 방이 있는지 확인해 주세요.";
            return false;
        }
    }

    static string LocalAddress()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var info in adapter.GetIPProperties().UnicastAddresses)
                if (info.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(info.Address))
                    return info.Address.ToString();
        }
        return "127.0.0.1";
    }

    void BeginLocal(string status)
    {
        Authority = Connected = Present[0] = Alive[0] = lit[0] = true;
        View.enabled = ears.enabled = true;
        Status = status;
        OnJoined?.Invoke(0);
    }

    public void Join(string address)
    {
        Stop();
        address = (address ?? "").Trim();
        if (address.Length == 0) { Status = "호스트의 IPv4 주소를 입력하세요."; return; }
        try
        {
            connecting = new TcpClient(AddressFamily.InterNetwork);
            connection = connecting.BeginConnect(address, Port, null, null);
            connectDeadline = Time.realtimeSinceStartup + 8f;
            Status = "접속 중 · " + address;
        }
        catch (Exception e) when (IsNetworkFailure(e)) { Lost("호스트 주소를 확인해 주세요."); }
    }

    public void Stop()
    {
        EnableInput(false);
        listener?.Stop();
        listener = null;
        connecting?.Close();
        connecting = null;
        connection = null;
        server?.Dispose();
        server = null;
        for (int i = 0; i < Count; ++i)
        {
            peers[i]?.Dispose();
            peers[i] = null;
            Present[i] = Alive[i] = lit[i] = Sprinting[i] = false;
            epochs[i] = 0;
            Aims[i] = Quaternion.identity;
            EyeHeights[i] = StandingEye;
            figures[i]?.Show(false);
        }
        if (walker != null) walker.enabled = false;
        if (handLamp != null) handLamp.SetActive(false);
        if (View != null) View.enabled = false;
        if (ears != null) ears.enabled = false;
        Authority = Connected = false;
        Status = "";
        LocalId = 0;
        nextUpdate = 0;
    }

    void OnDestroy() { Stop(); }
    void Lost(string reason) { Stop(); Status = reason; }
    static bool IsNetworkFailure(Exception e) => e is SocketException || e is IOException ||
        e is ObjectDisposedException || e is ArgumentException || e is InvalidOperationException;

    void RemovePeer(int id)
    {
        bool wasPresent = Present[id];
        peers[id]?.Dispose();
        peers[id] = null;
        Present[id] = Alive[id] = lit[id] = false;
        figures[id].Show(false);
        if (wasPresent) OnLeft?.Invoke(id);
        nextUpdate = 0;
    }

    public void Place(int id, Vector3 position)
    {
        Positions[id] = spawns[id] = position;
        Sprinting[id] = false;
        Aims[id] = Quaternion.identity;
        EyeHeights[id] = StandingEye;
        lit[id] = true;
        if (Authority) ++epochs[id];
        lastMove[id] = Time.realtimeSinceStartup;
        if (id == LocalId)
        {
            Stamina = 1;
            winded = false;
            recoverAt = 0;
            walker.enabled = false;
            walker.transform.position = position;
            walker.height = 1.78f;
            walker.center = Vector3.up * .89f;
            yaw = pitch = fallSpeed = 0;
            spectating = id;
        }
        nextUpdate = 0;
    }

    public void SetAlive(int id, bool alive)
    {
        Alive[id] = alive;
        if (id == LocalId && !alive) walker.enabled = false;
    }

    public void EnableInput(bool enabled)
    {
        if (inputEnabled == enabled) return;
        inputEnabled = enabled;
        Cursor.lockState = enabled ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !enabled;
    }

    public void Pump()
    {
        float now = Time.realtimeSinceStartup;
        try
        {
            if (connecting != null)
            {
                if (connection.IsCompleted)
                {
                    connecting.EndConnect(connection);
                    server = new PartyWire(connecting.Client, now);
                    server.Send(Handshake);
                    connecting = null;
                    connection = null;
                }
                else if (now > connectDeadline) throw new IOException("접속 시간 초과");
            }
            if (server != null)
            {
                server.Pump(now, ReceiveServer);
                if (!Connected && now > connectDeadline) throw new IOException("접속 시간 초과");
            }
            if (listener != null && listener.Pending()) Accept(now);
        }
        catch (InvalidDataException e)
        {
            Lost(e.Message);
            return;
        }
        catch (Exception e) when (IsNetworkFailure(e))
        {
            Lost("연결이 종료되었습니다. 호스트 주소와 방 상태를 확인해 주세요.");
            return;
        }
        for (int i = 1; i < Count; ++i)
        {
            if (peers[i] == null) continue;
            int id = i;
            try { peers[id].Pump(now, message => ReceiveClient(id, message)); }
            catch (Exception e) when (IsNetworkFailure(e)) { RemovePeer(id); }
        }
        if (!Connected) return;
        Walk();
        DrawFigures();
        if (now < nextUpdate) return;
        nextUpdate = now + .05f;
        if (listener != null) Relay("r" + JsonUtility.ToJson(CurrentRoster()));
        else if (server != null) SendServer("m" + JsonUtility.ToJson(CurrentPose(LocalId)));
    }

    void Accept(float now)
    {
        Socket incoming = listener.AcceptSocket();
        int id = Array.IndexOf(peers, null, 1);
        if (id < 0) { incoming.Dispose(); return; }
        peers[id] = new PartyWire(incoming, now);
    }

    Pose CurrentPose(int id) => new Pose {
        epoch = epochs[id], p = Positions[id], q = Aims[id], h = EyeHeights[id],
        lit = lit[id], alive = Alive[id], sprint = Sprinting[id]
    };
    Roster CurrentRoster()
    {
        var roster = new Roster { present = Present };
        for (int i = 0; i < Count; ++i) roster.members[i] = CurrentPose(i);
        return roster;
    }

    static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    static bool Valid(Pose pose)
    {
        if (pose == null || !Finite(pose.p.sqrMagnitude) || pose.p.sqrMagnitude > 1000000 ||
            !Finite(pose.h) || pose.h < .5f || pose.h > 2) return false;
        float norm = Quaternion.Dot(pose.q, pose.q);
        return norm > .95f && norm < 1.05f;
    }

    void ReceiveClient(int id, string message)
    {
        if (!Present[id])
        {
            if (message != Handshake) throw new IOException("원정대 버전이 다릅니다.");
            Present[id] = Alive[id] = lit[id] = true;
            lastMove[id] = Time.realtimeSinceStartup;
            peers[id].Send(Welcome + id);
            OnJoined?.Invoke(id);
            nextUpdate = 0;
            return;
        }
        if (message[0] == 'm')
        {
            var m = JsonUtility.FromJson<Pose>(message.Substring(1));
            if (!Valid(m) || m.epoch != epochs[id] || !Alive[id]) return;
            float now = Time.realtimeSinceStartup;
            float allowed = 1f + 12f * Mathf.Min(2f, now - lastMove[id]);
            if (Vector3.Distance(Positions[id], m.p) > allowed)
            {
                ++epochs[id];
                nextUpdate = 0;
                return;
            }
            Positions[id] = m.p;
            Aims[id] = m.q.normalized;
            EyeHeights[id] = m.h;
            lit[id] = m.lit;
            Sprinting[id] = m.sprint && m.h > 1.25f;
            lastMove[id] = now;
        }
        else if (message[0] == 'a')
        {
            var a = JsonUtility.FromJson<Command>(message.Substring(1));
            if (a != null && a.epoch == epochs[id] && a.action != null &&
                a.action.Length <= 64 && Finite(a.value)) OnAction?.Invoke(id, a.action, a.value);
        }
    }

    void ReceiveServer(string message)
    {
        if (!Connected && message[0] == 'w')
        {
            if (!message.StartsWith(Welcome,StringComparison.Ordinal) ||
                !int.TryParse(message.Substring(Welcome.Length),out int id) || id <= 0 || id >= Count)
                throw new InvalidDataException("원정대 버전이 다릅니다. 같은 빌드로 참가하세요.");
            LocalId = id;
            Connected = Present[id] = Alive[id] = lit[id] = true;
            View.enabled = ears.enabled = true;
            Status = "원정대 참가";
            OnJoined?.Invoke(id);
        }
        else if (Connected && message[0] == 's') OnSnapshot?.Invoke(message.Substring(1));
        else if (Connected && message[0] == 'f')
        {
            var cue = JsonUtility.FromJson<Feedback>(message.Substring(1));
            if (cue != null) OnFeedback?.Invoke(cue.kind, cue.hp);
        }
        else if (Connected && message[0] == 'n')
        {
            var sound = JsonUtility.FromJson<SoundEvent>(message.Substring(1));
            if (sound != null) OnWorldSound?.Invoke(sound.epoch,sound.at,sound.kind);
        }
        else if (Connected && message[0] == 'r')
        {
            Roster roster = JsonUtility.FromJson<Roster>(message.Substring(1));
            if (roster?.present?.Length != Count || roster.members?.Length != Count) return;
            for (int i = 0; i < Count; ++i)
            {
                var m = roster.members[i];
                if (roster.present[i] && !Valid(m)) continue;
                bool wasPresent = Present[i];
                Present[i] = roster.present[i];
                if (Present[i])
                {
                    if (!wasPresent) OnJoined?.Invoke(i);
                    if (i == LocalId && m.epoch != epochs[i]) Place(i, m.p);
                    if (i != LocalId) { Positions[i] = m.p; Aims[i] = m.q; EyeHeights[i] = m.h; lit[i] = m.lit; Sprinting[i]=m.sprint; }
                    epochs[i] = m.epoch;
                    SetAlive(i, m.alive);
                }
                else if (wasPresent) { Alive[i] = false; OnLeft?.Invoke(i); }
            }
        }
    }

    public void SendAction(string action, float value)
    {
        if (!Connected) return;
        if (Authority) OnAction?.Invoke(LocalId, action, value);
        else
        {
            SendServer("m" + JsonUtility.ToJson(CurrentPose(LocalId)));
            SendServer("a" + JsonUtility.ToJson(new Command { epoch = epochs[LocalId], action = action, value = value }));
        }
    }

    void SendServer(string frame)
    {
        try { server?.Send(frame); }
        catch (IOException) { Lost("호스트 연결이 지연되어 종료되었습니다."); }
    }

    public void Broadcast(string snapshot)
    {
        if (listener != null) Relay("s" + snapshot);
    }
    public void SendFeedback(int id, string kind, int hp)
    {
        if (!Authority || !Present[id]) return;
        if (id == LocalId) OnFeedback?.Invoke(kind, hp);
        else
        {
            try { peers[id]?.Send("f" + JsonUtility.ToJson(new Feedback { kind=kind, hp=hp })); }
            catch (IOException) { RemovePeer(id); }
        }
    }
    public void SendWorldSound(int epoch, Vector3 at, string kind)
    {
        if (!Authority) return;
        OnWorldSound?.Invoke(epoch,at,kind);
        if (listener != null) Relay("n" + JsonUtility.ToJson(new SoundEvent { epoch=epoch, at=at, kind=kind }));
    }
    void Relay(string frame)
    {
        for (int i = 1; i < Count; ++i)
        {
            if (!Present[i]) continue;
            try { peers[i]?.Send(frame); }
            catch (IOException) { RemovePeer(i); }
        }
    }

    void Walk()
    {
        int id = LocalId;
        bool living = Present[id] && Alive[id];
        walker.enabled = living;
        Sprinting[id] = false;
        if (!living) return;
        float dt = Mathf.Min(.1f, Time.deltaTime);
        bool active = inputEnabled && Application.isFocused;
        if (active)
        {
            yaw += Input.GetAxisRaw("Mouse X") * 2f;
            pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * 2f, -85f, 85f);
            if (Input.GetKeyDown(KeyCode.F) && (LanternAvailable?.Invoke(id) ?? true)) lit[id] = !lit[id];
        }
        bool crouch = active && (Input.GetKey(KeyCode.C) || Input.GetKey(KeyCode.LeftControl));
        if (!crouch && walker.height < 1.7f) crouch = BlockedAbove();
        float height = crouch ? 1.12f : 1.78f;
        if (Mathf.Abs(walker.height - height) > .01f)
        {
            walker.height = height;
            walker.center = Vector3.up * (height / 2);
        }
        EyeHeights[id] = Mathf.MoveTowards(EyeHeights[id], crouch ? CrouchEye : StandingEye, 4 * dt);
        float x = 0, z = 0;
        if (active)
        {
            x = (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0);
            z = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0);
        }
        bool sprint = active && !crouch && !winded && (x != 0 || z != 0) && Input.GetKey(KeyCode.LeftShift);
        Sprinting[id] = sprint;
        if (InDungeon && sprint)
        {
            Stamina = Mathf.Max(0, Stamina - dt / 5f);
            recoverAt = Time.time + 1f;
            if (Stamina <= 0) winded = true;
        }
        else if (Time.time >= recoverAt)
        {
            Stamina = Mathf.Min(1, Stamina + dt * (crouch ? .24f : .16f));
            if (Stamina >= .36f) winded = false;
        }
        float speed = crouch ? 1.6f : sprint ? 5.25f : winded ? 2.6f : 3.15f;
        Vector3 velocity = Quaternion.Euler(0,yaw,0) * Vector3.ClampMagnitude(new Vector3(x, 0, z), 1) * speed;
        if (walker.isGrounded && fallSpeed <= 0)
            fallSpeed = active && !crouch && Input.GetKeyDown(KeyCode.Space) ? 5.5f : -2f;
        else fallSpeed = Mathf.Max(-24f, fallSpeed - 18f * dt);
        velocity.y = fallSpeed;
        CollisionFlags contacts = walker.Move(velocity * dt);
        if ((contacts & CollisionFlags.Above) != 0 && fallSpeed > 0) fallSpeed = 0;
        Positions[id] = walker.transform.position;
        Aims[id] = Quaternion.Euler(pitch,yaw,0);
        if (Positions[id].y < spawns[id].y - 14f) Place(id, spawns[id]);
    }

    bool BlockedAbove()
    {
        Vector3 feet = walker.transform.position;
        int hits = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * .9f, feet + Vector3.up * 1.49f,
            .275f, headroom, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits; ++i) if (headroom[i] != walker) return true;
        return hits == headroom.Length;
    }

    void DrawFigures()
    {
        if (Alive[LocalId]) spectating = LocalId;
        else if (!Present[spectating] || !Alive[spectating] || Input.GetKeyDown(KeyCode.Tab))
        {
            for (int n = 1; n <= Count; ++n)
            {
                int next = (spectating + n) % Count;
                if (Present[next] && Alive[next]) { spectating = next; break; }
            }
        }
        View.transform.SetPositionAndRotation(Eye(spectating), Aims[spectating]);
        handLamp.SetActive(Present[spectating] && Alive[spectating] && lit[spectating] &&
            (LanternAvailable?.Invoke(spectating) ?? true));
        for (int i = 0; i < Count; ++i)
        {
            bool visible = i != spectating && Present[i] && Alive[i];
            figures[i].Show(visible);
            if (visible) figures[i].Pose(Positions[i], Aims[i], EyeHeights[i], lit[i] && (LanternAvailable?.Invoke(i) ?? true));
        }
    }
}
