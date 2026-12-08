using System;
using UnityEngine;

public partial class MerchantGame : MonoBehaviour
{
    Party party;
    World world;
    Cart cart;
    Camera preview;
    RunState run = new RunState();
    int[] health = new int[4];
    bool[] active = new bool[4];
    int shownEpoch = -1;
    float nextSnapshot;
    bool inSession;
    bool waitingForState;
    string panel = "";
    string address = "127.0.0.1";
    string message = "";
    int announcement;
    float messageUntil;
    float[] twist = new float[4];
    static readonly string[] Destinations = { "버려진 폐광", "지하 예배당" };

    [Serializable]
    class Frame
    {
        public RunState run;
        public int[] hp, held;
        public bool closing;
        public float ramp;
        public Vector3[] items, guards;
        public Quaternion[] itemRotations, guardRotations;
        public string message;
        public int messageId;
    }

    void Awake()
    {
        Application.runInBackground = true;
        Application.targetFrameRate = 60;
        world = gameObject.AddComponent<World>();
        cart = gameObject.AddComponent<Cart>();
        party = gameObject.AddComponent<Party>();
        party.OnAction = Act;
        party.OnSnapshot = Receive;
        party.OnJoined = Joined;
        party.OnLeft = Left;
        var cameraObject = new GameObject("Village overlook");
        preview = cameraObject.AddComponent<Camera>();
        preview.fieldOfView = 53;
        preview.transform.position = new Vector3(12, 8, -14);
        preview.transform.LookAt(new Vector3(-1, 1.3f, 3));
        world.Village();
        preview.clearFlags = CameraClearFlags.SolidColor;
        preview.backgroundColor = RenderSettings.fogColor;
    }

    void StartSession(int mode)
    {
        panel = "";
        run = new RunState();
        shownEpoch = -1;
        announcement = 0;
        message = "";
        messageUntil = 0;
        waitingForState = mode == 2;
        if (mode == 2) party.Join(address.Trim());
        else if (mode == 1) party.Host();
        else party.Solo();
        if (party.Connected && party.Authority) Rebuild(true);
    }

    void Joined(int id)
    {
        if (!party.Authority) return;
        health[id] = run.stage == Stage.Expedition ? 0 : 3;
        party.Place(id, world.Spawn(id));
        party.SetAlive(id, health[id] > 0);
        nextSnapshot = 0;
    }

    void Left(int id)
    {
        if (!party.Authority) return;
        cart.Release(id);
        health[id] = 0;
        twist[id] = 0;
    }

    void Rebuild(bool host)
    {
        cart.Clear();
        if (run.stage == Stage.Expedition)
        {
            world.Dungeon(run.destination);
            cart.Setup(world.CartOrigin, world.LootSpawns, run.seed, host);
        }
        else world.Village();
        party.View.clearFlags = CameraClearFlags.SolidColor;
        party.View.backgroundColor = RenderSettings.fogColor;
        panel = "";
        lotScroll = Vector2.zero;
        Array.Clear(twist, 0, 4);
        shownEpoch = run.epoch;
        for (int i = 0; i < 4; i++)
        {
            if (!party.Present[i]) continue;
            if (host)
            {
                health[i] = 3;
                party.Place(i, world.Spawn(i));
                party.SetAlive(i, true);
            }
        }
        Physics.SyncTransforms();
    }

    void LeaveSession()
    {
        party.Stop();
        ReturnToTitle();
    }

