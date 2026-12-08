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
    readonly float[] useAfter = new float[4], shieldUntil = new float[4];
    readonly int[] shieldItem = { -1, -1, -1, -1 };
    readonly int[] incomingSlots = new int[4];
    readonly Vector3[] previousFeet = new Vector3[4];
    readonly float[] stride = new float[4];
    readonly bool[] pursued = new bool[4];
    static readonly string[] Destinations = { "버려진 폐광", "지하 예배당" };

    [Serializable]
    class Frame
    {
        public RunState run;
        public int[] hp, held, selected, belt;
        public bool[] consumed, guardAlive, caches;
        public int ambushState;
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
        party.OnFeedback = PersonalFeedback;
        party.OnWorldSound = (epoch, at, kind) => {
            if (epoch == run.epoch && run.stage == Stage.Expedition) world.SoundAt(at,kind);
        };
        world.OnSound = (at, kind) => party.SendWorldSound(run.epoch, at, kind);
        party.LanternAvailable = id => run.stage != Stage.Expedition || cart.ActiveSlot(id) == 0;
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
        ClearLocalFeedback();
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
        if (run.stage == Stage.Expedition) cart.Spill(id, party.Positions[id]);
        shieldItem[id] = -1;
        health[id] = 0;
        twist[id] = 0;
    }

    void Rebuild(bool host)
    {
        cart.Clear();
        party.InDungeon = run.stage == Stage.Expedition;
        if (run.stage == Stage.Expedition)
        {
            world.Dungeon(run.destination,run.seed);
            cart.Setup(world.CartOrigin, world.LootSpawns, run.seed, host);
        }
        else world.Village();
        party.View.clearFlags = CameraClearFlags.SolidColor;
        party.View.backgroundColor = RenderSettings.fogColor;
        panel = "";
        lotScroll = Vector2.zero;
        Array.Clear(twist, 0, 4);
        Array.Clear(useAfter, 0, 4);
        Array.Clear(shieldUntil, 0, 4);
        Array.Clear(stride, 0, 4);
        Array.Clear(pursued, 0, 4);
        pursuedHere = false;
        escapedUntil = 0;
        for (int i = 0; i < shieldItem.Length; i++) shieldItem[i] = -1;
        shownEpoch = run.epoch;
        for (int i = 0; i < 4; i++)
        {
            if (!party.Present[i]) continue;
            if (host)
            {
                health[i] = 3;
                party.Place(i, world.Spawn(i));
                previousFeet[i] = party.Positions[i];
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
        ClearLocalFeedback();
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
                if (Input.GetKeyDown(KeyCode.T)) Request("toss");
                if (Input.GetKeyDown(KeyCode.B)) Request("stow");
                for (int slot = 0; slot < 4; slot++)
                    if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + slot)) ||
                        Input.GetKeyDown((KeyCode)((int)KeyCode.Keypad1 + slot))) Request("slot", slot);
                if (Input.GetMouseButtonDown(0)) Request("use");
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
                Vector3 feet = party.Positions[i];
                if (party.Sprinting[i])
                {
                    stride[i] += Mathf.Min(Vector3.Distance(feet, previousFeet[i]), 2f);
                    if (stride[i] >= 2.6f) { stride[i] = 0; world.MakeNoise(feet, 10f); }
                }
                else stride[i] = 0;
                previousFeet[i] = feet;
                if (cart.IsHolding(i)) cart.Hold(i, party.Eye(i), party.Aims[i], twist[i]);
                twist[i] = 0;
            }
            if (survivors == 0) FinishOuting(true);
            else
            {
                cart.TickThrown(party.Positions, active, HitByCargo, CargoNoise, party.EyeHeights);
                for (int i=0; i<4; i++) active[i] = party.Present[i] && health[i] > 0;
                world.TickGuards(party.Positions, active, Hit, party.EyeHeights);
                for (int i=0; i<4; i++)
                {
                    bool now = health[i] > 0 && active[i] && world.IsPursued(i);
                    if (now != pursued[i] && active[i] && health[i] > 0) Cue(i, now ? "pursuit" : "escape");
                    pursued[i] = now;
                }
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

    void PersonalFeedback(string kind, int hp)
    {
        health[party.LocalId] = Mathf.Clamp(hp, 0, 3);
        LocalFeedback(kind);
    }

    void Cue(int id, string kind) { party.SendFeedback(id, kind, health[id]); }

    void CargoNoise(Vector3 position, string kind)
    {
        world.MakeNoise(position, kind == "chest" ? 12 : 15);
        party.SendWorldSound(run.epoch,position,kind);
    }

    void HitByCargo(int id, string item)
    {
        if (!party.Present[id] || health[id] <= 0) return;
        cart.Release(id);
        Damage(id, true, "날아온 " + item + "에 " + (id+1) + "번 용병이 쓰러졌다.");
    }

    void Hit(int id, Vector3 attacker)
    {
        if (health[id] <= 0) return;
        Vector3 incoming = Vector3.ProjectOnPlane(attacker - party.Positions[id], Vector3.up);
        Vector3 facing = Vector3.ProjectOnPlane(party.Aims[id] * Vector3.forward, Vector3.up);
        if (Time.time < shieldUntil[id] && shieldItem[id] >= 0 &&
            cart.HeldItem(id) == shieldItem[id] && Vector3.Dot(incoming.normalized, facing.normalized) >= .35f)
        {
            Cue(id, "block");
            return;
        }
        Damage(id, false, "용병 한 명이 쓰러졌다.");
    }

    void Damage(int id, bool cargo, string deathMessage)
    {
        health[id]--;
        string kind = health[id] == 0 ? (cargo ? "cargoDeath" : "death") : (cargo ? "cargoHit" : "hit");
        Cue(id, kind);
        if (health[id] > 0) return;
        cart.Spill(id, party.Positions[id]);
        shieldItem[id] = -1;
        party.SetAlive(id, false);
        Say(deathMessage);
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

    void UseHeld(int id)
    {
        if (Time.time < useAfter[id]) return;
        string use = cart.HeldUse(id);
        useAfter[id] = Time.time + .25f;
        if (use == "sword")
        {
            useAfter[id] = Time.time + .8f;
            cart.AnimateUse(id, use);
            int struck = world.StrikeGuard(party.Eye(id), party.Aims[id] * Vector3.forward);
            Cue(id, struck < 0 ? "swing" : world.Guards[struck].gameObject.activeSelf ? "strike" : "down");
        }
        else if (use == "shield")
        {
            shieldItem[id] = cart.HeldItem(id);
            shieldUntil[id] = Time.time + .85f;
            useAfter[id] = Time.time + 1.2f;
            cart.AnimateUse(id, use);
            Cue(id, "guard");
        }
        else if (use == "potion")
        {
            if (health[id] == 3) { Cue(id, "healthy"); return; }
            if (cart.Drink(id))
            {
                health[id]++;
                Cue(id, "heal");
            }
        }
        else Cue(id, cart.IsHolding(id) ? "goods" : "empty");
    }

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
                shieldItem[id] = -1;
                if (cart.IsHolding(id)) cart.Release(id);
                else
                {
                    Vector3 eye = party.Eye(id), aim = party.Aims[id] * Vector3.forward;
                    int cache = cart.ClosedCache(eye,aim);
                    if (cache >= 0) cart.OpenCache(cache);
                    else if (!cart.TryGrab(id,eye,aim) && cart.NoPickupSpace(id,eye,aim))
                        Cue(id, cart.SlotItem(id,1)>=0 && cart.SlotItem(id,2)>=0 && cart.SlotItem(id,3)>=0 ? "full" : "space3");
                }
                break;
            case "toss":
                if (run.stage == Stage.Expedition && !cart.Closing && cart.Toss(id,party.Aims[id]*Vector3.forward))
                    shieldItem[id] = -1;
                break;
            case "drop":
                if (run.stage == Stage.Expedition) { shieldItem[id] = -1; cart.Release(id); }
                break;
            case "stow":
                if (run.stage != Stage.Expedition || cart.Closing) break;
                int item = cart.HeldItem(id);
                if (cart.Stow(id)) { shieldItem[id] = -1; Cue(id, "stowed"); }
                else Cue(id, item < 0 ? "empty" : cart.IsBulky(item) ? "large" : "full");
                break;
            case "slot":
                if (run.stage != Stage.Expedition || cart.Closing || value < 0 || value > 3) break;
                if (cart.SelectSlot(id, (int)value, party.Eye(id), party.Aims[id]))
                {
                    shieldItem[id] = -1;
                    Cue(id, (int)value == 0 ? "lantern" : cart.IsHolding(id) ? "equipped" : "empty");
                }
                else Cue(id, cart.IsBulky(cart.HeldItem(id)) ? "large" : "blockedspace");
                break;
            case "use":
                if (run.stage == Stage.Expedition && !cart.Closing) UseHeld(id);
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
            frame.selected = new int[4];
            frame.belt = new int[16];
            for (int i=0;i<4;i++)
            {
                frame.held[i] = cart.HeldItem(i);
                frame.selected[i] = cart.ActiveSlot(i);
                for (int s=0;s<4;s++) frame.belt[i*4+s] = cart.SlotItem(i,s);
            }
            frame.consumed = new bool[cart.Items.Length];
            frame.caches = new bool[cart.Items.Length];
            for (int i=0;i<frame.consumed.Length;i++)
            {
                frame.consumed[i] = cart.Consumed(i);
                frame.caches[i] = cart.CacheOpen(i);
            }
            frame.ambushState = world.AmbushState;
            frame.guardAlive = new bool[world.Guards.Length];
            for (int i=0;i<frame.guardAlive.Length;i++) frame.guardAlive[i] = world.Guards[i].gameObject.activeSelf;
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
        world.ApplyAmbushState(frame.ambushState);
        for (int i=0;i<cart.Items.Length;i++)
        {
            if (frame.caches[i] && !cart.CacheOpen(i)) cart.OpenCache(i);
            cart.SyncConsumed(i,frame.consumed[i]);
        }
        for (int i=0;i<4;i++) cart.SyncHeld(i,frame.held[i]);
        for (int i=0;i<4;i++)
        {
            Array.Copy(frame.belt, i*4, incomingSlots, 0, 4);
            cart.SyncBelt(i,frame.selected[i],incomingSlots);
        }
        for (int i=0;i<Mathf.Min(frame.items.Length,cart.Items.Length);i++)
            cart.ApplyItem(i,frame.items[i],frame.itemRotations[i]);
        for (int i=0;i<Mathf.Min(frame.guards.Length,world.Guards.Length);i++)
        {
            world.Guards[i].gameObject.SetActive(frame.guardAlive[i]);
            world.Guards[i].SetPositionAndRotation(frame.guards[i],frame.guardRotations[i]);
        }
    }
}
