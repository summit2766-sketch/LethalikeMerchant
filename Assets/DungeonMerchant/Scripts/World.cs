using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// 회색 상자로 만든 마을과 던전. 미술 없이 사이클을 시험하기 위한 임시 지형이다.
/// 던전 모양은 아래 글자 지도를 고치면 바뀐다.
public static class World
{
    public const float Cell = 4f, WallHeight = 3.6f;
    public static readonly Vector3 TownSpawn = new Vector3(0, 0.1f, -5f);
    public static readonly Vector3 DungeonOrigin = new Vector3(300, 0, 0);

    // # 벽   . 바닥   L 장물 받침대   M 순찰점   H 숨을 상자 더미   맨 아랫줄의 빈칸이 입구
    private static readonly string[] Map =
    {
        "#####################",
        "#L..#.....M....#..L.#",
        "#...#.###.####.#....#",
        "#.M...#L#....#...M.L#",
        "#...#.#.#.##.###.####",
        "##.##.....#L.#.....L#",
        "#..L#.###.####.###..#",
        "#.....#.H..M.....#.##",
        "####.##.####.###.#.L#",
        "#L...H..#..#.#L#....#",
        "#.##.####..H...#.####",
        "#..#....M.......#..L#",
        "##.####.###.#####...#",
        "#L...#...H......M..##",
        "#########.###########",
    };

    public static readonly List<Vector3> LootSpots = new List<Vector3>();
    public static readonly List<Vector3> PatrolPoints = new List<Vector3>();
    public static readonly List<Interactable> Stations = new List<Interactable>();
    public static Vector3 Entrance, YardSpawn, WagonPos;
    public static Wagon Wagon;
    public static float Depth;   // 입구에서 가장 깊은 곳까지의 거리

    private static readonly Dictionary<Color, Material> mats = new Dictionary<Color, Material>();
    private static Material baseMat;

