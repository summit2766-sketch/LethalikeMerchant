using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/// 프로젝트를 처음 열 때 필요한 씬과 재질을 만들고, 사이클 전체를 자동으로 한 바퀴 돌려 보는 점검을 제공한다.
/// 메뉴: Dungeon Merchant → 사이클 자동 점검
[InitializeOnLoad]
public static class Setup
{
    private const string ScenePath = "Assets/DungeonMerchant/Main.unity";
    private const string MatPath = "Assets/DungeonMerchant/Resources/Base.mat";
    private const string SmokeKey = "DungeonMerchant.Smoke";

    static Setup()
    {
        EditorApplication.delayCall += Prepare;
        if (SessionState.GetBool(SmokeKey, false)) EditorApplication.update += SmokeTick;
    }

    public static void Prepare()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!File.Exists(MatPath))
        {
            // 빌드에도 Standard 셰이더가 들어가도록 재질 하나를 Resources에 둔다.
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")), MatPath);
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

    private static int step; private static double wait; private static int errors; private static string firstError;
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

    private static void SmokeTick()
    {
        if (!EditorApplication.isPlaying || !Game.I) return;
        if (step == 0) { Application.logMessageReceived += OnLog; errors = 0; firstError = null; log.Clear(); }
        if (errors > 0) { Fail("실행 중 오류: " + firstError); return; }
        var g = Game.I; var l = g.ledger;
        switch (step)
        {
            case 0:
                g.StartSession(NetMode.Solo);
                if (g.phase != Phase.Town || !g.local) { Fail("혼자 시작 실패"); return; }
                step++; break;
            case 1:
                if (Wait(0.5)) return;
                g.Request(new Req(Req.Depart));
                if (g.phase != Phase.Town) { Fail("의뢰와 고용 없이 출발함"); return; }
                g.Request(new Req(Req.Hire, 2));
                if (l.tier == 2) { Fail("20G로 60G 용병단을 고용함"); return; }
                g.Request(new Req(Req.Hire, 0));
                g.Request(new Req(Req.Quest, 1));
                g.Request(new Req(Req.Depart));
                if (g.phase != Phase.Dungeon) { Fail("출발 실패: " + l.notice); return; }
                log.Add("출발: 장물 " + g.loot.Count + "점, 적 " + g.monsters.Count + "마리, 용병 체력 " + g.local.hp);
                if (g.loot.Count != 12 || g.monsters.Count != 4) { Fail("장물·적 수가 의뢰와 다름"); return; }
                if (g.local.maxHp != Ledger.Tiers[0].hp) { Fail("용병단 체력이 반영되지 않음"); return; }
                step++; break;
            case 2:
            {
                if (Wait(1.0)) return;
                if (Vector3.Distance(g.local.transform.position, World.YardSpawn) > 3f) { Fail("앞마당으로 이동하지 않음: " + g.local.transform.position); return; }
                // 입구에서 모든 장물 받침대와 순찰점까지 길이 이어지는지 확인한다.
                var path = new NavMeshPath(); int unreachable = 0;
                var targets = new List<Vector3>(World.PatrolPoints);
                foreach (var s in World.LootSpots) targets.Add(s + new Vector3(0, -1f, 1.2f));
                foreach (var t in targets)
                {
                    if (!NavMesh.SamplePosition(t, out var hit, 2.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(World.YardSpawn, out var from, 2.5f, NavMesh.AllAreas) ||
                        !NavMesh.CalculatePath(from.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) unreachable++;
                }
                log.Add("길 찾기: 목적지 " + targets.Count + "곳 중 막힌 곳 " + unreachable);
                if (unreachable > 0) { Fail("입구에서 닿지 못하는 곳이 있음"); return; }
                foreach (var f in g.monsters.Values)
                    if (!f.GetComponent<NavMeshAgent>() || !f.GetComponent<NavMeshAgent>().isOnNavMesh) { Fail("적이 길 위에 서지 못함"); return; }

                // 한 손 장물과 두 손 장물을 하나씩 집는다.
                Loot small = null, big = null;
                foreach (var item in g.loot.Values) { if (item.Info.twoHanded) big = big ?? item; else small = small ?? item; }
                if (!small || !big) { Fail("한 손·두 손 장물이 모두 나오지 않음"); return; }
                g.local.Teleport(small.transform.position + Vector3.back * 1.2f);
                g.Request(new Req(Req.Pickup, small.id));
                if (small.state != Loot.St.Held || g.local.slots[1] != small.id || g.local.selected != 1) { Fail("한 손 장물 줍기 실패"); return; }
                g.local.Teleport(big.transform.position + Vector3.back * 1.2f);
                g.Request(new Req(Req.Pickup, big.id));
                if (g.local.twoHanded != big.id) { Fail("두 손 장물 줍기 실패"); return; }
                g.Request(new Req(Req.Pickup, small.id + 100));
                // 짐칸 위에서 둘 다 내려놓는다.
                var bed = World.WagonPos + Vector3.up * 1.4f;
                g.local.Teleport(World.WagonPos + new Vector3(-2.2f, 0.1f, 0f));
                g.Request(new Req(Req.Drop, big.id, bed, Vector3.zero));
                g.Request(new Req(Req.Drop, small.id, bed + new Vector3(0.3f, 0.6f, 1.0f), Vector3.zero));
                if (big.state != Loot.St.World || small.state != Loot.St.World || g.local.twoHanded >= 0 || g.local.slots[1] >= 0) { Fail("내려놓기 실패"); return; }
                step++; break;
            }
            case 3:
                if (Wait(1.5)) return;
                int resting = 0;
                foreach (var item in g.loot.Values) if (World.Wagon.Contains(item.transform.position)) resting++;
                log.Add("짐칸에 놓인 장물 " + resting + "점");
                if (resting != 2) { Fail("장물이 짐칸에 머물지 않음"); return; }
                g.Request(new Req(Req.Lever));
                if (g.phase != Phase.Leaving) { Fail("레버가 작동하지 않음"); return; }
                step++; break;
            case 4:
                if (Wait(3.5)) return;
                if (g.phase != Phase.Town) { Fail("마을로 돌아오지 않음"); return; }
                log.Add("귀환: 재고 " + l.stock.Count + "점, 남은 원정 " + l.expeditionsLeft + "회, 금고 " + l.gold + "G");
                if (l.stock.Count != 2 || l.expeditionsLeft != 2 || l.tier != -1) { Fail("귀환 후 장부가 맞지 않음"); return; }
                if (Vector3.Distance(g.local.transform.position, World.TownSpawn) > 3f) { Fail("마을 위치로 돌아오지 않음"); return; }
                g.Request(new Req(Req.List, 0));
                if (l.stock[0].saleTimer >= 0f) { Fail("미감정 물건이 진열됨"); return; }
                g.Request(new Req(Req.Appraise, 0)); g.Request(new Req(Req.Appraise, 1));
                int before = l.stock[0].price;
                g.Request(new Req(Req.Appraise, 0));
                if (l.stock[0].price != before) { Fail("감정을 다시 뽑을 수 있음"); return; }
                log.Add("감정: " + Ledger.GradeNames[l.stock[0].grade] + " " + l.stock[0].price + "G, " + Ledger.GradeNames[l.stock[1].grade] + " " + l.stock[1].price + "G");
                expected = l.gold + l.stock[0].price + l.stock[1].price;
                g.Request(new Req(Req.List, 0)); g.Request(new Req(Req.List, 1));
                step++; break;
            case 5:
                if (Wait(Ledger.SaleSeconds + 1.0)) return;
                log.Add("판매 후 금고 " + l.gold + "G");
                if (l.gold != expected || l.stock.Count != 0) { Fail("판매 대금이 맞지 않음: " + l.gold + " != " + expected); return; }
                // 두 번째 원정은 전멸시킨다.
                g.Request(new Req(Req.Hire, 0)); g.Request(new Req(Req.Quest, 0)); g.Request(new Req(Req.Depart));
                if (g.phase != Phase.Dungeon || g.loot.Count != 7 || g.monsters.Count != 2) { Fail("두 번째 출발 실패"); return; }
                step++; break;
            case 6:
                if (Wait(0.5)) return;
                foreach (var item in g.loot.Values) { g.local.Teleport(item.transform.position + Vector3.back); g.Request(new Req(Req.Pickup, item.id)); break; }
                g.DamageMerc(g.local, 99);
                if (g.local.alive) { Fail("용병이 죽지 않음"); return; }
                step++; break;
            case 7:
                if (Wait(4.0)) return;
                log.Add("전멸 후: 재고 " + l.stock.Count + "점, 남은 원정 " + l.expeditionsLeft + "회, 금고 " + l.gold + "G");
                if (g.phase != Phase.Town || l.stock.Count != 0 || l.expeditionsLeft != 1 || !g.local.alive) { Fail("전멸 처리가 맞지 않음"); return; }
                // 세 번째 원정 뒤에는 기한이 차서 출발할 수 없어야 한다.
                g.Request(new Req(Req.Hire, 0)); g.Request(new Req(Req.Quest, 0)); g.Request(new Req(Req.Depart));
                g.local.Teleport(World.WagonPos + new Vector3(-2.2f, 0.1f, 0f));
                step++; break;
            case 8:
                if (Wait(0.5)) return;
                g.Request(new Req(Req.Lever));
                step++; break;
            case 9:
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
            case 10:
                if (Wait(0.5)) return;
                if (g.phase != Phase.Menu) { Fail("메뉴로 돌아오지 않음"); return; }
                g.StartSession(NetMode.Host);
                if (g.phase != Phase.Town || Net.Mode != NetMode.Host) { Fail("방 만들기 실패: " + g.menuNotice); return; }
                step++; break;
            case 11:
                if (Wait(1.0)) return;
                g.Request(new Req(Req.Hire, 0)); g.Request(new Req(Req.Quest, 0)); g.Request(new Req(Req.Depart));
                if (g.phase != Phase.Dungeon) { Fail("호스트로 출발 실패"); return; }
                log.Add("방 만들기와 호스트 출발 확인 (UDP " + Net.Port + ")");
                step++; break;
            case 12:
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

    private static int expected;

    /// 인형 몸의 앞뒤 모습을 그림 파일로 남긴다. 화면 없이 생김새를 확인하는 용도다.
    public static void Portrait()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        World.Box(null, "바닥", new Vector3(0, -0.05f, 0), new Vector3(30, 0.1f, 12), new Color(0.3f, 0.3f, 0.3f));
        var sun = new GameObject("해").AddComponent<Light>();
        sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(40, 160, 0);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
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
        var rt = new RenderTexture(1600, 520, 24);
        cam.targetTexture = rt; cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); tex.Apply();
        Directory.CreateDirectory("Logs");
        File.WriteAllBytes("Logs/portrait.png", tex.EncodeToPNG());
        Debug.Log("PORTRAIT saved");
    }
}
