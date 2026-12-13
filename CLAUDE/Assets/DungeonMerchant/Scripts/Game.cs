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
    public Ledger ledger;
    public int serial;   // 원정 차수. 바뀌면 이전 원정의 장물과 적을 모두 버린다.
    public int mapSeed;  // 이번 던전의 씨앗. 참가자도 같은 숫자로 같은 던전을 짓는다.
    private int nextLootId;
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
        Data.Preload();
        QualitySettings.pixelLightCount = Mathf.Max(QualitySettings.pixelLightCount, 6);   // 벽 횃불 여러 개가 한 방을 비춘다
        var go = new GameObject("던전 상인");
        DontDestroyOnLoad(go);
        go.AddComponent<Game>();
        go.AddComponent<Hud>();
        go.AddComponent<Sfx>();
    }

    private void Awake()
    {
        I = this;
        ledger = new Ledger();
        Physics.IgnoreLayerCollision(Merc.Layer, Loot.Layer);
        Physics.IgnoreLayerCollision(Merc.Layer, Merc.CorpseLayer);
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
        menuCam.clearFlags = CameraClearFlags.SolidColor; menuCam.backgroundColor = new Color(0.16f, 0.11f, 0.20f);
        menuCam.farClipPlane = 200f; menuCam.fieldOfView = 60f;
        // 시작 메뉴 뒤로 마을 광장과 길드 본관이 보인다.
        camGo.transform.SetPositionAndRotation(new Vector3(7.5f, 2.4f, -9f), Quaternion.Euler(-3, -32, 0));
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
        if (World.Town) World.Town.gameObject.SetActive(true);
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
        if (Net.IsHost && InDungeon)
        {
            // 원정 도중에 들어온 사람은 값을 치르지 않은 1성으로 합류한다.
            if (m.race < 0) m.race = Ledger.DefaultRace;
            m.star = 0;
            int hp = Ledger.MercHp(m.race, m.star);
            m.SetAuthoritative(hp, hp, true, -1, -1, -1, -1, -1);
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
        if (phase == Phase.Dungeon)
        {
            bool anyAlive = false;
            foreach (var m in mercs.Values)
            {
                if (m.alive && m.transform.position.y < -4f) DamageMerc(m, 999);   // 구덩이에 떨어졌다
                anyAlive |= m.alive;
            }
            // 오래 머물수록 적이 늘어난다. 한 번에 하나씩, 의뢰의 최대 위험도까지.
            waveTimer -= Time.deltaTime;
            if (waveTimer <= 0f) { var quest = Ledger.Quests[ledger.quest]; waveTimer = quest.waveSeconds; if (!Monster.Frozen) SpawnFoe(quest, quest.powerMax, true); }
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
        if (!ledger.Depart(HireCost())) return;
        var quest = Ledger.Quests[ledger.quest];
        foreach (var m in mercs.Values) if (m.race < 0) { m.race = Ledger.DefaultRace; m.star = 0; }
        serial++;
        ClearExpedition();

        mapSeed = rng.Next(1, int.MaxValue);
        World.BuildDungeon(mapSeed, quest.rooms, quest.chests, quest.bodies, quest.mines, quest.pits);

        var spots = new List<Vector3>(World.LootSpots);
        nextLootId = 0;
        for (int n = 0; n < quest.loot && spots.Count > 0; n++)
        {
            int pick = rng.Next(spots.Count); var p = spots[pick]; spots.RemoveAt(pick);
            // 깊이 들어갈수록 두 손으로 들어야 하는 큰 장물이 많다.
            float depth = Mathf.Clamp01(Vector3.Distance(p, World.Entrance) / (World.GD * World.Cell));
            bool big = rng.NextDouble() < quest.bigChance * (0.3f + 1.4f * depth);
            SpawnLoot(Loot.Roll(rng, Loot.FloorWeight, big), p, Vector3.zero);
        }

        // 적 배치. 의뢰마다 위험도 예산이 있고 적마다 드는 위험도가 다르다. 예산이 찰 때까지 비율대로 뽑아 놓는다.
        nextFoeId = 0; spareChest = quest.chests; waveTimer = quest.waveSeconds;
        while (SpawnFoe(quest, quest.powerStart, false)) { }

        foreach (var m in mercs.Values) { int hp = Ledger.MercHp(m.race, m.star); m.SetAuthoritative(hp, hp, true, -1, -1, -1, -1, -1); }
        World.Wagon.ResetOpen();
        SetPhase(Phase.Dungeon);
        Banner(quest.name);
    }

    /// 지금 모인 사람들이 고른 용병 값의 합. 출발할 때 금고에서 나간다.
    public int HireCost()
    {
        int cost = 0;
        foreach (var m in mercs.Values) if (m.race >= 0) cost += Ledger.Stars[Mathf.Clamp(m.star, 0, Ledger.Stars.Length - 1)].cost;
        return cost;
    }

    public Loot SpawnLoot(int kind, Vector3 pos, Vector3 velocity)
    {
        int id = nextLootId++;
        var l = loot[id] = Loot.Create(id, kind, pos, Loot.Defs[kind].maxDurability, Ledger.RollGrade(rng), Ledger.RollSwing(rng));
        if (velocity != Vector3.zero) l.body.linearVelocity = velocity;
        return l;
    }

    private void EndExpedition(bool returned)
    {
        int cargo = 0;
        if (returned)
            foreach (var l in loot.Values)
                if (l.state == Loot.St.World && World.Wagon.Contains(l.transform.position)) { ledger.AddCargo(l.kind, l.durability, l.grade, l.swing, l.known); cargo++; }
        string sales = ledger.EndExpedition(rng);
        ClearExpedition();
        foreach (var m in mercs.Values) m.SetAuthoritative(Merc.TownHp, Merc.TownHp, true, -1, -1, -1, -1, -1);
        SetPhase(Phase.Town);
        string result = returned ? "귀환했다. 화물 " + cargo + "점이 상점에 들어왔다." : "전멸했다. 이번 원정의 화물은 없다.";
        if (sales != "") result += " " + sales;
        Banner(ledger.Overdue ? result + " 상납 기한이다." : result + " 남은 원정 " + ledger.expeditionsLeft + "회.");
    }

    private int nextFoeId, spareChest; private float waveTimer;
    public static readonly float SpawnFar = Data.F("monster.spawn_far_m");

    /// 살아 있는 적의 위험도 합.
    public int FoePower() { int sum = 0; foreach (var f in monsters.Values) if (f.state != Monster.S.Dead) sum += f.Info.power; return sum; }

    /// 예산 안에서 적 하나를 뽑아 놓는다. 더 놓을 수 없으면 false.
    /// late면 원정 도중에 늘어나는 적이다: 돌아다니는 적만, 모든 용병에게서 먼 방에 나온다.
    private bool SpawnFoe(Ledger.Quest quest, int budget, bool late)
    {
        if (nextFoeId >= 250) return false;
        int room = budget - FoePower();
        var count = new int[Monster.Kinds.Length];
        foreach (var f in monsters.Values) if (f.state != Monster.S.Dead) count[f.type]++;
        var posts = World.PatrolPoints.FindAll(p =>
        {
            if (Vector3.Distance(p, World.Entrance) <= 12f) return false;
            foreach (var f in monsters.Values) if (Vector3.Distance(f.transform.position, p) < 3f) return false;
            if (late) foreach (var m in mercs.Values) if (m.alive && Vector3.Distance(m.transform.position, p) < SpawnFar) return false;
            return true;
        });
        var nooks = World.Nooks.FindAll(n => { foreach (var f in monsters.Values) if (Vector3.Distance(f.transform.position, n.pos) < 2f) return false; return true; });
        float total = 0f; var weight = new float[Monster.Kinds.Length];
        for (int t = 0; t < weight.Length; t++)
        {
            bool fits = Monster.Kinds[t].power <= room && count[t] < Monster.Kinds[t].maxCount;
            if (t == Monster.Mimic) fits &= !late && spareChest < World.ChestSpots.Count; else fits &= posts.Count > 0;
            weight[t] = fits ? quest.foeWeight[t] : 0f; total += weight[t];
        }
        if (total <= 0f) return false;
        int type = 0; double roll = rng.NextDouble() * total;
        for (int t = 0; t < weight.Length; t++) { roll -= weight[t]; if (roll < 0) { type = t; break; } }
        int id = nextFoeId++;
        if (type == Monster.Mimic) { var s = World.ChestSpots[spareChest++]; monsters[id] = Monster.Create(id, type, s.pos, s.yaw, true); }
        else if (type == Monster.Goblin && !late && nooks.Count > 0 && rng.NextDouble() < quest.asleepChance) { var s = nooks[rng.Next(nooks.Count)]; monsters[id] = Monster.Create(id, type, s.pos, s.yaw, true); }
        else monsters[id] = Monster.Create(id, type, posts[rng.Next(posts.Count)], rng.Next(360), false);
        return true;
    }

    private void ClearExpedition()
    {
        foreach (var l in loot.Values) if (l) Destroy(l.gameObject);
        foreach (var m in monsters.Values) if (m) Destroy(m.gameObject);
        loot.Clear(); monsters.Clear(); Loot.Recent.Clear();
    }

    /// 날려 보내는 힘. 맞는 쪽 화면에서 실제로 밀려난다.
    public void Push(Merc m, Vector3 v) { m.SetPush((byte)(m.pushSerial + 1), v); }

    /// 낙석. 밑에 있던 사람과 적은 깔리고, 깨지는 장물은 박살 난다.
    public void Rockfall(Vector3 pos)
    {
        foreach (var m in mercs.Values)
        {
            if (!m.alive) continue;
            float d = Vector3.Distance(m.Chest, pos);
            if (d > Mine.Radius) continue;
            float k = d / Mine.Radius; var away = (m.Chest - pos).normalized; away.y = 0f;
            DamageMerc(m, Mathf.RoundToInt(Mathf.Lerp(9f, 3f, k)), away * Mathf.Lerp(3f, 6f, k) + Vector3.up * 1.5f);
        }
        foreach (var f in monsters.Values) if (Vector3.Distance(f.transform.position, pos) < Mine.Radius) f.Hurt(6, null);
        var near = new List<Loot>();
        foreach (var l in loot.Values) if (l.state == Loot.St.World && Vector3.Distance(l.transform.position, pos) < Mine.Radius) near.Add(l);
        foreach (var l in near)
        {
            l.body.AddExplosionForce(3f, pos, Mine.Radius, 0.2f, ForceMode.VelocityChange);
            if (l.Info.fragile) DamageLoot(l, Mathf.RoundToInt(Mathf.Lerp(120f, 40f, Vector3.Distance(l.transform.position, pos) / Mine.Radius)));
        }
    }

    /// 통나무 함정. 크게 다치진 않지만 멀리 날아간다. 그 끝에 뭐가 있는지는 운이다.
    public void LogSwing(Vector3 pos, Vector3 dir)
    {
        foreach (var m in mercs.Values)
            if (m.alive && Vector3.Distance(m.transform.position, pos) < 1.8f) DamageMerc(m, 1, dir * 15f + Vector3.up * 5.5f);
        foreach (var f in monsters.Values) if (f.IsAwake && Vector3.Distance(f.transform.position, pos) < 1.8f) f.Knock(dir, null);
        foreach (var l in loot.Values) if (l.state == Loot.St.World && Vector3.Distance(l.transform.position, pos) < 1.8f) l.body.AddForce(dir * 8f + Vector3.up * 3f, ForceMode.VelocityChange);
    }

    /// 종 함정. 아무도 다치지 않지만 굴 안의 적이 전부 이리로 온다.
    public void Bell(Vector3 pos)
    {
        foreach (var f in monsters.Values) f.Alarm(pos);
        Banner("종이 울렸다. 뭔가 몰려온다.");
    }

    /// 깨지는 장물이 충격을 받았다. 상태가 0이 되면 박살 난다.
    public void DamageLoot(Loot l, int amount)
    {
        if (!loot.ContainsKey(l.id)) return;
        l.durability -= amount;
        if (l.durability > 0) return;
        Sfx.Play(Sfx.Shatter, l.transform.position, 1f);
        loot.Remove(l.id);
        Destroy(l.gameObject);
    }

    public void DamageMerc(Merc m, int damage, Vector3 push = default)
    {
        if (!m.alive) return;
        if (push != Vector3.zero) Push(m, push);
        int hp = Mathf.Max(0, m.hp - damage);
        if (hp > 0) { m.SetAuthoritative(hp, m.maxHp, true, m.slots[1], m.slots[2], m.slots[3], m.slots[4], m.twoHanded); return; }
        DropAll(m);
        m.SetAuthoritative(0, m.maxHp, false, -1, -1, -1, -1, -1);
    }

    private void DropAll(Merc m)
    {
        foreach (var l in loot.Values)
            if (l.state == Loot.St.Held && l.holder == m.id) l.Release(m.transform.position + Vector3.up * 0.8f, Vector3.zero);
        m.SetAuthoritative(m.hp, m.maxHp, m.alive, -1, -1, -1, -1, -1);
    }

    private static void Unhand(Merc m, int item)
    {
        var s = m.slots;
        m.SetAuthoritative(m.hp, m.maxHp, m.alive, s[1] == item ? -1 : s[1], s[2] == item ? -1 : s[2], s[3] == item ? -1 : s[3], s[4] == item ? -1 : s[4], m.twoHanded == item ? -1 : m.twoHanded);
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
                case Req.Hire:
                {
                    // 100의 자리는 여성 몸 여부다.
                    bool female = r.a >= 100; int race = r.a % 100 / 10, star = r.a % 10;
                    if (r.a < 0 || race < 0 || race >= Ledger.Races.Length || !Ledger.Races[race].selectable || star >= Ledger.Stars.Length) break;
                    m.race = race; m.star = star; m.female = female;
                    ledger.notice = (m.Seat + 1) + "P: " + Ledger.Races[race].name + " " + Ledger.StarText(star) + " 용병을 골랐다. 출발할 때 " + Ledger.Stars[star].cost + "G를 낸다.";
                    break;
                }
                case Req.Quest: ledger.SelectQuest(r.a); break;
                case Req.Depart: BeginExpedition(); break;
                case Req.Appraise: ledger.Appraise(r.a); break;
                case Req.List: ledger.List(r.a); break;
                case Req.Ask: ledger.ChangeAsk(r.a, Mathf.RoundToInt(r.p.x)); break;
                case Req.QuickSell: ledger.QuickSell(r.a); break;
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
                if (!item || item.state != Loot.St.World || item.thief || m.twoHanded >= 0) return;
                if (Vector3.Distance(item.transform.position, m.Chest) > Merc.Reach + 1.5f) return;
                if (Ledger.Races[m.race < 0 ? Ledger.HumanRace : m.race].priceSight) item.known = true;
                if (item.Info.twoHanded && !Ledger.Races[m.race < 0 ? Ledger.HumanRace : m.race].oneSlot)   // 힘센 종족은 큰 장물도 허리띠 칸에 넣는다
                {
                    item.Hold(sender, Loot.TwoHandSlot);
                    m.SetAuthoritative(m.hp, m.maxHp, true, m.slots[1], m.slots[2], m.slots[3], m.slots[4], item.id);
                    return;
                }
                int free = m.slots[1] < 0 ? 1 : m.slots[2] < 0 ? 2 : m.slots[3] < 0 ? 3 : m.slots[4] < 0 ? 4 : -1;
                if (free < 0) return;
                item.Hold(sender, free);
                m.SetAuthoritative(m.hp, m.maxHp, true, free == 1 ? item.id : m.slots[1], free == 2 ? item.id : m.slots[2], free == 3 ? item.id : m.slots[3], free == 4 ? item.id : m.slots[4], -1);
                break;

            case Req.Drop:
                if (!item || item.state != Loot.St.Held || item.holder != sender) return;
                var at = Vector3.Distance(r.p, m.Chest) < 3.5f ? r.p : m.Chest;
                Unhand(m, item.id);
                item.Release(at, Vector3.ClampMagnitude(r.v, 11f));
                break;

            case Req.Swing:
                if (!item || item.state != Loot.St.Held || item.holder != sender || !item.Info.weapon) return;
                const int mask = World.SolidMask | (1 << Monster.Layer);
                if (!Physics.SphereCast(r.p, 0.25f, r.v.normalized, out var hit, 2.3f, mask, QueryTriggerInteraction.Ignore)) return;
                var foe = hit.collider.GetComponentInParent<Monster>();
                if (foe) foe.Hurt(1, m);
                if (--item.durability > 0) return;
                Unhand(m, item.id);
                loot.Remove(item.id);
                Destroy(item.gameObject);
                break;

            case Req.Door:
                if (r.a < 0 || r.a >= World.Doors.Count) return;
                var door = World.Doors[r.a];
                if (Vector3.Distance(door.Center, m.transform.position) < 4f) door.Set(!door.open, m.transform.position);
                break;

            case Req.Chest:
                if (r.a >= 1000)
                {
                    // 상자인 줄 알았던 것
                    if (monsters.TryGetValue(r.a - 1000, out var mimic) && Vector3.Distance(mimic.transform.position, m.transform.position) < 4f) mimic.Poke(m);
                    return;
                }
                if (r.a < 0 || r.a >= World.Chests.Count) return;
                var chest = World.Chests[r.a];
                if (chest.opened || Vector3.Distance(chest.transform.position, m.transform.position) > 4f) return;
                chest.opened = true;
                int lo = Data.I(chest.body ? "dungeon.body_items_min" : "dungeon.chest_items_min"), hi = Data.I(chest.body ? "dungeon.body_items_max" : "dungeon.chest_items_max");
                for (int n = rng.Next(lo, Mathf.Max(lo, hi) + 1); n > 0; n--)
                {
                    if (chest.body)
                    {
                        // 모험가의 유품: 주머니, 반지, 가끔은 아직 쓸 만한 검
                        float turn = (float)rng.NextDouble() * 360f;
                        SpawnLoot(Loot.Roll(rng, Loot.BodyWeight), chest.transform.position + Vector3.up * 0.6f, Quaternion.Euler(0, turn, 0) * Vector3.forward * 1.3f + Vector3.up * 2.8f);
                        continue;
                    }
                    var toss = chest.transform.forward * 1.6f + Vector3.up * 3.2f + chest.transform.right * (float)(rng.NextDouble() - 0.5) * 2f;
                    SpawnLoot(Loot.Roll(rng, Loot.ChestWeight), chest.transform.position + Vector3.up * 0.75f, toss);
                }
                break;

            case Req.Shove:
                var fwd = r.v; fwd.y = 0f; fwd.Normalize();
                foreach (var other in mercs.Values)
                {
                    if (other == m || !other.alive) continue;
                    var to = other.transform.position - m.transform.position; to.y = 0f;
                    if (to.magnitude < 1.9f && Vector3.Angle(fwd, to) < 55f) Push(other, fwd * 7.5f + Vector3.up * 3f);
                }
                foreach (var f in monsters.Values)
                {
                    var to = f.transform.position - m.transform.position; to.y = 0f;
                    if (to.magnitude < 2.1f && Vector3.Angle(fwd, to) < 55f) f.Knock(fwd, m);
                }
                break;

            case Req.Lever:
                if (Vector3.Distance(m.transform.position, World.WagonPos) > 6f) return;
                foreach (var other in mercs.Values)
                    if (other.alive && Vector3.Distance(other.transform.position, World.WagonPos) > 9f) { Banner("살아 있는 용병이 모두 마차 곁에 모여야 한다."); return; }
                float kg = World.Wagon.Load();
                if (kg > Wagon.Capacity + 0.01f) { Banner("짐이 너무 무겁다 (" + kg.ToString("0.#") + " / " + Wagon.Capacity + "kg). 덜어내야 말이 끈다."); return; }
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
        var quest = Ledger.Quests[Mathf.Max(0, ledger.quest)];
        w.WriteValueSafe(mapSeed);
        w.WriteValueSafe((byte)quest.rooms); w.WriteValueSafe((byte)quest.chests); w.WriteValueSafe((byte)quest.bodies); w.WriteValueSafe((byte)quest.mines); w.WriteValueSafe((byte)quest.pits);
        ulong doorOpen = 0, doorSide = 0; uint chestOpen = 0, mineArmed = 0, mineSpent = 0;
        for (int i = 0; i < World.Doors.Count; i++) { if (World.Doors[i].open) doorOpen |= 1UL << i; if (World.Doors[i].side > 0) doorSide |= 1UL << i; }
        for (int i = 0; i < World.Chests.Count; i++) if (World.Chests[i].opened) chestOpen |= 1u << i;
        for (int i = 0; i < World.Mines.Count; i++) { if (World.Mines[i].state == 1) mineArmed |= 1u << i; if (World.Mines[i].state == 2) mineSpent |= 1u << i; }
        w.WriteValueSafe(doorOpen); w.WriteValueSafe(doorSide); w.WriteValueSafe(chestOpen); w.WriteValueSafe(mineArmed); w.WriteValueSafe(mineSpent);
        w.WriteValueSafe(bannerSerial); w.WriteValueSafe(banner ?? "");
        w.WriteValueSafe(World.Wagon.closed);
        ledger.Write(w);

        w.WriteValueSafe((byte)mercs.Count);
        foreach (var m in mercs.Values)
        {
            w.WriteValueSafe(m.id);
            m.WriteState(w);
            w.WriteValueSafe((short)m.hp); w.WriteValueSafe((short)m.maxHp); w.WriteValueSafe(m.alive);
            w.WriteValueSafe((short)m.slots[1]); w.WriteValueSafe((short)m.slots[2]); w.WriteValueSafe((short)m.slots[3]); w.WriteValueSafe((short)m.slots[4]);
            w.WriteValueSafe((short)m.twoHanded);
            w.WriteValueSafe(m.pushSerial); w.WriteValueSafe(m.push);
            w.WriteValueSafe((sbyte)m.race); w.WriteValueSafe((byte)(m.star | (m.female ? 0x80 : 0)));
        }

        w.WriteValueSafe((short)loot.Count);
        foreach (var l in loot.Values)
        {
            w.WriteValueSafe((short)l.id); w.WriteValueSafe((byte)l.kind); w.WriteValueSafe((byte)l.state);
            w.WriteValueSafe((byte)l.durability); w.WriteValueSafe((byte)l.grade); w.WriteValueSafe((byte)l.swing); w.WriteValueSafe(l.holder); w.WriteValueSafe((byte)l.slot);
            w.WriteValueSafe(l.transform.position); w.WriteValueSafe(l.transform.rotation);
        }

        w.WriteValueSafe((byte)monsters.Count);
        foreach (var f in monsters.Values)
        {
            w.WriteValueSafe((byte)f.id); w.WriteValueSafe((byte)f.type); w.WriteValueSafe((byte)((int)f.state | (f.bashing ? 0x80 : 0)));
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
        r.ReadValueSafe(out int seed);
        r.ReadValueSafe(out byte qRooms); r.ReadValueSafe(out byte qChests); r.ReadValueSafe(out byte qBodies); r.ReadValueSafe(out byte qMines); r.ReadValueSafe(out byte qPits);
        r.ReadValueSafe(out ulong doorOpen); r.ReadValueSafe(out ulong doorSide); r.ReadValueSafe(out uint chestOpen); r.ReadValueSafe(out uint mineArmed); r.ReadValueSafe(out uint mineSpent);
        r.ReadValueSafe(out int bser); r.ReadValueSafe(out string btext);
        r.ReadValueSafe(out bool wagonClosed);
        if (ser != serial) { ClearExpedition(); serial = ser; }
        ledger.Read(r);
        mapSeed = seed;
        if (seed != 0 && seed != World.BuiltSeed) World.BuildDungeon(seed, qRooms, qChests, qBodies, qMines, qPits);
        for (int i = 0; i < World.Doors.Count; i++) { World.Doors[i].side = (doorSide & (1UL << i)) != 0 ? 1 : -1; World.Doors[i].open = (doorOpen & (1UL << i)) != 0; }
        for (int i = 0; i < World.Chests.Count; i++) World.Chests[i].opened = (chestOpen & (1u << i)) != 0;
        for (int i = 0; i < World.Mines.Count; i++) World.Mines[i].state = (byte)((mineSpent & (1u << i)) != 0 ? 2 : (mineArmed & (1u << i)) != 0 ? 1 : 0);
        SetPhase((Phase)ph);
        World.Wagon.closed = wagonClosed;
        if (bser != bannerSerial) { bannerSerial = bser; banner = btext; bannerUntil = Time.time + 4.5f; }

        seenMercs.Clear();
        r.ReadValueSafe(out byte mercCount);
        for (int i = 0; i < mercCount; i++)
        {
            r.ReadValueSafe(out ulong id);
            bool added = !mercs.TryGetValue(id, out var m);
            if (added) m = AddMerc(id);
            seenMercs.Add(id);
            bool fresh = !m.isLocal && m.netPos == m.transform.position;
            m.ReadState(r, !m.isLocal);
            if (fresh) m.transform.position = m.netPos;
            r.ReadValueSafe(out short hp); r.ReadValueSafe(out short maxHp); r.ReadValueSafe(out bool alive);
            r.ReadValueSafe(out short s1); r.ReadValueSafe(out short s2); r.ReadValueSafe(out short s3); r.ReadValueSafe(out short s4); r.ReadValueSafe(out short two);
            m.SetAuthoritative(hp, maxHp, alive, s1, s2, s3, s4, two);
            r.ReadValueSafe(out byte pushSerial); r.ReadValueSafe(out Vector3 push);
            m.SetPush(pushSerial, push, !added);
            r.ReadValueSafe(out sbyte race); r.ReadValueSafe(out byte star);
            m.race = race; m.star = star & 0x7f; m.female = (star & 0x80) != 0;
        }
        goneMercs.Clear();
        foreach (var id in mercs.Keys) if (!seenMercs.Contains(id)) goneMercs.Add(id);
        foreach (var id in goneMercs) { Destroy(mercs[id].gameObject); mercs.Remove(id); }

        seenIds.Clear();
        r.ReadValueSafe(out short lootCount);
        for (int i = 0; i < lootCount; i++)
        {
            r.ReadValueSafe(out short id); r.ReadValueSafe(out byte kind); r.ReadValueSafe(out byte st);
            r.ReadValueSafe(out byte dur); r.ReadValueSafe(out byte grade); r.ReadValueSafe(out byte swing); r.ReadValueSafe(out ulong holder); r.ReadValueSafe(out byte slot);
            r.ReadValueSafe(out Vector3 pos); r.ReadValueSafe(out Quaternion rot);
            if (!loot.TryGetValue(id, out var l)) loot[id] = l = Loot.Create(id, kind, pos, dur, grade, swing);
            seenIds.Add(id);
            l.durability = dur;
            l.ApplyNet((Loot.St)st, holder, slot, pos, rot);
        }
        goneIds.Clear();
        foreach (var id in loot.Keys) if (!seenIds.Contains(id)) goneIds.Add(id);
        foreach (var id in goneIds)
        {
            var broken = loot[id];
            if (InDungeon && broken.Info.fragile && broken.state == Loot.St.World) Sfx.Play(Sfx.Shatter, broken.transform.position, 1f);
            Destroy(broken.gameObject); loot.Remove(id);
        }

        seenIds.Clear();
        r.ReadValueSafe(out byte foeCount);
        for (int i = 0; i < foeCount; i++)
        {
            r.ReadValueSafe(out byte id); r.ReadValueSafe(out byte type); r.ReadValueSafe(out byte st);
            r.ReadValueSafe(out sbyte hp); r.ReadValueSafe(out Vector3 pos); r.ReadValueSafe(out float yaw);
            var foeState = (Monster.S)(st & 0x7F);
            if (!monsters.TryGetValue(id, out var f)) monsters[id] = f = Monster.Create(id, type, pos, yaw, foeState == Monster.S.Sleep);
            seenIds.Add(id);
            f.state = foeState; f.bashing = (st & 0x80) != 0; f.hp = hp; f.netPos = pos; f.netYaw = yaw;
        }
        goneIds.Clear();
        foreach (var id in monsters.Keys) if (!seenIds.Contains(id)) goneIds.Add(id);
        foreach (var id in goneIds) { Destroy(monsters[id].gameObject); monsters.Remove(id); }
    }
}