    public static Material Mat(Color c)
    {
        if (mats.TryGetValue(c, out var m) && m) return m;
        if (!baseMat) baseMat = Resources.Load<Material>("Base");
        m = baseMat ? new Material(baseMat) : new Material(Shader.Find("Standard"));
        m.color = c;
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.1f);
        mats[c] = m;
        return m;
    }

    public static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Color color, bool collide = true)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, true);
        go.transform.position = center;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = Mat(color);
        if (!collide) Object.Destroy(go.GetComponent<Collider>());
        return go;
    }

    public static Vector3 CellPos(int row, int col)
    {
        return DungeonOrigin + new Vector3(col * Cell, 0, (Map.Length - 1 - row) * Cell);
    }

    public static void Build()
    {
        LootSpots.Clear(); PatrolPoints.Clear(); Stations.Clear(); mats.Clear();
        BuildTown(new GameObject("마을").transform);
        BuildDungeon(new GameObject("던전").transform);
        Physics.SyncTransforms();
        BakeNavigation();
    }

    private static void BuildTown(Transform root)
    {
        Box(root, "땅", new Vector3(0, -0.25f, 0), new Vector3(44, 0.5f, 44), new Color(0.36f, 0.42f, 0.28f));
        for (int i = 0; i < 4; i++)
        {
            bool side = i < 2; float s = i % 2 == 0 ? -1 : 1;
            Box(root, "울타리", side ? new Vector3(s * 22, 1, 0) : new Vector3(0, 1, s * 22), side ? new Vector3(0.5f, 2, 44) : new Vector3(44, 2, 0.5f), new Color(0.30f, 0.22f, 0.15f));
        }
        Station(root, Interactable.Tavern, "용병 주점", "E  용병단 고용", new Vector3(-9, 0, 6), new Color(0.55f, 0.32f, 0.18f));
        Station(root, Interactable.Board, "의뢰서 벽", "E  의뢰 수주와 출발", new Vector3(-3, 0, 9), new Color(0.50f, 0.45f, 0.30f));
        Station(root, Interactable.Shop, "나의 상점", "E  감정과 판매", new Vector3(3, 0, 9), new Color(0.25f, 0.40f, 0.55f));
        Station(root, Interactable.Guild, "길드 창구", "E  상납", new Vector3(9, 0, 6), new Color(0.50f, 0.20f, 0.20f));
    }

    private static void Station(Transform root, int kind, string label, string prompt, Vector3 pos, Color color)
    {
        Box(root, label + " 뒷벽", pos + new Vector3(0, 1.6f, 1.2f), new Vector3(4, 3.2f, 0.3f), color * 0.7f);
        var counter = Box(root, label, pos + new Vector3(0, 0.55f, 0), new Vector3(3.2f, 1.1f, 0.9f), color);
        var use = counter.AddComponent<Interactable>();
        use.kind = kind; use.label = label; use.prompt = prompt;
        Stations.Add(use);
    }

    private static void BuildDungeon(Transform root)
    {
        var rock = new Color(0.33f, 0.31f, 0.30f); var floor = new Color(0.24f, 0.22f, 0.21f);
        var crate = new Color(0.40f, 0.29f, 0.17f); var table = new Color(0.30f, 0.24f, 0.20f);
        int rows = Map.Length, cols = Map[0].Length;
        float w = cols * Cell, d = rows * Cell;
        var mid = DungeonOrigin + new Vector3(w / 2 - Cell / 2, 0, d / 2 - Cell / 2);
        Box(root, "바닥", mid + Vector3.down * 0.25f, new Vector3(w, 0.5f, d), floor);
        Box(root, "천장", mid + Vector3.up * (WallHeight + 0.25f), new Vector3(w, 0.5f, d), rock);

        for (int r = 0; r < rows; r++)
        for (int c = 0; c < cols; c++)
        {
            char ch = Map[r][c]; var p = CellPos(r, c);
            if (ch == '#') { Box(root, "암벽", p + Vector3.up * WallHeight / 2, new Vector3(Cell, WallHeight, Cell), rock); continue; }
            if (r == rows - 1) Entrance = p;
            if (ch == 'L') { Box(root, "받침대", p + Vector3.up * 0.35f, new Vector3(1.1f, 0.7f, 1.1f), table); LootSpots.Add(p + Vector3.up * 1.0f); }
            if (ch == 'M') PatrolPoints.Add(p);
            if (ch == 'H')
            {
                // 통로 한쪽에 붙여 쌓아 반대쪽으로 적이 지나갈 수 있게 둔다.
                Box(root, "상자", p + new Vector3(-1.3f, 0.6f, -0.65f), Vector3.one * 1.2f, crate);
                Box(root, "상자", p + new Vector3(-1.3f, 0.6f, 0.65f), Vector3.one * 1.2f, crate);
                Box(root, "상자", p + new Vector3(-1.3f, 1.7f, 0.1f), Vector3.one * 1.0f, crate);
            }
        }
        Depth = (rows - 1) * Cell;

        // 입구 앞마당과 짐마차
        var yard = Entrance + new Vector3(0, 0, -Cell / 2 - 12);
        Box(root, "앞마당", yard + Vector3.down * 0.25f, new Vector3(30, 0.5f, 24), new Color(0.22f, 0.25f, 0.20f));
        Box(root, "절벽", yard + new Vector3(-15.5f, 2, 0), new Vector3(1, 4, 24), rock);
        Box(root, "절벽", yard + new Vector3(15.5f, 2, 0), new Vector3(1, 4, 24), rock);
        Box(root, "절벽", yard + new Vector3(0, 2, -12.5f), new Vector3(32, 4, 1), rock);
        WagonPos = Entrance + new Vector3(0, 0, -13);
        Wagon = Wagon.Create(root, WagonPos);
        YardSpawn = Entrance + new Vector3(-3, 0.1f, -6);
    }

    private static void BakeNavigation()
    {
        var bounds = new Bounds(DungeonOrigin + new Vector3(40, 2, 16), new Vector3(120, 12, 120));
        var sources = new List<NavMeshBuildSource>();
        NavMeshBuilder.CollectSources(bounds, 1 << 0, NavMeshCollectGeometry.PhysicsColliders, 0, new List<NavMeshBuildMarkup>(), sources);
        var data = NavMeshBuilder.BuildNavMeshData(NavMesh.GetSettingsByID(0), sources, bounds, Vector3.zero, Quaternion.identity);
        NavMesh.RemoveAllNavMeshData();
        NavMesh.AddNavMeshData(data);
    }
}
