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

    private const string VillageScene = "Assets/Village/Village.unity", VillagePrefabPath = "Assets/DungeonMerchant/Resources/Village.prefab";

    /// 마을 장면(Assets/Village)을 고친 뒤에 실행한다. 장면의 마을 뿌리를 게임이 불러 쓰는 모형으로 다시 저장한다.
    [MenuItem("Dungeon Merchant/마을 모형 다시 만들기")]
    public static void VillagePrefab()
    {
        var scene = EditorSceneManager.OpenScene(VillageScene, OpenSceneMode.Single);
        GameObject root = null;
        // 둘러보기용 카메라가 달린 뿌리는 빼고, 건물이 든 뿌리만 쓴다.
        foreach (var go in scene.GetRootGameObjects()) if (!go.GetComponentInChildren<Camera>() && go.GetComponentInChildren<Collider>()) root = go;
        if (!root) { Debug.LogError("마을 장면에서 마을 뿌리를 찾지 못했다."); return; }
        PrefabUtility.SaveAsPrefabAsset(root, VillagePrefabPath, out bool ok);
        Debug.Log("VILLAGE " + (ok ? "저장함: " : "저장 실패: ") + root.name + ", 물체 " + root.GetComponentsInChildren<Transform>().Length + "개");
        if (File.Exists(ScenePath)) EditorSceneManager.OpenScene(ScenePath);
    }

    /// 새 마을: 시설이 다 붙었는지, 출발 자리가 비어 있고 바닥이 있는지 본다. 그림도 남긴다.
    private static bool TownCheck(Game g, Merc me)
    {
        string names = ""; foreach (var s in World.Stations) names += s.label + " ";
        log.Add("마을 시설 " + World.Stations.Count + "곳: " + names);
        if (World.Stations.Count != 7) { Fail("마을 시설 수가 다름"); return false; }
        foreach (int kind in new[] { Interactable.Tavern, Interactable.Board, Interactable.Shop, Interactable.Guild })
            if (!World.Stations.Exists(s => s.kind == kind)) { Fail("마을에 빠진 시설 종류: " + kind); return false; }
        if (Vector3.Distance(me.transform.position, World.TownSpawn) > 1.5f) { Fail("마을 출발 자리에 서 있지 않음: " + me.transform.position); return false; }
        for (int i = 0; i < Net.MaxPlayers; i++)
        {
            var p = World.TownSpawn + Vector3.right * 1.6f * i;
            if (i > 0 && Physics.CheckCapsule(p + Vector3.up * 0.5f, p + Vector3.up * 1.4f, 0.35f, World.SolidMask, QueryTriggerInteraction.Ignore)) { Fail("마을 출발 자리 " + i + "번이 막혀 있음"); return false; }
            if (!Physics.Raycast(p + Vector3.up, Vector3.down, 1.6f, World.SolidMask)) { Fail("마을 출발 자리 " + i + "번에 바닥이 없음"); return false; }
        }
        // 마차 옆 용병 줄: 종족마다 남·여가 서 있고, 고르면 종족과 몸이 정해진다.
        int pickable = 0; foreach (var race in Ledger.Races) if (race.selectable) pickable++;
        if (World.Recruits.Count != pickable * 2) { Fail("마차 옆 용병 수가 다름: " + World.Recruits.Count); return false; }
        foreach (var stand in World.Recruits)
        {
            if (!stand.GetComponentInChildren<SkinnedMeshRenderer>()) { Fail("용병 모형을 불러오지 못함: " + stand.name); return false; }
            g.Request(new Req(Req.Hire, stand.id / 2 * 10 + stand.id % 2 * 100));
            if (me.race != stand.id / 2 || me.female != (stand.id % 2 == 1) || me.star != 0) { Fail("마차 옆 용병 고르기가 반영되지 않음: " + stand.name); return false; }
        }
        me.race = -1; me.star = 0; me.female = false;   // 다음 점검을 위해 아무도 고르지 않은 상태로 되돌린다
        // 성문 밖은 바닥이 끝나므로 문 바로 밖이 막혀 있어야 한다.
        if (!Physics.Linecast(new Vector3(11, 1, -12), new Vector3(11, 1, -18), World.SolidMask, QueryTriggerInteraction.Ignore)) { Fail("성문 밖으로 나갈 수 있음"); return false; }
        if (CanDraw)
        {
            var cam = me.cam.transform; var was = cam.position; var rot = cam.rotation;
            (string name, Vector3 at, float yaw)[] views =
            {
                ("shot_town", World.TownSpawn, -28f), ("shot_town_guild", new Vector3(-3, 0.76f, 14.5f), 0f), ("shot_town_board", new Vector3(-5, 0.76f, 18.5f), -100f),
                ("shot_town_tavern", new Vector3(-8, 0, -6.5f), -90f), ("shot_town_store", new Vector3(-11, 0, 3.2f), 35f), ("shot_town_cart", new Vector3(-12.5f, 0, -0.8f), -90f),
                ("shot_town_wagon", new Vector3(7, 0, -5), 125f), ("shot_town_gate", new Vector3(9, 0, -4), 170f),
                ("shot_town_lineup", new Vector3(4.2f, -0.2f, -6.7f), 90f), ("shot_town_walk_a", new Vector3(4.2f, -0.5f, -3.4f), 100f), ("shot_town_walk_b", new Vector3(6.5f, -0.5f, -1.2f), 180f),
            };
            // 걷는 모습과 자리 색 완장을 그림으로 확인하려고 잠깐 세웠다가 치운다.
            var walker = new GameObject("점검용 용병"); walker.transform.position = new Vector3(6.5f, 0, -3.8f); walker.transform.rotation = Quaternion.Euler(0, -90, 0);
            var doll = new Puppet(walker.transform, Merc.StyleFor(Ledger.Races[Ledger.DefaultRace], 1, true));
            doll.torchProp.SetActive(true);
            for (int k = 0; k < 4; k++) doll.Animate(4.5f, 0.05f);
                        foreach (var v in views) { cam.SetPositionAndRotation(v.at + Vector3.up * 1.6f, Quaternion.Euler(4, v.yaw, 0)); Shot(me.cam, v.name, 1280, 720); }
            Object.Destroy(walker);
            cam.SetPositionAndRotation(was, rot);
        }
        return true;
    }

    private static bool Reachable(Vector3 target)
    {
        var path = new NavMeshPath(); target.y = 0f;
        return NavMesh.SamplePosition(target, out var to, 2.5f, NavMesh.AllAreas) && NavMesh.SamplePosition(World.YardSpawn, out var from, 2.5f, NavMesh.AllAreas) &&
               NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
    }

    private static bool Depart(Game g, int quest)
    {
        g.Request(new Req(Req.Hire, Ledger.DefaultRace * 10)); g.Request(new Req(Req.Quest, quest)); g.Request(new Req(Req.Depart));
        var q = Ledger.Quests[quest];
        if (g.phase != Phase.Dungeon) { Fail("출발 실패: " + g.ledger.notice); return false; }
        log.Add("출발(" + q.name + "): 방 " + World.PatrolPoints.Count + ", 문 " + World.Doors.Count + ", 상자 " + World.Chests.Count + ", 함정 " + World.Mines.Count +
                ", 장물 " + g.loot.Count + ", 적 " + g.monsters.Count);
        if (World.PatrolPoints.Count < q.rooms - 1) { Fail("방 수가 의뢰보다 많이 모자람"); return false; }
        if (g.loot.Count != q.loot || g.FoePower() > q.powerStart || g.FoePower() < q.powerStart - 2 || World.Chests.Count != q.chests + q.bodies || World.Mines.Count != q.mines) { int bodyCount = 0; foreach (var c in World.Chests) if (c.body) bodyCount++; log.Add("지도 " + World.Ascii); Fail("장물·적·상자·함정 수가 의뢰와 다름 (시체 " + bodyCount + ", 상자 자리 " + World.ChestSpots.Count + ")"); return false; }
        int blocked = 0;
        foreach (var p in World.PatrolPoints) if (!Reachable(p)) blocked++;
        foreach (var item in g.loot.Values) if (!Reachable(item.transform.position)) blocked++;
        foreach (var c in World.Chests) if (!Reachable(c.transform.position + c.transform.forward * 0.8f)) blocked++;
        foreach (var hd in World.Hides) if (!Reachable(hd.front)) blocked++;
        log.Add("방 종류: " + string.Join(", ", World.RoomNames));
        int lowHides = 0; foreach (var hd in World.Hides) if (hd.low) lowHides++;
        log.Add("은신처 " + World.Hides.Count + "곳 (웅크려 들어가는 곳 " + lowHides + ")");
        if (World.Hides.Count < World.PatrolPoints.Count) { Fail("은신처가 방 수보다 적음"); return false; }
        foreach (var hd in World.Hides)
            if (World.HideAt(hd.box.center - Vector3.up * (hd.box.extents.y - 0.05f), hd.need == 3 ? Merc.ProneFor(0.5f) : Merc.ProneHeight) < 0 || (hd.need == 3 && World.HideAt(hd.box.center - Vector3.up * (hd.box.extents.y - 0.05f), Merc.ProneFor(1f)) >= 0) || (hd.low && World.HideAt(hd.box.center - Vector3.up * (hd.box.extents.y - 0.05f), false) >= 0))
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
                if (!TownCheck(g, me)) return;
                g.Request(new Req(Req.Hire, 990));
                if (me.race >= 0) { Fail("없는 종족이 골라짐"); return; }
                // 종족마다 체력 배율이 다르게 들어가는지
                for (int race = 0; race < Ledger.Races.Length; race++)
                {
                    if (!Ledger.Races[race].selectable) continue;
                    g.Request(new Req(Req.Hire, race * 10 + 2));
                    if (me.race != race || me.star != 2 || g.HireCost() != Ledger.Stars[2].cost) { Fail("용병 고르기가 반영되지 않음: " + Ledger.Races[race].name); return; }
                    log.Add(Ledger.Races[race].name + " 체력 " + Ledger.MercHp(race, 0) + " / " + Ledger.MercHp(race, 1) + " / " + Ledger.MercHp(race, 2));
                }
                int goldWas = l.gold;
                if (!Depart(g, 1)) return;
                if (l.gold != goldWas) { Fail("무료 용병인데 돈이 나감"); return; }
                if (me.maxHp != Ledger.MercHp(Ledger.DefaultRace, 0)) { Fail("용병 체력이 반영되지 않음"); return; }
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
                    string[] names = { "shot_hide", "shot_closet", "shot_loft", "shot_lowrack" };
                    for (int n = 0; n < names.Length; n++)
                    {
                        World.Hide hd = World.Hides[0];
                        foreach (var h in World.Hides) if (n == 0 ? (!h.door && h.need == 2) : n == 1 ? h.door : n == 2 ? (!h.door && h.box.min.y > 1f) : h.need == 3) { hd = h; break; }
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
                // 적 구성은 매번 달라서 미믹이 안 뽑혔을 수 있다. 그때는 점검용으로 하나 놓는다.
                if (!mimic) mimic = g.monsters[96] = Monster.Create(96, Monster.Mimic, World.PatrolPoints[World.PatrolPoints.Count - 1] + new Vector3(1.5f, 0, 1.5f), 0, true);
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
                {
                    // 짐이 너무 무거우면 출발하지 못한다. 덜어내면 떠난다.
                    var heavy = new System.Collections.Generic.List<Loot>(); float kg = World.Wagon.Load();
                    int statue = Data.IndexOf("item", "item_statue");
                    while (kg <= Wagon.Capacity) { var rock = g.SpawnLoot(statue, World.WagonPos + Vector3.up * (1.2f + heavy.Count * 0.2f), Vector3.zero); heavy.Add(rock); kg += rock.Info.weight; }
                    Physics.SyncTransforms();
                    g.Request(new Req(Req.Lever));
                    if (g.phase == Phase.Leaving) { Fail("짐이 한도를 넘었는데 출발함 (" + World.Wagon.Load() + "kg)"); return; }
                    log.Add("짐 " + World.Wagon.Load() + "kg은 한도 " + Wagon.Capacity + "kg을 넘어 출발 거부");
                    foreach (var rock in heavy) { g.loot.Remove(rock.id); Object.DestroyImmediate(rock.gameObject); }
                }
                g.Request(new Req(Req.Lever));
                if (g.phase != Phase.Leaving) { Fail("레버가 작동하지 않음: " + g.banner); return; }
                step++; break;
            case 8:
                if (Wait(3.5)) return;
                if (g.phase != Phase.Town) { Fail("마을로 돌아오지 않음"); return; }
                log.Add("귀환: 재고 " + l.stock.Count + "점, 남은 원정 " + l.expeditionsLeft + "회, 금고 " + l.gold + "G");
                if (l.stock.Count != 2 || l.expeditionsLeft != 2) { Fail("귀환 후 장부가 맞지 않음"); return; }
                if (Vector3.Distance(me.transform.position, World.TownSpawn) > 3f) { Fail("마을 위치로 돌아오지 않음"); return; }
                g.Request(new Req(Req.List, 0));
                if (l.stock[0].listed) { Fail("미감정 물건이 진열됨"); return; }
                g.Request(new Req(Req.Appraise, 0)); g.Request(new Req(Req.Appraise, 1));
                log.Add("감정: " + Ledger.GradeNames[l.stock[0].grade] + " 기준가 " + Ledger.BasePrice(l.stock[0]) + "G, " + Ledger.GradeNames[l.stock[1].grade] + " 기준가 " + Ledger.BasePrice(l.stock[1]) + "G");
                // 한 점은 급매로 바로 팔고, 한 점은 값을 끝까지 내려 진열한다. 가장 싼 값이면 반드시 팔린다.
                int quick = Ledger.QuickPrice(l.stock[1]); int goldBefore = l.gold;
                g.Request(new Req(Req.QuickSell, 1));
                if (l.gold != goldBefore + quick || l.stock.Count != 1) { Fail("급매 대금이 맞지 않음"); return; }
                for (int i = 0; i < 40; i++) g.Request(new Req(Req.Ask, 0, new Vector3(-1, 0, 0)));
                if (l.stock[0].askPct != Ledger.AskMin || Ledger.SaleChance(Ledger.AskMin) != 100) { Fail("값 내리기가 맞지 않음 (" + l.stock[0].askPct + "%, 확률 " + Ledger.SaleChance(l.stock[0].askPct) + "%)"); return; }
                if (Ledger.SaleChance(Ledger.AskMax) != 0 || Ledger.SaleChance(100) <= Ledger.SaleChance(130)) { Fail("판매 확률 곡선이 맞지 않음"); return; }
                g.Request(new Req(Req.List, 0));
                if (!l.stock[0].listed || l.gold != goldBefore + quick) { Fail("진열하자마자 돈이 들어옴"); return; }
                expected = l.gold + Ledger.AskPrice(l.stock[0]);
                log.Add("급매 +" + quick + "G, 진열 " + Ledger.AskPrice(l.stock[0]) + "G (확률 " + Ledger.SaleChance(l.stock[0].askPct) + "%)");
                step++; break;
            case 9:
                if (Wait(0.5)) return;
                if (l.stock.Count != 1) { Fail("원정을 다녀오기 전에 팔림"); return; }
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
                if (l.gold != expected) { Fail("원정에서 돌아왔는데 진열품 대금이 맞지 않음: " + l.gold + " != " + expected); return; }
                log.Add("원정에서 돌아오니 진열품이 팔림: 금고 " + l.gold + "G");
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
                g.Request(new Req(Req.Quest, 0)); g.Request(new Req(Req.Depart));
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
                    if (l.expeditionsLeft != Ledger.ExpeditionsPerQuota || l.gold != Ledger.StartGold) { Fail("파산 후 초기화되지 않음"); return; }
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
        Monster.Frozen = false; Merc.ForceCrouch = false; Merc.ForceProne = -1; Merc.TestMove = Vector3.zero; Merc.TestJump = false;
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
            {
                // 참가자가 드워프 2성을 고를 때까지 기다린다. 값은 그 사람 몫만 나간다.
                Merc guest = null;
                foreach (var m in g.mercs.Values) if (!m.isLocal) guest = m;
                int dwarf = Data.IndexOf("race", "race_dwarf");
                if (Until(guest && guest.race == dwarf && guest.star == 1, 30, "참가자의 용병 고르기")) return;
                int goldWas = g.ledger.gold;
                if (!Depart(g, 1)) return;
                if (g.ledger.gold != goldWas - Ledger.Stars[1].cost) { NetFail("인당 고용비가 맞지 않음: " + goldWas + " → " + g.ledger.gold); return; }
                if (guest.maxHp != Ledger.MercHp(dwarf, 1) || me.maxHp != Ledger.MercHp(Ledger.DefaultRace, 0)) { NetFail("종족별 체력이 맞지 않음"); return; }
                log.Add("참가자 드워프 2성(체력 " + guest.maxHp + "), 호스트 1성(체력 " + me.maxHp + "), 고용비 " + (goldWas - g.ledger.gold) + "G");
                log.Add("출발 " + MapLine(g));
                step++; break;
            }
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
                g.Request(new Req(Req.Hire, Data.IndexOf("race", "race_dwarf") * 10 + 1));
                step++; break;
            case 2:
                if (Until(g.phase == Phase.Dungeon && g.loot.Count > 0 && g.monsters.Count > 0, 120, "던전 출발")) return;
                step++; break;
            case 3:
                if (Wait(1.5)) return;
                log.Add("도착 " + MapLine(g));
                if (me.race != Data.IndexOf("race", "race_dwarf") || me.star != 1 || me.maxHp != Ledger.MercHp(me.race, 1)) { NetFail("내가 고른 용병이 반영되지 않음 (종족 " + me.race + ", 성급 " + me.star + ", 체력 " + me.maxHp + ")"); return; }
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
    private static float peakY; private static int frames;
    private static World.Hide Pick(System.Predicate<World.Hide> want, params Vector3[] spots)
    {
        World.Hide first = default; bool any = false;
        foreach (var h in World.Hides)
        {
            if (!want(h)) continue;
            if (!any) { first = h; any = true; }
            var q = Quaternion.Euler(0, h.spot.yaw, 0); bool free = true;
            for (int i = 0; i < spots.Length && free; i++)
            {
                var at = h.spot.pos + q * spots[i] + Vector3.up;
                if (Physics.CheckSphere(at, 0.45f, World.SolidMask, QueryTriggerInteraction.Ignore)) free = false;
                if (i > 0 && Physics.Linecast(h.spot.pos + q * spots[i - 1] + Vector3.up, at, World.SolidMask)) free = false;
                if (!NavMesh.SamplePosition(at - Vector3.up, out _, 0.4f, NavMesh.AllAreas)) free = false;
            }
            if (free) return h;
        }
        return first;
    }
    private static string Blocker(Merc me, Vector3 dir)
    {
        string names = "";
        foreach (float y in new[] { 0.9f, 0.4f, 0.25f })
            foreach (var hit in Physics.SphereCastAll(me.transform.position + Vector3.up * y, 0.2f, dir.normalized, 1.5f, ~0, QueryTriggerInteraction.Ignore))
                if (hit.collider.transform.root != me.transform.root) names += hit.collider.name + "(높이 " + y + ", 층 " + hit.collider.gameObject.layer + ", 거리 " + hit.distance.ToString("F2") + ") ";
        return names == "" ? "없음" : names;
    }
    private static int shortTry, raceWas, slideTry; private static Vector3 slideFrom;
    private static World.Hide closetHide, loftHide, benchHide; private static Monster hunter; private static int hpWas;
    private static Monster robber; private static Loot bait; private static Vector3 baitAt;

    private static void HideTick(Game g)
    {
        var me = g.local;
        if (me) { peakY = Mathf.Max(peakY, me.transform.position.y); frames++; }
        switch (step)
        {
            case 0:
                if (Wait(0.5)) return;
                Monster.Frozen = true;
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 120;
                g.StartSession(NetMode.Solo);
                step++; break;
            case 1:
            {
                if (Wait(0.5)) return;
                if (!Depart(g, 1)) return;
                int low = 0, loft = 0, closet = 0;
                foreach (var mine in World.Mines) mine.gameObject.SetActive(false);
                foreach (var h in World.Hides) { if (h.door) closet++; else if (h.need == 1) loft++; else low++; }
                log.Add("은신처 종류: 엎드려 들어가는 곳 " + low + ", 올라가는 곳 " + loft + ", 옷장 " + closet);
                if (low == 0 || loft == 0 || closet == 0) { NetFail("은신처 세 종류가 다 나오지 않음"); return; }
                closetHide = Pick(h => h.door, new Vector3(1.2f, 0, 2.6f), new Vector3(-0.6f, 0, 4.4f), new Vector3(0, 0, 1.6f));
                // 옷장 앞에 서 있다가 들킨다.
                var q = Quaternion.Euler(0, closetHide.spot.yaw, 0);
                me.Teleport(closetHide.spot.pos + q * new Vector3(1.2f, 0.1f, 2.6f));
                hunter = g.monsters[98] = Monster.Create(98, Monster.Goblin, closetHide.spot.pos + q * new Vector3(-0.6f, 0, 4.2f), closetHide.spot.yaw + 180f, false);
                hunter.thaw = true; hunter.Hate(me, 999f);   // 고블린은 빈손인 사람을 안 쫓으므로 화가 난 상태로 둔다
                step++; break;
            }
            case 2:
                if (Until(hunter.state == Monster.S.Chase || hunter.state == Monster.S.Windup, 5, "적이 알아채기 (상태 " + hunter.state + ", 거리 " + Vector3.Distance(hunter.transform.position, me.transform.position).ToString("F1") + ")")) return;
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
                if (Until(hunter.state == Monster.S.Patrol, 14, "추격이 풀리기(적 상태 " + hunter.state + ", 나와의 거리 " + Vector3.Distance(hunter.transform.position, me.transform.position).ToString("F1") + ")")) return;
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
                me.Teleport(closetHide.spot.pos + q * new Vector3(1.2f, 0.1f, 2.6f));
                hunter.transform.position = closetHide.spot.pos + q * new Vector3(-0.6f, 0, 4.4f);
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
                Object.Destroy(hunter.gameObject); g.monsters.Remove(98);
                // 선반: 궤짝을 딛고 두 번 뛰어오른다.
                loftHide = Pick(h => !h.door && h.need == 1, new Vector3(0.84f, 0, 1.9f), new Vector3(0.84f, 0, 1.3f));
                {
                    var q = Quaternion.Euler(0, loftHide.spot.yaw, 0);
                    // 먼저 키 작은 종족으로 뛰어 본다. 점프가 낮아서 궤짝에 오르지 못해야 한다.
                    raceWas = me.race; shortTry = 0; me.race = System.Array.FindIndex(Ledger.Races, x => x.id == "race_dwarf");
                    me.Teleport(loftHide.spot.pos + q * new Vector3(0.84f, 0.1f, 1.9f)); me.selected = 1;
                    Merc.TestMove = q * Vector3.back; Merc.TestJump = true; peakY = 0f; frames = 0;
                }
                step++; break;
            case 9:
                if (Wait(1.1)) return;
                if (shortTry < 2)
                {
                    if (me.transform.position.y > 0.4f) { NetFail("키 작은 종족(" + Ledger.Races[me.race].name + ")이 궤짝에 뛰어오름 (높이 " + me.transform.position.y.ToString("F2") + ")"); return; }
                    log.Add(Ledger.Races[me.race].name + "은 점프가 낮아 궤짝에 오르지 못함");
                    shortTry++;
                    me.race = shortTry < 2 ? System.Array.FindIndex(Ledger.Races, x => x.id == "race_goblin") : raceWas;
                    var q = Quaternion.Euler(0, loftHide.spot.yaw, 0);
                    me.Teleport(loftHide.spot.pos + q * new Vector3(0.84f, 0.1f, 1.9f)); me.selected = 1;
                    Merc.TestMove = q * Vector3.back; Merc.TestJump = true; peakY = 0f; frames = 0;
                    return;
                }
                if (me.transform.position.y < 0.4f) { NetFail("뛰어서 궤짝에 오르지 못함 (위치 " + (Quaternion.Inverse(Quaternion.Euler(0, loftHide.spot.yaw, 0)) * (me.transform.position - loftHide.spot.pos)).ToString("F2") + ", 살아 있음 " + me.alive + ", 점프 대기 " + Merc.TestJump + ", 엎드림 " + me.prone + ", 체력 " + me.hp + ", 최고 높이 " + peakY.ToString("F2") + ", 프레임 " + frames + ", 앞을 막은 것 " + Blocker(me, Merc.TestMove) + ")"); return; }
                Merc.TestMove = Quaternion.Euler(0, loftHide.spot.yaw, 0) * Vector3.left; Merc.TestJump = true;
                step++; break;
            case 10:
                if (me.transform.position.y > 1.0f && (Quaternion.Inverse(Quaternion.Euler(0, loftHide.spot.yaw, 0)) * (me.transform.position - loftHide.spot.pos)).x < 0.1f) Merc.TestMove = Vector3.zero;
                if (Wait(1.1)) return;
                Merc.TestMove = Vector3.zero;
                if (me.transform.position.y < 0.95f) { NetFail("궤짝에서 선반으로 오르지 못함 (높이 " + me.transform.position.y.ToString("F2") + ")"); return; }
                if (me.Hidden) { NetFail("선반 위에 서 있기만 한데 숨은 것으로 침"); return; }
                Merc.ForceCrouch = true;
                step++; break;
            case 11:
                if (Wait(0.6)) return;
                if (!me.Hidden) { NetFail("선반 위에서 웅크렸는데 숨은 것으로 치지 않음 (횃불 " + me.torchLit + ", 살아 있음 " + me.alive + ", 종족 " + me.race + ", 자세 키 " + me.PoseHeight.ToString("F2") + ", 웅크림 " + me.crouch + ", 엎드림 " + me.prone + ", 위치 " + (Quaternion.Inverse(Quaternion.Euler(0, loftHide.spot.yaw, 0)) * (me.transform.position - loftHide.spot.pos)).ToString("F2") + ")"); return; }
                log.Add("궤짝을 딛고 선반에 뛰어올라 웅크리니 은신됨");
                Merc.ForceCrouch = false;
                // 평상: 엎드려 기어 들어간다.
                benchHide = Pick(h => h.need == 2, new Vector3(0, 0, 2.1f), new Vector3(0, 0, 1.6f));
                me.Teleport(benchHide.spot.pos + Quaternion.Euler(0, benchHide.spot.yaw, 0) * new Vector3(0, 0.1f, 2.1f)); me.selected = 1;
                step++; break;
            case 12:
                if (Wait(0.4)) return;
                Merc.TestMove = Quaternion.Euler(0, benchHide.spot.yaw, 0) * Vector3.back;   // 서서는 못 들어간다
                step++; break;
            case 13:
                if (Wait(1.0)) return;
                if (World.HideZone(me.transform.position) >= 0) { NetFail("서서 평상 밑으로 들어감"); return; }
                Merc.ForceProne = 1;
                step++; break;
            case 14:
                if (Wait(2.5)) return;
                Merc.TestMove = Vector3.zero;
                if (!me.Hidden) { NetFail("엎드려 평상 밑에 들어갔는데 숨은 것으로 치지 않음 (위치 " + (Quaternion.Inverse(Quaternion.Euler(0, benchHide.spot.yaw, 0)) * (me.transform.position - benchHide.spot.pos)).ToString("F2") + ", 엎드림 " + me.prone + ", 키 " + me.GetComponent<CharacterController>().height.ToString("F2") + ", 횃불 " + me.torchLit + ", 앞을 막은 것 " + Blocker(me, Quaternion.Euler(0, benchHide.spot.yaw, 0) * Vector3.back) + ")"); return; }
                Merc.ForceProne = -1; me.prone = false;   // 밑에서 일어나려 해 본다
                step++; break;
            case 15:
                if (Wait(0.5)) return;
                if (slideTry == 0)
                {
                    if (!me.prone || !me.Hidden) { NetFail("평상 밑에서 일어서짐"); return; }
                    log.Add("엎드려 평상 밑으로 기어 들어가니 은신됨. 밑에서는 못 일어남");
                    // 슬라이딩: 달리다 앉으면 배를 깔고 미끄러진 뒤 엎드린 자세로 남는다.
                    var q = Quaternion.Euler(0, benchHide.spot.yaw, 0);
                    Merc.ForceProne = -1; me.Teleport(benchHide.spot.pos + q * new Vector3(0, 0.1f, 2.2f)); me.prone = false;
                    slideFrom = me.transform.position; Merc.TestMove = q * Vector3.right; Merc.TestSlide = true; slideTry = 1;
                    return;
                }
                Merc.TestMove = Vector3.zero;
                {
                    var went = me.transform.position - slideFrom; went.y = 0f;
                    if (!me.prone || went.magnitude < 0.8f) { NetFail("슬라이딩이 되지 않음 (엎드림 " + me.prone + ", 간 거리 " + went.magnitude.ToString("F2") + ")"); return; }
                    log.Add("슬라이딩으로 " + went.magnitude.ToString("F1") + "m 미끄러진 뒤 엎드린 자세가 됨");
                }
                // 고블린 도둑: 빈손인 사람은 내버려 두고, 떨어진 장물을 주워 달아나고, 밀치면 떨어뜨린다.
                Merc.ForceProne = 0; Merc.ForceCrouch = true;
                foreach (var f in g.monsters.Values) if (f.id != 97) f.thaw = false;
                {
                    Vector3 room = World.PatrolPoints[0]; float far = 0f;
                    foreach (var pt in World.PatrolPoints) { float d = Vector3.Distance(pt, World.Entrance); if (d > far) { far = d; room = pt; } }
                    me.Teleport(room + new Vector3(-1.5f, 0.1f, 0)); me.selected = 1;
                    robber = g.monsters[97] = Monster.Create(97, Monster.Goblin, room + new Vector3(1.5f, 0, 0), 270f, false);
                    robber.thaw = true; baitAt = room + new Vector3(0, 0.3f, 1.2f);
                }
                step++; break;
            case 16:
                if (Wait(2.0)) return;
                Merc.ForceProne = -1; Merc.ForceCrouch = false;
                if (robber.state == Monster.S.Chase || robber.state == Monster.S.Windup) { NetFail("고블린이 빈손으로 웅크린 사람에게 덤빔 (상태 " + robber.state + ")"); return; }
                log.Add("고블린은 빈손으로 웅크린 사람을 내버려 둠 (상태 " + robber.state + ")");
                robber.transform.rotation = Quaternion.LookRotation(me.transform.position - robber.transform.position);
                robber.Hate(me, 999f);
                bait = g.SpawnLoot(Loot.Ring, baitAt, Vector3.zero); bait.handled = true;
                robber.Alarm(baitAt);   // 방 가운데 기둥에 시야가 막혀도 소리를 듣고 오게 한다
                step++; break;
            case 17:
                if (Until(robber.HasPrize, 20, "고블린이 떨어진 장물 줍기 (상태 " + robber.state + ", 거리 " + Vector3.Distance(robber.transform.position, baitAt).ToString("F1") + ")")) return;
                log.Add("고블린이 떨어진 장물을 주움");
                step++; break;
            case 18:
                if (Until(Vector3.Distance(bait.transform.position, baitAt) > 4f || robber.state == Monster.S.Sleep, 15, "고블린이 장물 들고 달아나기 (상태 " + robber.state + ")")) return;
                log.Add("고블린이 장물을 들고 " + Vector3.Distance(bait.transform.position, baitAt).ToString("F1") + "m 달아남 (상태 " + robber.state + ")");
                if (robber.HasPrize)
                {
                    robber.Knock(Vector3.forward, me);
                    if (robber.HasPrize || bait.thief || bait.state != Loot.St.World) { NetFail("밀쳤는데 고블린이 장물을 안 떨어뜨림"); return; }
                    log.Add("밀치니 고블린이 장물을 떨어뜨림");
                }
                else if (bait.thief) { NetFail("고블린이 내려놓은 장물이 풀리지 않음"); return; }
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
        // 용병: 종족마다 1P~4P 옷 색으로 한 명씩
        foreach (var old in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None)) if (old && old.name == "견본") Object.DestroyImmediate(old.gameObject);
        int n = 0;
        for (int race = 0; race < Ledger.Races.Length; race++)
            for (int seat = 0; seat < 4; seat++, n++)
            {
                var holder = new GameObject("견본").transform;
                holder.position = new Vector3(n * 1.05f - 7.9f, 0, 0);
                holder.rotation = Quaternion.Euler(0, seat == 3 ? 150f : 180f, 0);
                var p = new Puppet(holder, Merc.StyleFor(Ledger.Races[race], seat));
                p.Animate(seat == 3 ? 4.8f : 0f, 0.06f); p.Animate(seat == 3 ? 4.8f : 0f, 0.06f);
            }
        Shot(cam, "portrait_mercs", 1600, 520);
        Debug.Log("PORTRAIT saved");
    }
}
