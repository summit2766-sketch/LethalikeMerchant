using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public enum Phase : byte { Menu, Town, Dungeon, Leaving, Wiped }

/// 한 사이클의 진행을 맡는다: 마을 → 출발 → 던전 → 귀환 또는 전멸 → 마을.
/// 씬에 아무것도 두지 않아도 Play를 누르면 스스로 만들어진다.
public sealed class Game : MonoBehaviour
{
    public static Game I;

    public Phase phase = Phase.Menu;
    public Ledger ledger = new Ledger();
    public int serial;   // 원정 차수. 바뀌면 이전 원정의 장물과 적을 모두 버린다.
    public readonly SortedDictionary<ulong, Merc> mercs = new SortedDictionary<ulong, Merc>();
    public readonly Dictionary<int, Loot> loot = new Dictionary<int, Loot>();
    public readonly Dictionary<int, Monster> monsters = new Dictionary<int, Monster>();
    public Merc local;
    public Light sun;
    public string banner = "", menuNotice, address = "127.0.0.1";
    public float bannerUntil;
    public bool joining;

    private Camera menuCam;
    private int bannerSerial;
    private float phaseTimer, sendTimer, joinDeadline;
    private string pendingEnd;
    private readonly System.Random rng = new System.Random();

    public bool InDungeon => phase == Phase.Dungeon || phase == Phase.Leaving || phase == Phase.Wiped;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        if (I) return;
        var go = new GameObject("던전 상인");
        DontDestroyOnLoad(go);
        go.AddComponent<Game>();
        go.AddComponent<Hud>();
    }

    private void Awake()
    {
        I = this;
        Physics.IgnoreLayerCollision(Merc.Layer, Loot.Layer);
        Physics.IgnoreLayerCollision(Monster.Layer, Loot.Layer);
        foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None)) c.gameObject.SetActive(false);   // 씬에 남은 기본 카메라
        World.Build();

        var sunGo = new GameObject("해");
        sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.1f; sun.shadows = LightShadows.Soft;
        sunGo.transform.rotation = Quaternion.Euler(50, -30, 0);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.50f);

        var camGo = new GameObject("메뉴 카메라");
        menuCam = camGo.AddComponent<Camera>();
        menuCam.clearFlags = CameraClearFlags.SolidColor; menuCam.backgroundColor = new Color(0.55f, 0.70f, 0.85f);
        camGo.transform.SetPositionAndRotation(new Vector3(0, 7, -18), Quaternion.Euler(18, 0, 0));
        camGo.AddComponent<AudioListener>();
    }

    private void OnDestroy()
    {
        Net.Stop();
        if (I == this) I = null;
    }

    // ───────── 접속 ─────────

    public void StartSession(NetMode mode)
    {
        if (!Net.Start(mode, address.Trim(), out var error)) { menuNotice = error; return; }
        menuNotice = null;
        if (Net.IsHost)
        {
            ledger = new Ledger(); serial = 0; phase = Phase.Town;
            AddMerc(Net.LocalId);
        }
        else { joining = true; joinDeadline = Time.unscaledTime + 10f; }
    }

    public void EndSession(string reason) { pendingEnd = reason ?? ""; }

    private void FinishSession()
    {
        string reason = pendingEnd; pendingEnd = null;
        ClearExpedition();
        foreach (var m in mercs.Values) if (m) Destroy(m.gameObject);
        mercs.Clear(); local = null; joining = false;
        Net.Stop();
        phase = Phase.Menu; menuNotice = reason; banner = "";
        Hud.Close();
        menuCam.gameObject.SetActive(true);
        sun.enabled = true;
        RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.50f);
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    public void OnJoined(ulong id) { if (!mercs.ContainsKey(id)) AddMerc(id); }

    public void OnLeft(ulong id)
    {
        if (!mercs.TryGetValue(id, out var m)) return;
        DropAll(m);
        mercs.Remove(id);
        Destroy(m.gameObject);
    }

    public Vector3 SpawnPoint(ulong id)
    {
        int i = 0;
        foreach (var key in mercs.Keys) if (key < id) i++;
        return (InDungeon ? World.YardSpawn : World.TownSpawn) + Vector3.right * 1.6f * i;
    }

    private Merc AddMerc(ulong id)
    {
        bool mine = id == Net.LocalId;
        var m = Merc.Create(id, mine, SpawnPoint(id));
        mercs[id] = m;
        if (Net.IsHost && InDungeon && ledger.tier >= 0)
        {
            int hp = Ledger.Tiers[ledger.tier].hp;
            m.SetAuthoritative(hp, hp, true, -1, -1, -1, -1);
        }
        if (mine)
        {
            local = m;
            menuCam.gameObject.SetActive(false);
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        }
        return m;
    }

    // ───────── 매 프레임 ─────────

    private void Update()
    {
        if (pendingEnd != null) { FinishSession(); return; }
        if (joining && Time.unscaledTime > joinDeadline) { EndSession("호스트를 찾지 못했다. 주소와 방화벽을 확인한다."); return; }
        if (phase == Phase.Menu) return;

        if (local && Hud.Panel < 0)
        {
            if (Input.GetKeyDown(KeyCode.Escape)) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        }
        else if (Hud.Panel >= 0 && Input.GetKeyDown(KeyCode.Escape)) Hud.Close();

        if (Net.IsHost) HostUpdate();
        else if (local)
        {
            sendTimer -= Time.unscaledDeltaTime;
            if (sendTimer <= 0f) { sendTimer = 0.05f; Net.SendState(local.WriteState); }
        }
    }

    private void HostUpdate()
    {
        ledger.Tick(Time.deltaTime);
        if (phase == Phase.Dungeon)
        {
            bool anyAlive = false;
            foreach (var m in mercs.Values) anyAlive |= m.alive;
            if (mercs.Count > 0 && !anyAlive) { phase = Phase.Wiped; phaseTimer = 3f; Banner("용병단이 전멸했다. 마차의 화물도 잃었다."); }
        }
        else if (phase == Phase.Leaving || phase == Phase.Wiped)
        {
            phaseTimer -= Time.deltaTime;
            if (phaseTimer <= 0f) EndExpedition(phase == Phase.Leaving);
        }
        sendTimer -= Time.unscaledDeltaTime;
        if (sendTimer <= 0f) { sendTimer = 1f / 15f; Net.SendSnapshot(WriteSnapshot); }
    }

    private void SetPhase(Phase next)
    {
        bool was = InDungeon;
        phase = next;
        if (InDungeon == was) return;
        Hud.Close();
        if (local) local.Teleport(SpawnPoint(local.id));
    }

    public void Banner(string text) { banner = text; bannerSerial++; bannerUntil = Time.time + 4.5f; }

    // ───────── 원정 (호스트) ─────────

    private void BeginExpedition()
    {
        if (!ledger.Depart()) return;
        var quest = Ledger.Quests[ledger.quest]; var tier = Ledger.Tiers[ledger.tier];
        serial++;
        ClearExpedition();

        var spots = new List<Vector3>(World.LootSpots);
        for (int n = 0; n < quest.loot && spots.Count > 0; n++)
        {
            int pick = rng.Next(spots.Count); var p = spots[pick]; spots.RemoveAt(pick);
            // 깊이 들어갈수록 두 손으로 들어야 하는 큰 장물이 많다.
            float depth = Mathf.Clamp01((p.z - World.Entrance.z) / World.Depth);
            int kind;
            if (rng.NextDouble() < quest.bigChance * (0.3f + 1.4f * depth)) kind = rng.NextDouble() < depth ? 4 : 3;
            else { double roll = rng.NextDouble(); kind = roll < 0.4 ? 0 : roll < 0.75 ? 1 : 2; }
            loot[n] = Loot.Create(n, kind, p, Loot.Defs[kind].weapon ? Ledger.SwordDurability : 0);
        }

        var posts = World.PatrolPoints.FindAll(p => Vector3.Distance(p, World.Entrance) > 24f);
        for (int n = 0; n < quest.goblins + quest.orcs && posts.Count > 0; n++)
        {
            int pick = rng.Next(posts.Count); var p = posts[pick]; posts.RemoveAt(pick);
            monsters[n] = Monster.Create(n, n < quest.goblins ? 0 : 1, p);
        }

        foreach (var m in mercs.Values) m.SetAuthoritative(tier.hp, tier.hp, true, -1, -1, -1, -1);
        World.Wagon.ResetOpen();
        SetPhase(Phase.Dungeon);
        Banner(quest.name + " — " + tier.name);
    }

    private void EndExpedition(bool returned)
    {
        int cargo = 0;
        if (returned)
            foreach (var l in loot.Values)
                if (l.state == Loot.St.World && World.Wagon.Contains(l.transform.position)) { ledger.AddCargo(l.kind, l.durability); cargo++; }
        ledger.EndExpedition();
        ClearExpedition();
        foreach (var m in mercs.Values) m.SetAuthoritative(10, 10, true, -1, -1, -1, -1);
        SetPhase(Phase.Town);
        string result = returned ? "귀환했다. 화물 " + cargo + "점이 상점에 들어왔다." : "전멸했다. 이번 원정의 화물은 없다.";
        Banner(ledger.Overdue ? result + " 상납 기한이다." : result + " 남은 원정 " + ledger.expeditionsLeft + "회.");
    }

    private void ClearExpedition()
    {
        foreach (var l in loot.Values) if (l) Destroy(l.gameObject);
        foreach (var m in monsters.Values) if (m) Destroy(m.gameObject);
        loot.Clear(); monsters.Clear();
    }

    public void DamageMerc(Merc m, int damage)
    {
        if (!m.alive) return;
        int hp = Mathf.Max(0, m.hp - damage);
        if (hp > 0) { m.SetAuthoritative(hp, m.maxHp, true, m.slots[1], m.slots[2], m.slots[3], m.twoHanded); return; }
        DropAll(m);
        m.SetAuthoritative(0, m.maxHp, false, -1, -1, -1, -1);
    }

    private void DropAll(Merc m)
    {
        foreach (var l in loot.Values)
            if (l.state == Loot.St.Held && l.holder == m.id) l.Release(m.transform.position + Vector3.up * 0.8f, Vector3.zero);
        m.SetAuthoritative(m.hp, m.maxHp, m.alive, -1, -1, -1, -1);
    }

    private static void Unhand(Merc m, int item)
    {
        var s = m.slots;
        m.SetAuthoritative(m.hp, m.maxHp, m.alive, s[1] == item ? -1 : s[1], s[2] == item ? -1 : s[2], s[3] == item ? -1 : s[3], m.twoHanded == item ? -1 : m.twoHanded);
    }

    // ───────── 요청 처리 ─────────

    /// 내 입력을 호스트에게 맡긴다. 내가 호스트면 바로 처리한다.
    public void Request(Req r)
    {
        if (Net.IsHost) HandleRequest(Net.LocalId, r);
        else Net.SendRequest(r);
    }

    public void HandleRequest(ulong sender, Req r)
    {
        if (!Net.IsHost || !mercs.TryGetValue(sender, out var m)) return;
        if (phase == Phase.Town)
        {
            switch (r.type)
            {
                case Req.Hire: ledger.Hire(r.a); break;
                case Req.Quest: ledger.SelectQuest(r.a); break;
                case Req.Depart: BeginExpedition(); break;
                case Req.Appraise: ledger.Appraise(r.a, rng); break;
                case Req.List: ledger.List(r.a); break;
                case Req.Tribute: ledger.PayTribute(); break;
                case Req.Bankrupt: ledger.Bankrupt(); break;
            }
            return;
        }
        if (phase != Phase.Dungeon || !m.alive) return;
        loot.TryGetValue(r.a, out var item);
        switch (r.type)
        {
            case Req.Pickup:
                if (!item || item.state != Loot.St.World || m.twoHanded >= 0) return;
                if (Vector3.Distance(item.transform.position, m.Chest) > Merc.Reach + 1.5f) return;
                if (item.Info.twoHanded)
                {
                    item.Hold(sender, Loot.TwoHandSlot);
                    m.SetAuthoritative(m.hp, m.maxHp, true, m.slots[1], m.slots[2], m.slots[3], item.id);
                    return;
                }
                int free = m.slots[1] < 0 ? 1 : m.slots[2] < 0 ? 2 : m.slots[3] < 0 ? 3 : -1;
                if (free < 0) return;
                item.Hold(sender, free);
                m.SetAuthoritative(m.hp, m.maxHp, true, free == 1 ? item.id : m.slots[1], free == 2 ? item.id : m.slots[2], free == 3 ? item.id : m.slots[3], -1);
                break;

            case Req.Drop:
                if (!item || item.state != Loot.St.Held || item.holder != sender) return;
                var at = Vector3.Distance(r.p, m.Chest) < 3.5f ? r.p : m.Chest;
                Unhand(m, item.id);
                item.Release(at, Vector3.ClampMagnitude(r.v, 4f));
                break;

            case Req.Swing:
                if (!item || item.state != Loot.St.Held || item.holder != sender || !item.Info.weapon) return;
                const int mask = (1 << 0) | (1 << Monster.Layer);
                if (!Physics.SphereCast(r.p, 0.25f, r.v.normalized, out var hit, 2.3f, mask, QueryTriggerInteraction.Ignore)) return;
                var foe = hit.collider.GetComponentInParent<Monster>();
                if (foe) foe.Hurt(1, m);
                if (--item.durability > 0) return;
                Unhand(m, item.id);
                loot.Remove(item.id);
                Destroy(item.gameObject);
                break;

            case Req.Lever:
                if (Vector3.Distance(m.transform.position, World.WagonPos) > 6f) return;
                foreach (var other in mercs.Values)
                    if (other.alive && Vector3.Distance(other.transform.position, World.WagonPos) > 9f) { Banner("살아 있는 용병이 모두 마차 곁에 모여야 한다."); return; }
                World.Wagon.closed = true;
                phase = Phase.Leaving; phaseTimer = 2.8f;
                Banner("경사로를 접는다. 짐칸 밖의 물건은 두고 간다.");
                break;
        }
    }

    // ───────── 동기화 ─────────

    public void ReadMercState(ulong sender, FastBufferReader r)
    {
        if (mercs.TryGetValue(sender, out var m) && !m.isLocal) m.ReadState(r, true);
    }

    private void WriteSnapshot(FastBufferWriter w)
    {
        w.WriteValueSafe((byte)phase); w.WriteValueSafe(serial);
        w.WriteValueSafe(bannerSerial); w.WriteValueSafe(banner ?? "");
        w.WriteValueSafe(World.Wagon.closed);
        ledger.Write(w);

        w.WriteValueSafe((byte)mercs.Count);
        foreach (var m in mercs.Values)
        {
            w.WriteValueSafe(m.id);
            m.WriteState(w);
            w.WriteValueSafe((short)m.hp); w.WriteValueSafe((short)m.maxHp); w.WriteValueSafe(m.alive);
            w.WriteValueSafe((short)m.slots[1]); w.WriteValueSafe((short)m.slots[2]); w.WriteValueSafe((short)m.slots[3]);
            w.WriteValueSafe((short)m.twoHanded);
        }

        w.WriteValueSafe((short)loot.Count);
        foreach (var l in loot.Values)
        {
            w.WriteValueSafe((short)l.id); w.WriteValueSafe((byte)l.kind); w.WriteValueSafe((byte)l.state);
            w.WriteValueSafe((byte)l.durability); w.WriteValueSafe(l.holder); w.WriteValueSafe((byte)l.slot);
            w.WriteValueSafe(l.transform.position); w.WriteValueSafe(l.transform.rotation);
        }

        w.WriteValueSafe((byte)monsters.Count);
        foreach (var f in monsters.Values)
        {
            w.WriteValueSafe((byte)f.id); w.WriteValueSafe((byte)f.type); w.WriteValueSafe((byte)f.state);
            w.WriteValueSafe((sbyte)f.hp); w.WriteValueSafe(f.netPos); w.WriteValueSafe(f.netYaw);
        }
    }

    private readonly HashSet<ulong> seenMercs = new HashSet<ulong>();
    private readonly HashSet<int> seenIds = new HashSet<int>();
    private readonly List<ulong> goneMercs = new List<ulong>();
    private readonly List<int> goneIds = new List<int>();

    public void ReadSnapshot(FastBufferReader r)
    {
        if (Net.Mode != NetMode.Client || pendingEnd != null) return;
        joining = false;
        r.ReadValueSafe(out byte ph); r.ReadValueSafe(out int ser);
        r.ReadValueSafe(out int bser); r.ReadValueSafe(out string btext);
        r.ReadValueSafe(out bool wagonClosed);
        if (ser != serial) { ClearExpedition(); serial = ser; }
        ledger.Read(r);
        SetPhase((Phase)ph);
        World.Wagon.closed = wagonClosed;
        if (bser != bannerSerial) { bannerSerial = bser; banner = btext; bannerUntil = Time.time + 4.5f; }

        seenMercs.Clear();
        r.ReadValueSafe(out byte mercCount);
        for (int i = 0; i < mercCount; i++)
        {
            r.ReadValueSafe(out ulong id);
            if (!mercs.TryGetValue(id, out var m)) m = AddMerc(id);
            seenMercs.Add(id);
            bool fresh = !m.isLocal && m.netPos == m.transform.position;
            m.ReadState(r, !m.isLocal);
            if (fresh) m.transform.position = m.netPos;
            r.ReadValueSafe(out short hp); r.ReadValueSafe(out short maxHp); r.ReadValueSafe(out bool alive);
            r.ReadValueSafe(out short s1); r.ReadValueSafe(out short s2); r.ReadValueSafe(out short s3); r.ReadValueSafe(out short two);
            m.SetAuthoritative(hp, maxHp, alive, s1, s2, s3, two);
        }
        goneMercs.Clear();
        foreach (var id in mercs.Keys) if (!seenMercs.Contains(id)) goneMercs.Add(id);
        foreach (var id in goneMercs) { Destroy(mercs[id].gameObject); mercs.Remove(id); }

        seenIds.Clear();
        r.ReadValueSafe(out short lootCount);
        for (int i = 0; i < lootCount; i++)
        {
            r.ReadValueSafe(out short id); r.ReadValueSafe(out byte kind); r.ReadValueSafe(out byte st);
            r.ReadValueSafe(out byte dur); r.ReadValueSafe(out ulong holder); r.ReadValueSafe(out byte slot);
            r.ReadValueSafe(out Vector3 pos); r.ReadValueSafe(out Quaternion rot);
            if (!loot.TryGetValue(id, out var l)) loot[id] = l = Loot.Create(id, kind, pos, dur);
            seenIds.Add(id);
            l.durability = dur;
            l.ApplyNet((Loot.St)st, holder, slot, pos, rot);
        }
        goneIds.Clear();
        foreach (var id in loot.Keys) if (!seenIds.Contains(id)) goneIds.Add(id);
        foreach (var id in goneIds) { Destroy(loot[id].gameObject); loot.Remove(id); }

        seenIds.Clear();
        r.ReadValueSafe(out byte foeCount);
        for (int i = 0; i < foeCount; i++)
        {
            r.ReadValueSafe(out byte id); r.ReadValueSafe(out byte type); r.ReadValueSafe(out byte st);
            r.ReadValueSafe(out sbyte hp); r.ReadValueSafe(out Vector3 pos); r.ReadValueSafe(out float yaw);
            if (!monsters.TryGetValue(id, out var f)) monsters[id] = f = Monster.Create(id, type, pos);
            seenIds.Add(id);
            f.state = (Monster.S)st; f.hp = hp; f.netPos = pos; f.netYaw = yaw;
        }
        goneIds.Clear();
        foreach (var id in monsters.Keys) if (!seenIds.Contains(id)) goneIds.Add(id);
        foreach (var id in goneIds) { Destroy(monsters[id].gameObject); monsters.Remove(id); }
    }
}