    void ReturnToTitle()
    {
        cart.Clear();
        world.Village();
        panel = "";
        inSession = false;
        waitingForState = false;
        shownEpoch = -1;
        message = "";
        preview.enabled = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void Update()
    {
        bool canMove = party.Connected && !waitingForState && panel == "" && !Ending;
        party.EnableInput(canMove);
        party.Pump();
        if (!party.Connected)
        {
            if (inSession) ReturnToTitle();
            preview.enabled = true;
            return;
        }
        inSession = true;
        preview.enabled = waitingForState;
        if (waitingForState) return;
        if (Input.GetKeyDown(KeyCode.Escape) && !Ending)
            panel = panel == "" ? "pause" : "";
        if (panel != "" && panel != "pause" && !AtFacility(party.LocalId, panel)) panel = "";

        if (panel == "" && !Ending && health[party.LocalId] > 0)
        {
            if (run.stage == Stage.Village && Input.GetKeyDown(KeyCode.E))
            {
                panel = Facility(party.LocalId);
                lotScroll = Vector2.zero;
            }
            if (run.stage == Stage.Expedition)
            {
                if (Input.GetKeyDown(KeyCode.E)) Request("grab");
                if (Input.GetKeyDown(KeyCode.Q)) Request("drop");
                if (Input.GetKeyDown(KeyCode.R)) Request("turn", 15);
                if (Input.GetKeyDown(KeyCode.G)) Request("return");
            }
        }
        if (!party.Authority) return;
        run.TickSales(Time.deltaTime);
        if (run.stage == Stage.Expedition)
        {
            int survivors = 0;
            for (int i=0; i<4; i++)
            {
                active[i] = party.Present[i] && health[i] > 0;
                if (!active[i]) continue;
                survivors++;
                if (cart.IsHolding(i)) cart.Hold(i, party.Eye(i), party.Aims[i], twist[i]);
                twist[i] = 0;
            }
            if (survivors == 0) FinishOuting(true);
            else
            {
                world.TickGuards(party.Positions, active, Hit, party.EyeHeights);
                if (!AnySurvivor()) FinishOuting(true);
                else if (cart.ReadyToLeave && Gathered()) FinishOuting(false);
            }
        }
        if (Time.unscaledTime >= nextSnapshot)
        {
            nextSnapshot = Time.unscaledTime + 0.10f;
            Broadcast();
        }
    }

    bool Ending { get { return run.stage == Stage.Paid || run.stage == Stage.Bankrupt; } }
    bool ClientClosing;
    bool Closing { get { return party.Authority ? cart.Closing : ClientClosing; } }

    void Hit(int id)
    {
        if (health[id] <= 0) return;
        health[id]--;
        if (health[id] > 0) return;
        cart.Release(id);
        party.SetAlive(id, false);
        Say("용병 한 명이 쓰러졌다.");
    }

    bool AnySurvivor()
    {
        for (int i=0; i<4; i++) if (party.Present[i] && health[i] > 0) return true;
        return false;
    }
    bool Gathered()
    {
        for (int i=0; i<4; i++)
            if (party.Present[i] && health[i] > 0 && !cart.Near(party.Positions[i])) return false;
        return true;
    }

    void FinishOuting(bool wiped)
    {
        var cargo = wiped ? Array.Empty<string>() : cart.Cargo();
        if (!run.Return(cargo)) return;
        Rebuild(true);
        Say(wiped ? "용병단이 전멸했다. 이번 원정의 짐을 잃었다." : "마을 도착  ·  회수품 " + cargo.Length + "점");
    }

    string Facility(int id)
    {
        if (AtFacility(id,"board")) return "board";
        if (AtFacility(id,"appraise")) return "appraise";
        if (AtFacility(id,"stall")) return "stall";
        return AtFacility(id,"recruit") ? "recruit" : "";
    }
    bool AtFacility(int id, string facility)
    {
        Vector3 spot;
        switch (facility)
        {
            case "board": spot = world.Board; break;
            case "appraise": spot = world.Appraisal; break;
            case "stall": spot = world.Stall; break;
            case "recruit": spot = world.Recruit; break;
            default: return false;
        }
        return run.stage == Stage.Village && (party.Positions[id] - spot).sqrMagnitude <= 9;
    }

    void Request(string type, float value = 0) { party.SendAction(run.epoch + "/" + type, value); }
    void Act(int id, string command, float value)
    {
        if (!party.Authority || id < 0 || id >= 4 || !party.Present[id] || health[id] < 1 || Ending) return;
        var parts = command.Split('/');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int epoch) || epoch != run.epoch) return;
        switch (parts[1])
        {
            case "depart":
                if (AtFacility(id,"board") && run.Depart((int)value, UnityEngine.Random.Range(1, 100000000)))
                {
                    Rebuild(true);
                    Say(Destinations[run.destination] + " 도착");
                }
                break;
            case "hire":
                if (AtFacility(id,"recruit") && run.Hire()) Say("인간 용병단 재고용 완료");
                break;
            case "appraise":
                if (AtFacility(id,"appraise") && run.Appraise((int)value, UnityEngine.Random.Range(30,176)))
                {
                    Lot lot = run.lots[(int)value];
                    Say(lot.name + "  ·  감정가 " + lot.price + " G");
                }
                break;
            case "list":
                if (AtFacility(id,"stall") && run.ListForSale((int)value)) Say("가판대에 판매 등록했다.");
                break;
            case "grab":
                if (run.stage != Stage.Expedition || cart.Closing) break;
                if (cart.IsHolding(id)) cart.Release(id);
                else cart.TryGrab(id, party.Eye(id), party.Aims[id] * Vector3.forward);
                break;
            case "drop":
                if (run.stage == Stage.Expedition) cart.Release(id);
                break;
            case "turn":
                if (run.stage == Stage.Expedition && cart.IsHolding(id)) twist[id] += Mathf.Clamp(value,-30,30);
                break;
            case "return":
                if (run.stage != Stage.Expedition || !cart.Near(party.Positions[id])) break;
                if (!Gathered()) Say("생존한 용병이 모두 마차 곁에 모여야 한다.");
                else if (cart.BeginClose()) Say("뒷문을 닫는 중이다. 마차 곁에서 기다리자.");
                break;
        }
        nextSnapshot = 0;
    }

    void Say(string text)
    {
        message = text;
        announcement++;
        messageUntil = Time.unscaledTime + 4;
    }

    void Broadcast()
    {
        bool hasPeer = false;
        for (int i=1;i<4;i++) if (party.Present[i]) hasPeer = true;
        if (!hasPeer) return;
        var frame = new Frame { run=run, hp=health, message=message, messageId=announcement };
        if (run.stage == Stage.Expedition)
        {
            Capture(cart.Items, out frame.items, out frame.itemRotations);
            Capture(world.Guards, out frame.guards, out frame.guardRotations);
            frame.held = new int[4];
            for (int i=0;i<4;i++) frame.held[i] = cart.HeldItem(i);
            frame.ramp=cart.RampAngle;
            frame.closing=cart.Closing;
        }
        party.Broadcast(JsonUtility.ToJson(frame));
    }
    static void Capture(Transform[] objects, out Vector3[] positions, out Quaternion[] rotations)
    {
        positions = new Vector3[objects.Length];
        rotations = new Quaternion[objects.Length];
        for (int i=0;i<objects.Length;i++) { positions[i]=objects[i].position; rotations[i]=objects[i].rotation; }
    }

    void Receive(string json)
    {
        if (party.Authority) return;
        var frame = JsonUtility.FromJson<Frame>(json);
        if (frame == null || frame.run == null || frame.hp == null || frame.hp.Length != 4) return;
        run = frame.run;
        health = frame.hp;
        waitingForState = false;
        if (shownEpoch != run.epoch) Rebuild(false);
        if (frame.messageId != announcement)
        {
            announcement=frame.messageId;
            message=frame.message;
            messageUntil=Time.unscaledTime+4;
        }
        if (run.stage != Stage.Expedition || frame.items == null) return;
        ClientClosing=frame.closing;
        cart.SyncRamp(frame.ramp);
        for (int i=0;i<Mathf.Min(frame.items.Length,cart.Items.Length);i++)
            cart.ApplyItem(i,frame.items[i],frame.itemRotations[i]);
        for (int i=0;i<4;i++) cart.SyncHeld(i,frame.held[i]);
        for (int i=0;i<Mathf.Min(frame.guards.Length,world.Guards.Length);i++)
            world.Guards[i].SetPositionAndRotation(frame.guards[i],frame.guardRotations[i]);
    }
}
