using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

/// 프로젝트를 처음 열 때 필요한 씬과 재질을 만들고, 사이클 전체를 자동으로 한 바퀴 돌려 보는 점검을 제공한다.
/// 메뉴: Dungeon Merchant → 사이클 자동 점검
[InitializeOnLoad]
public static class Setup
{
    private const string ScenePath = "Assets/DungeonMerchant/Main.unity";
    private const string MatPath = "Assets/DungeonMerchant/Resources/Base.mat";
    private const string RoughPath = "Assets/DungeonMerchant/Resources/Rough.mat";
    private const string SmokeKey = "DungeonMerchant.Smoke";

    static Setup()
    {
        EditorApplication.delayCall += Prepare;
        if (SessionState.GetBool(SmokeKey, false)) EditorApplication.update += SmokeTick;
        if (SessionState.GetString(NetKey, "") != "") EditorApplication.update += NetTick;
    }

    public static void Prepare()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!File.Exists(MatPath))
        {
            // 빌드에도 Standard 셰이더가 들어가도록 재질 하나를 Resources에 둔다.
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")), MatPath);
        }
        if (!File.Exists(RoughPath))
        {
            // 돌 질감용. 요철 표현이 빌드에서 빠지지 않게 미리 켜 둔 재질을 둔다.
            var rough = new Material(Shader.Find("Standard"));
            rough.EnableKeyword("_NORMALMAP");
            AssetDatabase.CreateAsset(rough, RoughPath);
        }
        if (!File.Exists(ScenePath))
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            EditorSceneManager.SaveScene(scene, ScenePath);
        }
        var scenes = EditorBuildSettings.scenes;
        if (scenes.Length != 1 || scenes[0].path != ScenePath)
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();
    }

    // ───────── 자동 점검 ─────────

    private static int step, expected; private static double wait; private static int errors; private static string firstError;
    private static readonly List<string> log = new List<string>();

    [MenuItem("Dungeon Merchant/사이클 자동 점검")]
    public static void Smoke()
    {
        Prepare();
        EditorSceneManager.OpenScene(ScenePath);
        SessionState.SetBool(SmokeKey, true);
        EditorApplication.EnterPlaymode();
    }

    private static void Fail(string why)
    {
        Debug.LogError("SMOKE FAIL: " + why);
        Finish(1);
    }

    private static void Finish(int code)
    {
        SessionState.SetBool(SmokeKey, false);
        Monster.Frozen = false;
        EditorApplication.update -= SmokeTick;
        Application.logMessageReceived -= OnLog;
        foreach (var line in log) Debug.Log("SMOKE " + line);
        if (code == 0) Debug.Log("SMOKE PASS");
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }

    private static void OnLog(string message, string stack, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error && type != LogType.Assert) return;
        if (message.StartsWith("SMOKE")) return;
        errors++;
        if (firstError == null) firstError = message + "\n" + stack;
    }

    private static bool Wait(double seconds)
    {
        if (wait == 0) { wait = EditorApplication.timeSinceStartup + seconds; return true; }
        if (EditorApplication.timeSinceStartup < wait) return true;
        wait = 0; return false;
    }

    private static bool CanDraw => SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

    private static void Shot(Camera cam, string name, int w, int h)
    {
        var rt = new RenderTexture(w, h, 24);
        var old = cam.targetTexture;
        cam.targetTexture = rt; cam.Render(); cam.targetTexture = old;
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
        RenderTexture.active = null;
        Directory.CreateDirectory("Logs");
        File.WriteAllBytes("Logs/" + name + ".png", tex.EncodeToPNG());
    }

    /// 천장을 걷어 내고 위에서 내려다본 던전 지도.
    private static void MapShot(string name)
    {
        var hidden = new List<Renderer>();
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            if (r.enabled && (r.name == "천장" || r.name == "들보")) { r.enabled = false; hidden.Add(r); }
        var go = new GameObject("지도 카메라");
        var cam = go.AddComponent<Camera>();
        float depth = World.GD * World.Cell;
        go.transform.SetPositionAndRotation(World.Entrance + new Vector3(0, 40, depth / 2 - 4), Quaternion.Euler(90, 0, 0));
        cam.orthographic = true; cam.orthographicSize = depth / 2 + 6; cam.farClipPlane = 80; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
        bool fog = RenderSettings.fog; var amb = RenderSettings.ambientLight; bool sun = Game.I.sun.enabled;
        RenderSettings.fog = false; RenderSettings.ambientLight = new Color(0.6f, 0.6f, 0.6f); Game.I.sun.enabled = true;
        Shot(cam, name, 1400, 1300);
        RenderSettings.fog = fog; RenderSettings.ambientLight = amb; Game.I.sun.enabled = sun;
        foreach (var r in hidden) r.enabled = true;
        Object.Destroy(go);
    }

    private static bool Reachable(Vector3 target)
    {
        var path = new NavMeshPath(); target.y = 0f;
        return NavMesh.SamplePosition(target, out var to, 2.5f, NavMesh.AllAreas) && NavMesh.SamplePosition(World.YardSpawn, out var from, 2.5f, NavMesh.AllAreas) &&
               NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
    }

    private static bool Depart(Game g, int quest)
    {
        g.Request(new Req(Req.Hire, 0)); g.Request(new Req(Req.Quest, quest)); g.Request(new Req(Req.Depart));
        var q = Ledger.Quests[quest];
        if (g.phase != Phase.Dungeon) { Fail("출발 실패: " + g.ledger.notice); return false; }
        int foes = q.goblins + q.orcs + q.sleepers + q.mimics;
        log.Add("출발(" + q.name + "): 방 " + World.PatrolPoints.Count + ", 문 " + World.Doors.Count + ", 상자 " + World.Chests.Count + ", 함정 " + World.Mines.Count +
                ", 장물 " + g.loot.Count + ", 적 " + g.monsters.Count);
        if (World.PatrolPoints.Count < q.rooms - 1) { Fail("방 수가 의뢰보다 많이 모자람"); return false; }
        if (g.loot.Count != q.loot || g.monsters.Count != foes || World.Chests.Count != q.chests + q.bodies || World.Mines.Count != q.mines) { int bodyCount = 0; foreach (var c in World.Chests) if (c.body) bodyCount++; log.Add("지도 " + World.Ascii); Fail("장물·적·상자·함정 수가 의뢰와 다름 (시체 " + bodyCount + ", 상자 자리 " + World.ChestSpots.Count + ")"); return false; }
        int blocked = 0;
        foreach (var p in World.PatrolPoints) if (!Reachable(p)) blocked++;
        foreach (var item in g.loot.Values) if (!Reachable(item.transform.position)) blocked++;
        foreach (var c in World.Chests) if (!Reachable(c.transform.position + c.transform.forward * 0.8f)) blocked++;
        foreach (var hd in World.Hides) if (!Reachable(hd.front)) blocked++;
        int lowHides = 0; foreach (var hd in World.Hides) if (hd.low) lowHides++;
        log.Add("은신처 " + World.Hides.Count + "곳 (웅크려 들어가는 곳 " + lowHides + ")");
        if (World.Hides.Count < World.PatrolPoints.Count) { Fail("은신처가 방 수보다 적음"); return false; }
        foreach (var hd in World.Hides)
            if (World.HideAt(hd.box.center - Vector3.up * (hd.box.extents.y - 0.05f), true) < 0 || (hd.low && World.HideAt(hd.box.center - Vector3.up * (hd.box.extents.y - 0.05f), false) >= 0))
            { Fail("은신처 판정이 맞지 않음"); return false; }
        if (blocked > 0)
        {
            log.Add("지도 " + World.Ascii);
            string which = "";
            for (int i = 0; i < World.PatrolPoints.Count; i++) which += (char)('A' + i) + (Reachable(World.PatrolPoints[i]) ? "+" : "-") + " ";
            log.Add("방 도달 " + which);
            string probe = "";
            foreach (var p in new[] { World.YardSpawn, World.Entrance + new Vector3(0, 0, -2), World.Entrance + new Vector3(0, 0, -0.3f), World.CellCenter(World.GW / 2, 0), World.CellCenter(World.GW / 2, 1) })
            {
                bool hit = NavMesh.SamplePosition(p, out var h, 2.5f, NavMesh.AllAreas);
                probe += (hit ? h.position.ToString("F1") : "없음") + (Reachable(p) ? "+" : "-") + " ";
            }
            log.Add("탐침 " + probe);
            int idx = 0;
            foreach (var item in g.loot.Values) { NavMesh.SamplePosition(item.transform.position, out var h, 2.5f, NavMesh.AllAreas); log.Add("장물" + idx++ + " " + item.transform.position.ToString("F1") + ">" + h.position.ToString("F1") + (Reachable(item.transform.position) ? "+" : "-")); }
            if (CanDraw) MapShot("shot_fail");
            Fail("입구에서 닿지 못하는 곳이 " + blocked + "곳 있음"); return false;
        }
        foreach (var f in g.monsters.Values)
            if (!f.GetComponent<NavMeshAgent>() || !f.GetComponent<NavMeshAgent>().isOnNavMesh) { Fail("적이 길 위에 서지 못함: " + f.name); return false; }
        return true;
    }

    private static Loot small, big;

    private static void SmokeTick()
    {
        if (!EditorApplication.isPlaying || !Game.I) return;
        if (step == 0) { Application.logMessageReceived += OnLog; errors = 0; firstError = null; log.Clear(); }
        if (errors > 0) { Fail("실행 중 오류: " + firstError); return; }
        var g = Game.I; var l = g.ledger; var me = g.local;
        switch (step)
        {
            case 0:
                Monster.Frozen = true;
                g.StartSession(NetMode.Solo);
                if (g.phase != Phase.Town || !g.local) { Fail("혼자 시작 실패"); return; }
                step++; break;
            case 1:
                if (Wait(0.5)) return;
                g.Request(new Req(Req.Depart));
                if (g.phase != Phase.Town) { Fail("의뢰와 고용 없이 출발함"); return; }
                g.Request(new Req(Req.Hire, 2));
                if (l.tier == 2) { Fail("20G로 60G 용병단을 고용함"); return; }
                if (!Depart(g, 1)) return;
                if (me.maxHp != Ledger.Tiers[0].hp) { Fail("용병단 체력이 반영되지 않음"); return; }
                step++; break;
            case 2:
                if (Wait(0.6)) return;
                if (Vector3.Distance(me.transform.position, World.YardSpawn) > 3f) { Fail("앞마당으로 이동하지 않음: " + me.transform.position); return; }
                if (CanDraw) { MapShot("shot_map"); me.Teleport(World.Entrance + new Vector3(0, 0.1f, 1.2f)); me.yaw = 0f; me.pitch = 0f; }
                step++; break;
            case 3:
                if (Wait(0.4)) return;
                if (CanDraw) { Shot(me.cam, "shot_entry", 1280, 720); me.Teleport(World.PatrolPoints[0] + Vector3.up * 0.1f); me.yaw = 200f; }
                step++; break;
            case 4:
                if (Wait(0.4)) return;
                if (CanDraw) { Shot(me.cam, "shot_room_a", 1280, 720); me.yaw = 20f; }
                step++; break;
            case 5:
            {
                if (Wait(0.4)) return;
                if (CanDraw)
                {
                    Shot(me.cam, "shot_room_b", 1280, 720);
                    string[] names = { "shot_hide", "shot_closet", "shot_loft" };
                    for (int n = 0; n < 3; n++)
                    {
                        World.Hide hd = World.Hides[0];
                        foreach (var h in World.Hides) if (n == 0 ? (!h.door && h.box.min.y < 1f) : n == 1 ? h.door : (!h.door && h.box.min.y > 1f)) { hd = h; break; }
                        var q = Quaternion.Euler(0, hd.spot.yaw, 0);
                        if (hd.door && hd.door.open == false) hd.door.Set(true, hd.front);
                        me.cam.transform.SetPositionAndRotation(hd.spot.pos + q * new Vector3(1.1f, 1.6f, 3.0f), Quaternion.LookRotation(q * new Vector3(-1.1f, -0.5f, -2.4f)));
                        if (n != 1) Shot(me.cam, names[n], 1280, 720);
                    }
                }
                if (CanDraw)
                {
                    foreach (var h in World.Hides) if (h.door)
                    {
                        var q = Quaternion.Euler(0, h.spot.yaw, 0);
                        me.cam.transform.SetPositionAndRotation(h.spot.pos + q * new Vector3(1.1f, 1.6f, 3.0f), Quaternion.LookRotation(q * new Vector3(-1.1f, -0.5f, -2.4f)));
                        Shot(me.cam, "shot_closet", 1280, 720); h.door.Set(false, h.front); break;
                    }
                }
                // 문
                var door = World.Doors[0]; bool was = door.open;
                me.Teleport(door.Center + door.transform.forward * 1.1f + Vector3.up * 0.1f);
                g.Request(new Req(Req.Door, 0, me.transform.position));
                if (door.open == was) { Fail("문이 여닫히지 않음"); return; }
                // 상자
                var chest = World.Chests[0]; int before = g.loot.Count;
                me.Teleport(chest.transform.position + chest.transform.forward * 1.2f + Vector3.up * 0.1f);
                g.Request(new Req(Req.Chest, 0));
                if (!chest.opened || g.loot.Count <= before) { Fail("상자에서 물건이 나오지 않음"); return; }
                log.Add("상자를 열어 장물 " + (g.loot.Count - before) + "점이 나옴");
                // 모험가 시체
                Chest corpse = null;
                foreach (var c in World.Chests) if (c.body) { corpse = c; break; }
                if (!corpse) { Fail("모험가 시체가 없음"); return; }
                before = g.loot.Count;
                me.Teleport(corpse.transform.position + new Vector3(0.9f, 0.1f, 0));
                g.Request(new Req(Req.Chest, corpse.id));
                if (!corpse.opened || g.loot.Count <= before) { Fail("시체에서 유품이 나오지 않음"); return; }
                log.Add("시체를 뒤져 유품 " + (g.loot.Count - before) + "점이 나옴");
                // 미믹
                Monster mimic = null;
                foreach (var f in g.monsters.Values) if (f.type == Monster.Mimic) mimic = f;
                if (!mimic) { Fail("미믹이 없음"); return; }
                int hp = me.hp;
                me.Teleport(mimic.transform.position + mimic.transform.forward * 1.2f + Vector3.up * 0.1f);
                g.Request(new Req(Req.Chest, 1000 + mimic.id));
                if (mimic.state == Monster.S.Sleep || me.hp >= hp) { Fail("미믹이 물지 않음"); return; }
                log.Add("미믹이 깨어나 물었다: 체력 " + hp + " → " + me.hp);
                // 밀치기로 적을 민다
                me.Teleport(World.YardSpawn);
                var dummy = g.monsters[99] = Monster.Create(99, Monster.Goblin, World.YardSpawn + new Vector3(0, 0, -1.5f), 0, false);
                var at = dummy.transform.position;
                g.Request(new Req(Req.Shove, 0, me.transform.position, Vector3.back));
                if (Vector3.Distance(at, dummy.transform.position) < 0.5f) { Fail("밀치기에 적이 밀리지 않음"); return; }
                // 이후 점검이 방해받지 않게 적을 모두 쓰러뜨린다.
                foreach (var f in g.monsters.Values) f.Hurt(99, null);
                foreach (var f in g.monsters.Values) if (f.state != Monster.S.Dead) { Fail("적이 죽지 않음"); return; }
                // 깨지는 장물
                var jar = g.SpawnLoot(Loot.Jar, World.YardSpawn + new Vector3(3, 1, 0), Vector3.zero);
                g.DamageLoot(jar, 40);
                if (jar.durability != 60) { Fail("깨지는 장물의 상태가 깎이지 않음"); return; }
                g.DamageLoot(jar, 80);
                if (g.loot.ContainsKey(jar.id)) { Fail("깨지는 장물이 박살 나지 않음"); return; }
                // 한 손 장물과 두 손 장물을 하나씩 집어 짐칸에 내려놓는다.
                small = g.SpawnLoot(Loot.Ring, World.YardSpawn + new Vector3(1, 0.5f, 0), Vector3.zero);
                big = g.SpawnLoot(Loot.Plate, World.YardSpawn + new Vector3(2, 0.5f, 0), Vector3.zero);
                me.Teleport(World.YardSpawn);
                g.Request(new Req(Req.Pickup, small.id));
                if (small.state != Loot.St.Held || me.slots[1] != small.id || me.selected != 1) { Fail("한 손 장물 줍기 실패"); return; }
                g.Request(new Req(Req.Pickup, big.id));
                if (me.twoHanded != big.id) { Fail("두 손 장물 줍기 실패"); return; }
                var bed = World.WagonPos + Vector3.up * 1.4f;
                me.Teleport(World.WagonPos + new Vector3(-2.2f, 0.1f, 0f));
                g.Request(new Req(Req.Drop, big.id, bed, Vector3.zero));
                g.Request(new Req(Req.Drop, small.id, bed + new Vector3(0.3f, 0.6f, 1.0f), Vector3.zero));
                if (big.state != Loot.St.World || small.state != Loot.St.World || me.twoHanded >= 0 || me.slots[1] >= 0) { Fail("내려놓기 실패"); return; }
                step++; break;
            }
            case 6:
                if (Wait(1.5)) return;
                int resting = 0;
                foreach (var item in g.loot.Values) if (World.Wagon.Contains(item.transform.position)) resting++;
                log.Add("짐칸에 놓인 장물 " + resting + "점");
                if (resting != 2) { Fail("장물이 짐칸에 머물지 않음"); return; }
                if (CanDraw) { me.Teleport(World.WagonPos + new Vector3(3.5f, 0.1f, 5f)); me.yaw = 215f; }
                step++; break;
            case 7:
                if (Wait(0.4)) return;
                if (CanDraw) { Shot(me.cam, "shot_wagon", 1280, 720); me.Teleport(World.WagonPos + new Vector3(-2.2f, 0.1f, 0f)); }
                g.Request(new Req(Req.Lever));
                if (g.phase != Phase.Leaving) { Fail("레버가 작동하지 않음"); return; }
                step++; break;
            case 8:
                if (Wait(3.5)) return;
                if (g.phase != Phase.Town) { Fail("마을로 돌아오지 않음"); return; }
                log.Add("귀환: 재고 " + l.stock.Count + "점, 남은 원정 " + l.expeditionsLeft + "회, 금고 " + l.gold + "G");
                if (l.stock.Count != 2 || l.expeditionsLeft != 2 || l.tier != -1) { Fail("귀환 후 장부가 맞지 않음"); return; }
                if (Vector3.Distance(me.transform.position, World.TownSpawn) > 3f) { Fail("마을 위치로 돌아오지 않음"); return; }
                g.Request(new Req(Req.List, 0));
                if (l.stock[0].saleTimer >= 0f) { Fail("미감정 물건이 진열됨"); return; }
                g.Request(new Req(Req.Appraise, 0)); g.Request(new Req(Req.Appraise, 1));
                int price = l.stock[0].price;
                g.Request(new Req(Req.Appraise, 0));
                if (l.stock[0].price != price) { Fail("감정을 다시 뽑을 수 있음"); return; }
                log.Add("감정: " + Ledger.GradeNames[l.stock[0].grade] + " " + l.stock[0].price + "G, " + Ledger.GradeNames[l.stock[1].grade] + " " + l.stock[1].price + "G");
                expected = l.gold + l.stock[0].price + l.stock[1].price;
                g.Request(new Req(Req.List, 0)); g.Request(new Req(Req.List, 1));
                step++; break;
            case 9:
                if (Wait(Ledger.SaleSeconds + 1.0)) return;
                log.Add("판매 후 금고 " + l.gold + "G");
                if (l.gold != expected || l.stock.Count != 0) { Fail("판매 대금이 맞지 않음: " + l.gold + " != " + expected); return; }
                // 두 번째 원정은 낙석 함정을 밟아 전멸한다.
                if (!Depart(g, 0)) return;
                step++; break;
            case 10:
                if (Wait(0.5)) return;
                me.Teleport(World.Mines[0].transform.position + Vector3.up * 0.1f);
                step++; break;
            case 11:
                if (Wait(1.2)) return;
                if (World.Mines[0].state != 2 || me.alive) { Fail("낙석 함정을 밟았는데 죽지 않음 (상태 " + World.Mines[0].state + ", 체력 " + me.hp + ")"); return; }
                log.Add("낙석 함정을 밟아 쓰러짐");
                step++; break;
            case 12:
                if (Wait(3.5)) return;
                log.Add("전멸 후: 재고 " + l.stock.Count + "점, 남은 원정 " + l.expeditionsLeft + "회, 금고 " + l.gold + "G");
                if (g.phase != Phase.Town || l.stock.Count != 0 || l.expeditionsLeft != 1 || !me.alive) { Fail("전멸 처리가 맞지 않음"); return; }
                // 세 번째 원정 뒤에는 기한이 차서 출발할 수 없어야 한다.
                if (!Depart(g, 0)) return;
                foreach (var f in g.monsters.Values) f.Hurt(99, null);
                me.Teleport(World.WagonPos + new Vector3(-2.2f, 0.1f, 0f));
                step++; break;
            case 13:
                if (Wait(0.5)) return;
                g.Request(new Req(Req.Lever));
                step++; break;
            case 14:
                if (Wait(3.5)) return;
                if (g.phase != Phase.Town || !l.Overdue) { Fail("기한이 차지 않음"); return; }
                g.Request(new Req(Req.Hire, 0)); g.Request(new Req(Req.Quest, 0)); g.Request(new Req(Req.Depart));
                if (g.phase != Phase.Town) { Fail("상납 기한인데 출발함"); return; }
                bool afford = l.gold >= l.Quota;
                g.Request(new Req(Req.Tribute));
                if (afford)
                {
                    if (l.tributes != 1 || l.Overdue) { Fail("상납이 처리되지 않음"); return; }
                    log.Add("기한·상납 처리 확인 (다음 상납금 " + l.Quota + "G)");
                }
                else
                {
                    if (l.tributes != 0) { Fail("돈이 모자란데 상납됨"); return; }
                    g.Request(new Req(Req.Bankrupt));
                    if (l.expeditionsLeft != Ledger.ExpeditionsPerQuota || l.gold != 20) { Fail("파산 후 초기화되지 않음"); return; }
                    log.Add("기한·파산 처리 확인");
                }
                g.EndSession(null);
                step++; break;
            case 15:
                if (Wait(0.5)) return;
                if (g.phase != Phase.Menu) { Fail("메뉴로 돌아오지 않음"); return; }
                g.StartSession(NetMode.Host);
                if (g.phase != Phase.Town || Net.Mode != NetMode.Host) { Fail("방 만들기 실패: " + g.menuNotice); return; }
                step++; break;
            case 16:
                if (Wait(1.0)) return;
                if (!Depart(g, 0)) return;
                log.Add("방 만들기와 호스트 출발 확인 (UDP " + Net.Port + ")");
                step++; break;
            case 17:
                if (Wait(1.0)) return;
                g.EndSession(null);
                step++; break;
            default:
                if (Wait(0.5)) return;
                step = 0;
                Finish(0);
                break;
        }
    }

    // ───────── 2인 접속 점검 ─────────
    // 에디터 두 개를 화면 없이 띄워 한쪽은 Setup.NetHost, 다른 쪽은 Setup.NetClient를 실행한다.
    // 참가자 쪽에서 지도·문·줍기·귀환이 호스트와 똑같이 보이는지 확인한다.

    private const string NetKey = "DungeonMerchant.NetRole";
    private static double netDeadline; private static bool doorWas; private static int wantLoot;

    public static void NetHost() { StartNet("host"); }
    public static void NetClient() { StartNet("client"); }

    private static void StartNet(string role)
    {
        Prepare();
        EditorSceneManager.OpenScene(ScenePath);
        SessionState.SetString(NetKey, role);
        EditorApplication.EnterPlaymode();
    }

    private static bool Until(bool done, double seconds, string what)
    {
        if (netDeadline == 0) netDeadline = EditorApplication.timeSinceStartup + seconds;
        if (done) { netDeadline = 0; return false; }
        if (EditorApplication.timeSinceStartup > netDeadline) { netDeadline = 0; NetFail(what + " 기다리다 시간 초과"); }
        return true;
    }

    private static void NetFail(string why)
    {
        Debug.LogError("NET FAIL: " + why);
        NetFinish(1);
    }

    private static void NetFinish(int code)
    {
        SessionState.SetString(NetKey, "");
        Monster.Frozen = false; Merc.ForceCrouch = false;
        EditorApplication.update -= NetTick;
        Application.logMessageReceived -= OnLog;
        foreach (var line in log) Debug.Log("NET " + line);
        if (code == 0) Debug.Log("NET PASS");
        if (Application.isBatchMode) EditorApplication.Exit(code);
        else EditorApplication.ExitPlaymode();
    }

    private static string MapLine(Game g)
    {
        int hash = 17; foreach (char c in World.Ascii) hash = hash * 31 + c;
        uint open = 0; for (int i = 0; i < World.Doors.Count; i++) if (World.Doors[i].open) open |= 1u << i;
        return "씨앗 " + World.BuiltSeed + ", 지도 " + hash + ", 문 " + World.Doors.Count + ", 상자 " + World.Chests.Count + ", 함정 " + World.Mines.Count +
               ", 장물 " + g.loot.Count + ", 적 " + g.monsters.Count;
    }

    private static void NetTick()
    {
        if (!EditorApplication.isPlaying) return;
        var g = Game.I;
        if (!g) return;
        string role = SessionState.GetString(NetKey, ""); bool host = role == "host";
        if (step == 0 && wait == 0)
        {
            log.Clear(); errors = 0; firstError = null; netDeadline = 0;
            Application.logMessageReceived -= OnLog; Application.logMessageReceived += OnLog;
        }
        if (errors > 0) { NetFail("실행 중 오류: " + firstError); return; }
        if (role == "hide") { HideTick(g); return; }
        var me = g.local;
        if (host) switch (step)
        {
            case 0:
                if (Wait(0.5)) return;
                Monster.Frozen = true;
                g.StartSession(NetMode.Host);
                if (Net.Mode != NetMode.Host) { NetFail("방 만들기 실패: " + g.menuNotice); return; }
                Debug.Log("NET HOSTING");
                step++; break;
            case 1:
                if (Until(g.mercs.Count >= 2, 240, "참가자")) return;
                log.Add("참가자가 들어옴: 용병 " + g.mercs.Count + "명");
                step++; break;
            case 2:
                if (Wait(1.0)) return;
                if (!Depart(g, 1)) return;
                log.Add("출발 " + MapLine(g));
                step++; break;
            case 3:
            {
                bool held = false;
                foreach (var m in g.mercs.Values) if (!m.isLocal && (m.slots[1] >= 0 || m.slots[2] >= 0 || m.slots[3] >= 0)) held = true;
                if (Until(held, 60, "참가자의 줍기")) return;
                uint open = 0; for (int i = 0; i < World.Doors.Count; i++) if (World.Doors[i].open) open |= 1u << i;
                log.Add("참가자가 장물을 주움. 열린 문 " + open);
                step++; break;
            }
            case 4:
                if (Wait(3.0)) return;
                me.Teleport(World.WagonPos + new Vector3(2.5f, 0.1f, 0));
                step++; break;
            case 5:
                if (Wait(1.0)) return;
                g.Request(new Req(Req.Lever));
                if (g.phase != Phase.Leaving) { NetFail("레버가 듣지 않음: " + g.banner); return; }
                step++; break;
            case 6:
                if (Until(g.phase == Phase.Town, 20, "귀환")) return;
                log.Add("귀환: 재고 " + g.ledger.stock.Count + "점, 금고 " + g.ledger.gold + "G, 남은 원정 " + g.ledger.expeditionsLeft + "회");
                step++; break;
            case 7:
                if (Wait(4.0)) return;
                step = 0; NetFinish(0); break;
        }
        else switch (step)
        {
            case 0:
                if (Wait(0.5)) return;
                g.StartSession(NetMode.Client);
                if (Net.Mode != NetMode.Client) { NetFail("참가 실패: " + g.menuNotice); return; }
                step++; break;
            case 1:
                if (g.phase == Phase.Menu && g.menuNotice != null) { step = 0; wait = 0; return; }   // 호스트가 아직 안 떴으면 다시 시도
                if (Until(g.phase == Phase.Town && me, 240, "마을 입장")) return;
                log.Add("마을에 들어옴: 용병 " + g.mercs.Count + "명, 금고 " + g.ledger.gold + "G");
                step++; break;
            case 2:
                if (Until(g.phase == Phase.Dungeon && g.loot.Count > 0 && g.monsters.Count > 0, 120, "던전 출발")) return;
                step++; break;
            case 3:
                if (Wait(1.5)) return;
                log.Add("도착 " + MapLine(g));
                if (World.Doors.Count == 0) { NetFail("참가자 쪽에 문이 없음"); return; }
                doorWas = World.Doors[0].open;
                me.Teleport(World.Doors[0].Center + new Vector3(0.6f, 0.1f, 0.6f));
                step++; break;
            case 4:
                if (Wait(1.0)) return;
                g.Request(new Req(Req.Door, 0, me.transform.position));
                step++; break;
            case 5:
            {
                if (Until(World.Doors[0].open != doorWas, 8, "문 여닫기 반영")) return;
                log.Add("참가자가 문을 " + (World.Doors[0].open ? "열었다" : "닫았다"));
                Loot pick = null;
                foreach (var item in g.loot.Values) if (!item.Info.twoHanded && item.state == Loot.St.World) { pick = item; break; }
                if (!pick) { NetFail("주울 작은 장물이 없음"); return; }
                wantLoot = pick.id;
                me.Teleport(pick.transform.position + new Vector3(0.3f, 0.1f, 0.3f));
                step++; break;
            }
            case 6:
                if (Wait(1.0)) return;
                g.Request(new Req(Req.Pickup, wantLoot));
                step++; break;
            case 7:
                if (Until(me.slots[1] == wantLoot || me.slots[2] == wantLoot || me.slots[3] == wantLoot, 8, "줍기 반영")) return;
                log.Add("참가자가 장물 " + wantLoot + "번을 벨트에 넣음");
                me.Teleport(World.YardSpawn + new Vector3(1, 0, -3));
                step++; break;
            case 8:
                if (Until(g.phase == Phase.Town, 60, "귀환")) return;
                step++; break;
            case 9:
                if (Wait(1.5)) return;
                log.Add("귀환: 재고 " + g.ledger.stock.Count + "점, 금고 " + g.ledger.gold + "G, 남은 원정 " + g.ledger.expeditionsLeft + "회, 손에 든 것 " + (me.slots[1] >= 0 ? "있음" : "없음"));
                step = 0; NetFinish(0); break;
        }
    }

    // ───────── 은신 점검 ─────────
    // 시야를 끊고 숨으면 추격이 풀리는지, 숨는 걸 들키면 끌려 나오는지 실제 적을 붙여서 본다.

    public static void HideCheck() { StartNet("hide"); }
    private static World.Hide closetHide; private static Monster hunter; private static int hpWas;

    private static void HideTick(Game g)
    {
        var me = g.local;
        switch (step)
        {
            case 0:
                if (Wait(0.5)) return;
                Monster.Frozen = true;
                g.StartSession(NetMode.Solo);
                step++; break;
            case 1:
            {
                if (Wait(0.5)) return;
                if (!Depart(g, 1)) return;
                int low = 0, loft = 0, closet = 0;
                foreach (var h in World.Hides) { if (h.door) closet++; else if (h.box.min.y > 1f) loft++; else low++; }
                log.Add("은신처 종류: 숙여 들어가는 곳 " + low + ", 올라가는 곳 " + loft + ", 옷장 " + closet);
                if (low == 0 || loft == 0 || closet == 0) { NetFail("은신처 세 종류가 다 나오지 않음"); return; }
                foreach (var h in World.Hides) if (h.door) { closetHide = h; break; }
                // 옷장 앞에 서 있다가 들킨다.
                var q = Quaternion.Euler(0, closetHide.spot.yaw, 0);
                me.selected = 1;
                me.Teleport(closetHide.spot.pos + q * new Vector3(2.6f, 0.1f, 3.6f)); me.selected = 1;
                hunter = g.monsters[98] = Monster.Create(98, Monster.Goblin, closetHide.spot.pos + q * new Vector3(0, 0, 5.5f), closetHide.spot.yaw + 180f, false);
                hunter.thaw = true;
                step++; break;
            }
            case 2:
                if (Until(hunter.state == Monster.S.Chase || hunter.state == Monster.S.Windup, 5, "적이 알아채기")) return;
                me.Teleport(World.YardSpawn); me.selected = 1;   // 시야를 끊는다
                step++; break;
            case 3:
                if (Wait(1.2)) return;
                me.Teleport(closetHide.box.center - Vector3.up * (closetHide.box.extents.y - 0.1f)); me.selected = 1;
                hpWas = me.hp;
                step++; break;
            case 4:
                if (Wait(0.3)) return;
                if (!me.Hidden) { NetFail("문 닫힌 옷장 안인데 숨은 것으로 치지 않음 (횃불 " + me.torchLit + ", 문 열림 " + closetHide.door.open + ", 판정 " + World.HideAt(me.transform.position, false) + ", 적 " + hunter.state + ")"); return; }
                step++; break;
            case 5:
                if (Until(hunter.state == Monster.S.Patrol, 14, "추격이 풀리기")) return;
                if (me.hp != hpWas || closetHide.door.open) { NetFail("시야를 끊고 숨었는데 들킴"); return; }
                log.Add("시야를 끊고 옷장에 숨으니 추격이 풀림");
                // 문을 열면 숨은 것이 아니다.
                g.Request(new Req(Req.Door, closetHide.door.id, me.transform.position));
                step++; break;
            case 6:
            {
                if (Wait(0.4)) return;
                if (me.Hidden) { NetFail("옷장 문이 열렸는데도 숨은 것으로 침"); return; }
                g.Request(new Req(Req.Door, closetHide.door.id, me.transform.position));
                // 이번에는 보는 앞에서 숨는다.
                var q = Quaternion.Euler(0, closetHide.spot.yaw, 0);
                me.Teleport(closetHide.spot.pos + q * new Vector3(2.6f, 0.1f, 3.6f)); me.selected = 1;
                hunter.transform.position = closetHide.spot.pos + q * new Vector3(0, 0, 6.5f);
                hunter.GetComponent<NavMeshAgent>().Warp(hunter.transform.position);
                hunter.transform.rotation = Quaternion.Euler(0, closetHide.spot.yaw + 180f, 0);
                step++; break;
            }
            case 7:
                if (Until(hunter.state == Monster.S.Chase || hunter.state == Monster.S.Windup, 6, "적이 다시 알아채기")) return;
                me.Teleport(closetHide.box.center - Vector3.up * (closetHide.box.extents.y - 0.1f)); me.selected = 1;
                hpWas = me.hp;
                step++; break;
            case 8:
                if (Until(me.hp < hpWas || !me.alive, 10, "들킨 뒤 끌려 나오기")) return;
                if (!closetHide.door.open) { NetFail("적이 옷장 문을 열지 않고 때림"); return; }
                log.Add("보는 앞에서 숨으니 적이 옷장 문을 열고 공격함");
                step = 0; NetFinish(0); break;
        }
    }

    /// 인형 몸의 앞뒤 모습을 그림 파일로 남긴다. 화면 없이 생김새를 확인하는 용도다.
    public static void Portrait()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        World.Box(null, "바닥", new Vector3(0, -0.05f, 0), new Vector3(30, 0.1f, 12), new Color(0.3f, 0.3f, 0.3f));
        var sun = new GameObject("해").AddComponent<Light>();
        sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(40, 160, 0);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.5f);
        var styles = new[] { Puppet.Goblin, Puppet.Orc, Puppet.Human };
        float[] turns = { 180f, 135f, 0f };   // 정면, 비스듬히, 뒷모습
        for (int i = 0; i < styles.Length; i++)
            for (int j = 0; j < turns.Length; j++)
            {
                var holder = new GameObject("견본").transform;
                holder.position = new Vector3((i * 3 + j) * 1.7f - 6.8f, 0, 0);
                holder.rotation = Quaternion.Euler(0, turns[j], 0);
                var p = new Puppet(holder, styles[i]);
                if (i == 2) p.torchProp.SetActive(true);
                p.Animate(j == 1 ? 4.8f : 0f, 0.06f, false, i == 1 && j == 0);
                p.Animate(j == 1 ? 4.8f : 0f, 0.06f, false, i == 1 && j == 0);
            }
        var cam = new GameObject("카메라").AddComponent<Camera>();
        cam.transform.SetPositionAndRotation(new Vector3(0, 1.6f, -9.5f), Quaternion.Euler(4, 0, 0));
        cam.fieldOfView = 50; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.6f, 0.7f, 0.8f);
        Shot(cam, "portrait", 1600, 520);
        Debug.Log("PORTRAIT saved");
    }
}
