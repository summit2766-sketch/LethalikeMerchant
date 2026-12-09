using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// 마을과 던전 지형. 마을과 입구 앞마당은 고정이고, 던전 안쪽은 원정마다 씨앗 숫자로 새로 짓는다.
/// 같은 씨앗이면 호스트와 참가자가 똑같은 던전을 얻는다.
public static class World
{
    public const float Cell = 2.8f, RoomHeight = 4.2f, HallHeight = 2.5f, Wall = 0.3f;
    public const int GW = 31, GD = 23;
    public const int SolidMask = (1 << 0) | (1 << Door.Layer);   // 몸과 시야를 막는 것
    public static readonly Vector3 TownSpawn = new Vector3(0, 0.1f, -5f);
    public static readonly Vector3 Entrance = new Vector3(300, 0, 0);
    public static readonly Vector3 WagonPos = Entrance + new Vector3(0, 0, -13);
    public static readonly Vector3 YardSpawn = Entrance + new Vector3(-3, 0.1f, -6);

    public struct Spot { public Vector3 pos; public float yaw; }

    public static readonly List<Interactable> Stations = new List<Interactable>();
    public static readonly List<Vector3> LootSpots = new List<Vector3>();
    public static readonly List<Vector3> PatrolPoints = new List<Vector3>();
    public static readonly List<Spot> ChestSpots = new List<Spot>();   // 앞쪽은 진짜 상자, 남는 자리는 미믹 몫
    public static readonly List<Spot> Nooks = new List<Spot>();        // 잠든 고블린 자리
    public static readonly List<Door> Doors = new List<Door>();
    public static readonly List<Chest> Chests = new List<Chest>();
    public static readonly List<Mine> Mines = new List<Mine>();
    public struct Hide { public Bounds box; public Vector3 front; public int need; public Spot spot; public Door door; public bool low => need > 0; }   // need: 0 서서, 1 웅크려, 2 엎드려
    public static readonly List<Hide> Hides = new List<Hide>();   // 은신처. low면 웅크려야 들어간다
    public static Wagon Wagon;
    public static int BuiltSeed;
    public static string Ascii = "";   // 글자로 그린 이번 던전. 점검할 때 본다

    private static readonly Dictionary<Color, Material> mats = new Dictionary<Color, Material>();
    private static Material baseMat;
    private static Transform dungeon;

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
        return Shape(PrimitiveType.Cube, parent, name, center, size, color, collide);
    }

    public static GameObject Shape(PrimitiveType type, Transform parent, string name, Vector3 center, Vector3 size, Color color, bool collide = true)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, true);
        go.transform.position = center;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = Mat(color);
        if (group != null) group.Add(go);
        if (!collide)
        {
            // 바로 없앤다. 미뤄 두면 같은 프레임에 굽는 길 정보에 장식이 장애물로 찍힌다.
            Object.DestroyImmediate(go.GetComponent<Collider>());
        }
        return go;
    }

    public static void Build()
    {
        Stations.Clear(); mats.Clear(); BuiltSeed = 0;
        BuildTown(new GameObject("마을").transform);
        BuildYard(new GameObject("앞마당").transform);
    }

    public static readonly List<string> RoomNames = new List<string>();   // 이번 던전의 방 종류. 점검할 때 본다
    private static readonly string[] FurnitureKeys = { "shelf_weight", "crates_weight", "barrels_weight", "bones_weight", "table_weight", "bed_weight", "cart_weight", "curtain_weight", "rack_weight", "sacks_weight", "rubble_weight" };

    /// 비율대로 하나를 뽑는다.
    private static int Weighted(System.Random r, int count, System.Func<int, int> weight)
    {
        int total = 0; for (int k = 0; k < count; k++) total += Mathf.Max(0, weight(k));
        if (total <= 0) return r.Next(count);
        int roll = r.Next(total);
        for (int k = 0; k < count; k++) { roll -= Mathf.Max(0, weight(k)); if (roll < 0) return k; }
        return count - 1;
    }

    private static List<GameObject> group;

    /// 이 뒤에 만드는 상자들을 한 묶음으로 기억해 둔다. Dress가 묶음을 닫는다.
    private static void Begin() { group = new List<GameObject>(); }

    /// 묶음의 겉모습을 모형 하나로 바꾼다. 모형이 없으면 상자 모습 그대로 둔다. 부딪히는 범위는 어느 쪽이든 상자 그대로다.
    private static bool Dress(Spot s, string model, Vector3 local, Vector3 size, Kit.Fit fit = Kit.Fit.Stretch, int quarter = 0)
    {
        var made = group; group = null;
        var q = Quaternion.Euler(0, s.yaw, 0);
        if (!Kit.Put(dungeon, model, s.pos + q * local, size, q, fit, quarter)) return false;
        if (made != null) foreach (var go in made) { var rend = go.GetComponent<Renderer>(); if (rend) rend.enabled = false; }
        return true;
    }

    /// 원기둥으로 만든 통을 모형으로 바꾼다.
    private static void Drum(GameObject cylinder, string model = "barrel_large")
    {
        var t = cylinder.transform; var size = t.lossyScale; size.y *= 2f;
        if (Kit.Put(t.parent, model, t.position, size, t.rotation, Kit.Fit.Stretch)) cylinder.GetComponent<Renderer>().enabled = false;
    }

    private static readonly Dictionary<PrimitiveType, Mesh> roundMesh = new Dictionary<PrimitiveType, Mesh>();

    /// 상자로 만든 것의 겉모습만 둥글게(공·원기둥·알약 모양) 바꾼다. 부딪히는 범위는 상자 그대로라서 길과 은신 판정은 달라지지 않는다.
    public static GameObject Round(GameObject go, PrimitiveType type = PrimitiveType.Sphere)
    {
        if (!roundMesh.TryGetValue(type, out var mesh) || !mesh)
        {
            var sample = GameObject.CreatePrimitive(type);
            mesh = sample.GetComponent<MeshFilter>().sharedMesh;
            Object.DestroyImmediate(sample);
            roundMesh[type] = mesh;
        }
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        if (type != PrimitiveType.Sphere)
        {
            // 원기둥과 알약 모양은 원래 키가 상자의 두 배다.
            var size = go.transform.localScale; size.y *= 0.5f; go.transform.localScale = size;
            var box = go.GetComponent<BoxCollider>(); if (box) box.size = new Vector3(1f, 2f, 1f);
        }
        return go;
    }

    private static GameObject Tilt(GameObject go, float x, float y, float z) { go.transform.rotation = Quaternion.Euler(x, y, z); return go; }

    /// 맞배지붕. 용마루가 앞뒤(z)로 뻗고 좌우로 흘러내린다. 박공은 계단처럼 쌓아 막는다.
    private static void Roof(Transform root, Vector3 eave, float width, float depth, float rise, Color tile, Color gable)
    {
        float half = width / 2 + 0.35f, len = Mathf.Sqrt(half * half + rise * rise), angle = Mathf.Atan2(rise, half) * Mathf.Rad2Deg;
        Tilt(Box(root, "지붕", eave + new Vector3(-half / 2, rise / 2, 0), new Vector3(len, 0.16f, depth + 0.7f), tile, false), 0, 0, angle);
        Tilt(Box(root, "지붕", eave + new Vector3(half / 2, rise / 2, 0), new Vector3(len, 0.16f, depth + 0.7f), tile, false), 0, 0, -angle);
        Box(root, "용마루", eave + new Vector3(0, rise + 0.02f, 0), new Vector3(0.3f, 0.2f, depth + 0.8f), tile * 0.75f, false);
        for (int k = 0; k < 4; k++)
            foreach (float side in new[] { -1f, 1f })
                Box(root, "박공", eave + new Vector3(0, rise * (k + 0.5f) / 4.6f, side * (depth / 2 - 0.1f)), new Vector3(width * (1f - (k + 0.5f) / 4.4f), rise / 4.4f, 0.2f), gable, false);
    }

    private static void Barrel(Transform root, Vector3 at, float size = 1f)
    {
        var wood = new Color(0.45f, 0.30f, 0.16f);
        var drum = Shape(PrimitiveType.Cylinder, root, "통", at + Vector3.up * 0.45f * size, new Vector3(0.7f, 0.45f, 0.7f) * size, wood);
        Drum(drum);
        if (!drum.GetComponent<Renderer>().enabled) return;
        Shape(PrimitiveType.Cylinder, root, "테", at + Vector3.up * 0.62f * size, new Vector3(0.73f, 0.03f, 0.73f) * size, new Color(0.25f, 0.25f, 0.27f), false);
        Shape(PrimitiveType.Cylinder, root, "테", at + Vector3.up * 0.28f * size, new Vector3(0.73f, 0.03f, 0.73f) * size, new Color(0.25f, 0.25f, 0.27f), false);
    }

    private static void Tree(Transform root, Vector3 at, float size)
    {
        Shape(PrimitiveType.Cylinder, root, "나무 줄기", at + Vector3.up * 1.1f * size, new Vector3(0.35f, 1.1f, 0.35f) * size, new Color(0.33f, 0.24f, 0.15f));
        Round(Box(root, "나뭇잎", at + Vector3.up * 2.8f * size, new Vector3(2.4f, 2.0f, 2.4f) * size, new Color(0.22f, 0.42f, 0.20f), false));
        Round(Box(root, "나뭇잎", at + Vector3.up * 3.8f * size, Vector3.one * 1.6f * size, new Color(0.27f, 0.50f, 0.24f), false));
        Round(Box(root, "나뭇잎", at + new Vector3(0.7f, 3.1f, 0.4f) * size, Vector3.one * 1.3f * size, new Color(0.25f, 0.46f, 0.22f), false));
    }

    private static void Lamp(Transform root, Vector3 at)
    {
        Box(root, "등불 기둥", at + Vector3.up * 1.3f, new Vector3(0.14f, 2.6f, 0.14f), new Color(0.22f, 0.18f, 0.14f));
        Box(root, "등불 팔", at + new Vector3(0.25f, 2.5f, 0), new Vector3(0.6f, 0.08f, 0.08f), new Color(0.22f, 0.18f, 0.14f), false);
        Box(root, "등불", at + new Vector3(0.5f, 2.25f, 0), new Vector3(0.22f, 0.3f, 0.22f), new Color(1f, 0.82f, 0.4f), false);
    }

    private static void BuildTown(Transform root)
    {
        var dirt = new Color(0.47f, 0.40f, 0.28f); var timber = new Color(0.30f, 0.21f, 0.13f);
        Box(root, "땅", new Vector3(0, -0.25f, 0), new Vector3(44, 0.5f, 44), new Color(0.36f, 0.42f, 0.28f));
        Box(root, "길", new Vector3(0, 0.01f, -4), new Vector3(3.2f, 0.02f, 20), dirt, false);
        Box(root, "길", new Vector3(0, 0.012f, 4.2f), new Vector3(24, 0.02f, 3.0f), dirt, false);
        for (int i = 0; i < 4; i++)
        {
            bool side = i < 2; float s = i % 2 == 0 ? -1 : 1;
            Box(root, "울타리", side ? new Vector3(s * 22, 1, 0) : new Vector3(0, 1, s * 22), side ? new Vector3(0.5f, 2, 44) : new Vector3(44, 2, 0.5f), timber);
        }
        Tavern(root, new Vector3(-9, 0, 6));
        Board(root, new Vector3(-3, 0, 9));
        Shop(root, new Vector3(3, 0, 9));
        Guild(root, new Vector3(9, 0, 6));

        // 광장 한가운데 우물
        var well = new Vector3(0, 0, 0.5f); var stone = new Color(0.55f, 0.55f, 0.52f);
        Shape(PrimitiveType.Cylinder, root, "우물", well + Vector3.up * 0.4f, new Vector3(1.8f, 0.4f, 1.8f), stone);
        Shape(PrimitiveType.Cylinder, root, "우물 물", well + Vector3.up * 0.79f, new Vector3(1.4f, 0.02f, 1.4f), new Color(0.15f, 0.28f, 0.40f), false);
        foreach (float x in new[] { -0.85f, 0.85f }) Box(root, "우물 기둥", well + new Vector3(x, 1.3f, 0), new Vector3(0.14f, 2.0f, 0.14f), timber);
        Box(root, "우물 들보", well + Vector3.up * 2.2f, new Vector3(1.9f, 0.12f, 0.12f), timber, false);
        Tilt(Box(root, "우물 지붕", well + new Vector3(0, 2.55f, 0.32f), new Vector3(2.2f, 0.08f, 0.9f), new Color(0.50f, 0.25f, 0.18f), false), -28, 0, 0);
        Tilt(Box(root, "우물 지붕", well + new Vector3(0, 2.55f, -0.32f), new Vector3(2.2f, 0.08f, 0.9f), new Color(0.50f, 0.25f, 0.18f), false), 28, 0, 0);
        Box(root, "두레박", well + new Vector3(0.2f, 1.25f, 0), new Vector3(0.28f, 0.3f, 0.28f), new Color(0.42f, 0.30f, 0.18f), false);
        Box(root, "두레박 줄", well + new Vector3(0.2f, 1.8f, 0), new Vector3(0.03f, 0.8f, 0.03f), new Color(0.75f, 0.68f, 0.5f), false);

        Tree(root, new Vector3(-17, 0, 15), 1.3f); Tree(root, new Vector3(17, 0, 16), 1.1f); Tree(root, new Vector3(-16, 0, -12), 1.0f);
        Tree(root, new Vector3(15, 0, -14), 1.4f); Tree(root, new Vector3(-6, 0, 17), 0.9f); Tree(root, new Vector3(6.5f, 0, 18), 1.0f);
        Lamp(root, new Vector3(-2.4f, 0, -2)); Lamp(root, new Vector3(2.4f, 0, -8)); Lamp(root, new Vector3(-6, 0, 2.2f)); Lamp(root, new Vector3(6, 0, 2.2f));
    }

    private static Interactable Counter(Transform root, int kind, string label, string prompt, Vector3 center, Vector3 size, Color color)
    {
        var use = Box(root, label, center, size, color).AddComponent<Interactable>();
        use.kind = kind; use.label = label; use.prompt = prompt;
        Stations.Add(use);
        return use;
    }

    /// 용병 모집소: 나무 뼈대가 드러난 주점. 맥주잔 간판과 술통이 있다.
    private static void Tavern(Transform root, Vector3 p)
    {
        var plaster = new Color(0.80f, 0.72f, 0.56f); var timber = new Color(0.30f, 0.20f, 0.12f); var wood = new Color(0.55f, 0.36f, 0.20f);
        var mid = p + new Vector3(0, 0, 3.4f);
        Box(root, "주점", mid + Vector3.up * 1.6f, new Vector3(5.0f, 3.2f, 3.6f), plaster);
        foreach (float x in new[] { -2.5f, -0.85f, 0.85f, 2.5f }) Box(root, "기둥", mid + new Vector3(x, 1.6f, -1.82f), new Vector3(0.2f, 3.2f, 0.12f), timber, false);
        foreach (float y in new[] { 0.1f, 1.9f, 3.15f }) Box(root, "가로대", mid + new Vector3(0, y, -1.82f), new Vector3(5.1f, 0.18f, 0.12f), timber, false);
        Tilt(Box(root, "가새", mid + new Vector3(-1.68f, 1.0f, -1.83f), new Vector3(0.14f, 2.3f, 0.1f), timber, false), 0, 0, 40);
        Tilt(Box(root, "가새", mid + new Vector3(1.68f, 1.0f, -1.83f), new Vector3(0.14f, 2.3f, 0.1f), timber, false), 0, 0, -40);
        Box(root, "문", mid + new Vector3(0, 0.95f, -1.83f), new Vector3(1.1f, 1.7f, 0.1f), new Color(0.22f, 0.14f, 0.08f), false);
        foreach (float x in new[] { -1.68f, 1.68f }) Box(root, "창", mid + new Vector3(x, 2.5f, -1.83f), new Vector3(0.8f, 0.7f, 0.1f), new Color(1f, 0.80f, 0.35f), false);
        Roof(root, mid + Vector3.up * 3.2f, 5.0f, 3.6f, 1.9f, new Color(0.52f, 0.22f, 0.16f), plaster);
        Box(root, "굴뚝", mid + new Vector3(1.5f, 4.6f, 0.8f), new Vector3(0.6f, 1.8f, 0.6f), new Color(0.45f, 0.42f, 0.40f), false);

        Counter(root, Interactable.Tavern, "용병 모집소", "E  용병 고르기", p + Vector3.up * 0.55f, new Vector3(3.2f, 1.1f, 0.8f), wood);
        Box(root, "판매대 상판", p + Vector3.up * 1.13f, new Vector3(3.5f, 0.08f, 1.0f), wood * 0.75f, false);
        foreach (float x in new[] { -0.9f, 0.2f, 1.0f })
        {
            Box(root, "맥주잔", p + new Vector3(x, 1.29f, 0.05f), new Vector3(0.16f, 0.24f, 0.16f), new Color(0.90f, 0.70f, 0.25f), false);
            Box(root, "거품", p + new Vector3(x, 1.43f, 0.05f), new Vector3(0.18f, 0.06f, 0.18f), Color.white, false);
        }
        // 맥주잔 간판
        var sign = p + new Vector3(-2.6f, 0, -0.3f);
        Box(root, "간판 기둥", sign + Vector3.up * 1.6f, new Vector3(0.16f, 3.2f, 0.16f), timber);
        Box(root, "간판 팔", sign + new Vector3(0.55f, 3.0f, 0), new Vector3(1.2f, 0.1f, 0.1f), timber, false);
        Box(root, "간판", sign + new Vector3(0.65f, 2.4f, 0), new Vector3(0.9f, 0.9f, 0.08f), wood, false);
        foreach (float z in new[] { -0.06f, 0.06f })
        {
            Box(root, "간판 잔", sign + new Vector3(0.6f, 2.36f, z), new Vector3(0.36f, 0.46f, 0.04f), new Color(0.95f, 0.75f, 0.25f), false);
            Box(root, "간판 거품", sign + new Vector3(0.6f, 2.65f, z), new Vector3(0.42f, 0.14f, 0.04f), Color.white, false);
            Box(root, "간판 손잡이", sign + new Vector3(0.86f, 2.36f, z), new Vector3(0.1f, 0.3f, 0.04f), new Color(0.95f, 0.75f, 0.25f), false);
        }
        Barrel(root, p + new Vector3(2.3f, 0, 0.2f)); Barrel(root, p + new Vector3(2.9f, 0, 0.9f)); Barrel(root, p + new Vector3(2.5f, 0.9f, 0.55f), 0.8f);
        // 바깥 자리
        Box(root, "탁자", p + new Vector3(-1.2f, 0.7f, -2.4f), new Vector3(1.4f, 0.08f, 0.8f), wood);
        Box(root, "탁자 다리", p + new Vector3(-1.2f, 0.35f, -2.4f), new Vector3(0.14f, 0.7f, 0.14f), timber, false);
        foreach (float z in new[] { -3.1f, -1.7f }) Box(root, "걸상", p + new Vector3(-1.2f, 0.25f, z), new Vector3(1.3f, 0.5f, 0.3f), wood * 0.8f);
    }

    /// 의뢰서 벽: 지붕 달린 게시판에 의뢰서가 덕지덕지 붙어 있다.
    private static void Board(Transform root, Vector3 p)
    {
        var timber = new Color(0.32f, 0.22f, 0.13f); var plank = new Color(0.58f, 0.46f, 0.28f);
        foreach (float x in new[] { -1.75f, 1.75f }) Box(root, "게시판 기둥", p + new Vector3(x, 1.6f, 0), new Vector3(0.24f, 3.2f, 0.24f), timber);
        Counter(root, Interactable.Board, "의뢰서 벽", "E  의뢰 수주와 출발", p + Vector3.up * 1.55f, new Vector3(3.3f, 1.9f, 0.16f), plank);
        Tilt(Box(root, "게시판 지붕", p + new Vector3(0, 3.1f, -0.25f), new Vector3(4.2f, 0.1f, 1.3f), new Color(0.45f, 0.24f, 0.16f), false), 22, 0, 0);
        var paper = new Color(0.92f, 0.88f, 0.74f);
        float[] px = { -1.2f, -0.5f, 0.3f, 1.1f, -0.9f, 0.0f, 0.8f, -0.2f }, py = { 2.1f, 2.0f, 2.15f, 1.95f, 1.25f, 1.3f, 1.2f, 1.7f }, tilt = { 4, -6, 3, -3, -5, 6, 2, -8 };
        for (int i = 0; i < px.Length; i++)
        {
            Tilt(Box(root, "의뢰서", p + new Vector3(px[i], py[i], -0.1f), new Vector3(0.46f, 0.58f, 0.02f), i == 5 ? new Color(0.95f, 0.80f, 0.45f) : paper, false), 0, 0, tilt[i]);
            Box(root, "압정", p + new Vector3(px[i], py[i] + 0.24f, -0.12f), Vector3.one * 0.05f, new Color(0.75f, 0.15f, 0.12f), false);
        }
        Box(root, "칼 꽂힌 의뢰서", p + new Vector3(1.35f, 1.5f, -0.2f), new Vector3(0.04f, 0.04f, 0.3f), new Color(0.75f, 0.75f, 0.8f), false);
        Box(root, "나무 상자", p + new Vector3(-2.5f, 0.3f, 0.1f), new Vector3(0.7f, 0.6f, 0.7f), plank * 0.8f);
    }

    /// 나의 상점: 줄무늬 차양을 친 좌판. 뒤 선반에 물건이 놓여 있다.
    private static void Shop(Transform root, Vector3 p)
    {
        var wood = new Color(0.50f, 0.36f, 0.22f); var blue = new Color(0.22f, 0.40f, 0.62f); var cream = new Color(0.92f, 0.88f, 0.78f);
        Counter(root, Interactable.Shop, "나의 상점", "E  감정과 판매", p + Vector3.up * 0.55f, new Vector3(3.4f, 1.1f, 0.9f), blue);
        Box(root, "좌판 상판", p + Vector3.up * 1.13f, new Vector3(3.7f, 0.08f, 1.1f), wood, false);
        foreach (float x in new[] { -1.8f, 1.8f })
        {
            Box(root, "차양 기둥", p + new Vector3(x, 1.5f, -0.6f), new Vector3(0.12f, 3.0f, 0.12f), wood);
            Box(root, "차양 기둥", p + new Vector3(x, 1.8f, 1.5f), new Vector3(0.12f, 3.6f, 0.12f), wood);
        }
        for (int i = 0; i < 8; i++)
            Tilt(Box(root, "차양", p + new Vector3(-1.75f + i * 0.5f, 3.25f, 0.45f), new Vector3(0.5f, 0.06f, 2.6f), i % 2 == 0 ? blue : cream, false), -14, 0, 0);
        for (int i = 0; i < 8; i++)
            Box(root, "차양 술", p + new Vector3(-1.75f + i * 0.5f, 2.78f, -0.82f), new Vector3(0.5f, 0.22f, 0.04f), i % 2 == 0 ? cream : blue, false);
        // 뒤 선반과 진열품
        Box(root, "선반 뒷판", p + new Vector3(0, 1.5f, 1.6f), new Vector3(3.6f, 3.0f, 0.12f), wood * 0.8f);
        foreach (float y in new[] { 1.0f, 1.8f, 2.6f }) Box(root, "선반", p + new Vector3(0, y, 1.4f), new Vector3(3.4f, 0.07f, 0.4f), wood, false);
        Color[] goods = { new Color(0.90f, 0.72f, 0.20f), new Color(0.55f, 0.85f, 0.90f), new Color(0.75f, 0.30f, 0.25f), new Color(0.85f, 0.85f, 0.90f), new Color(0.50f, 0.30f, 0.60f), new Color(0.80f, 0.50f, 0.35f) };
        for (int i = 0; i < 12; i++)
        {
            float h = 0.18f + (i * 7 % 5) * 0.06f;
            Box(root, "진열품", p + new Vector3(-1.4f + (i % 4) * 0.93f, 1.04f + (i / 4) * 0.8f + h / 2, 1.38f), new Vector3(0.22f + (i % 3) * 0.06f, h, 0.22f), goods[i % goods.Length], false);
        }
        Box(root, "저울 받침", p + new Vector3(-1.1f, 1.3f, 0), new Vector3(0.06f, 0.3f, 0.06f), new Color(0.75f, 0.62f, 0.25f), false);
        Box(root, "저울 대", p + new Vector3(-1.1f, 1.46f, 0), new Vector3(0.6f, 0.04f, 0.04f), new Color(0.75f, 0.62f, 0.25f), false);
        foreach (float x in new[] { -1.38f, -0.82f }) Box(root, "저울 접시", p + new Vector3(x, 1.36f, 0), new Vector3(0.2f, 0.03f, 0.2f), new Color(0.75f, 0.62f, 0.25f), false);
        Box(root, "금고", p + new Vector3(1.1f, 1.32f, 0.05f), new Vector3(0.5f, 0.3f, 0.36f), new Color(0.25f, 0.25f, 0.28f), false);
        Box(root, "궤짝", p + new Vector3(2.6f, 0.35f, 0.3f), new Vector3(0.8f, 0.7f, 0.8f), wood);
        Tilt(Box(root, "궤짝", p + new Vector3(2.7f, 0.95f, 0.35f), new Vector3(0.6f, 0.5f, 0.6f), wood * 0.85f), 0, 20, 0);
        Box(root, "동전 간판", p + new Vector3(-2.15f, 2.3f, -0.6f), new Vector3(0.6f, 0.6f, 0.06f), new Color(0.95f, 0.78f, 0.25f), false);
    }

    /// 길드 창구: 돌기둥이 늘어선 관청. 붉은 깃발이 걸려 있다.
    private static void Guild(Transform root, Vector3 p)
    {
        var stone = new Color(0.62f, 0.60f, 0.56f); var dark = new Color(0.42f, 0.41f, 0.40f); var red = new Color(0.60f, 0.14f, 0.14f); var gold = new Color(0.90f, 0.72f, 0.25f);
        var mid = p + new Vector3(0, 0, 3.4f);
        Box(root, "단", p + new Vector3(0, 0.1f, 2.6f), new Vector3(6.0f, 0.2f, 5.6f), dark);
        Box(root, "길드 건물", mid + Vector3.up * 2.0f, new Vector3(5.2f, 3.6f, 3.2f), stone);
        foreach (float x in new[] { -2.3f, -0.9f, 0.9f, 2.3f })
        {
            Shape(PrimitiveType.Cylinder, root, "돌기둥", p + new Vector3(x, 1.95f, 1.2f), new Vector3(0.45f, 1.75f, 0.45f), stone);
            Box(root, "기둥 받침", p + new Vector3(x, 0.3f, 1.2f), new Vector3(0.65f, 0.2f, 0.65f), dark, false);
            Box(root, "기둥 머리", p + new Vector3(x, 3.75f, 1.2f), new Vector3(0.65f, 0.14f, 0.65f), dark, false);
        }
        Box(root, "처마 돌", p + new Vector3(0, 4.0f, 2.3f), new Vector3(5.8f, 0.4f, 3.0f), dark, false);
        for (int k = 0; k < 4; k++) Box(root, "박공", p + new Vector3(0, 4.38f + k * 0.34f, 1.0f), new Vector3(5.6f * (1f - k / 4.2f), 0.34f, 0.4f), stone, false);
        Tilt(Box(root, "길드 문장", p + new Vector3(0, 4.9f, 0.76f), new Vector3(0.5f, 0.5f, 0.08f), gold, false), 0, 0, 45);
        foreach (float x in new[] { -1.6f, 1.6f })
        {
            Box(root, "깃발", p + new Vector3(x, 2.55f, 1.05f), new Vector3(0.8f, 2.0f, 0.04f), red, false);
            Box(root, "깃발 금줄", p + new Vector3(x, 1.7f, 1.03f), new Vector3(0.8f, 0.12f, 0.04f), gold, false);
            Tilt(Box(root, "깃발 문장", p + new Vector3(x, 2.8f, 1.02f), new Vector3(0.3f, 0.3f, 0.04f), gold, false), 0, 0, 45);
        }
        Box(root, "길드 문", mid + new Vector3(0, 1.4f, -1.62f), new Vector3(1.5f, 2.4f, 0.1f), new Color(0.25f, 0.16f, 0.10f), false);
        Counter(root, Interactable.Guild, "길드 창구", "E  상납", p + Vector3.up * 0.55f, new Vector3(3.0f, 1.1f, 0.8f), red);
        Box(root, "창구 상판", p + Vector3.up * 1.13f, new Vector3(3.3f, 0.08f, 1.0f), new Color(0.30f, 0.20f, 0.14f), false);
        Box(root, "장부", p + new Vector3(-0.6f, 1.21f, 0), new Vector3(0.5f, 0.08f, 0.36f), new Color(0.35f, 0.22f, 0.12f), false);
        Box(root, "돈자루", p + new Vector3(0.7f, 1.3f, 0), new Vector3(0.3f, 0.3f, 0.3f), gold * 0.85f, false);
        foreach (float x in new[] { -2.6f, 2.6f }) Box(root, "화분", p + new Vector3(x, 0.4f, -0.3f), new Vector3(0.6f, 0.8f, 0.6f), dark);
    }

    private static void BuildYard(Transform root)
    {
        var rock = new Color(0.30f, 0.29f, 0.28f);
        var mid = Entrance + new Vector3(0, 0, -12);
        Box(root, "앞마당", mid + Vector3.down * 0.25f, new Vector3(30, 0.5f, 24), new Color(0.20f, 0.23f, 0.18f));
        Box(root, "절벽", mid + new Vector3(-15.5f, 3, 0), new Vector3(1, 6, 24), rock);
        Box(root, "절벽", mid + new Vector3(15.5f, 3, 0), new Vector3(1, 6, 24), rock);
        Box(root, "절벽", mid + new Vector3(0, 3, -12.5f), new Vector3(32, 6, 1), rock);
        // 던전 입구가 뚫린 암벽
        const float gap = 2.2f, top = 2.4f, high = 8f;
        float sideWidth = (30f - gap) / 2f;
        Box(root, "암벽", Entrance + new Vector3(-(gap + sideWidth) / 2, high / 2, -0.3f), new Vector3(sideWidth, high, 0.6f), rock);
        Box(root, "암벽", Entrance + new Vector3((gap + sideWidth) / 2, high / 2, -0.3f), new Vector3(sideWidth, high, 0.6f), rock);
        Box(root, "암벽", Entrance + new Vector3(0, (top + high) / 2, -0.3f), new Vector3(gap, high - top, 0.6f), rock);
        Box(root, "입구 기둥", Entrance + new Vector3(-gap / 2 - 0.15f, top / 2, -0.75f), new Vector3(0.3f, top, 0.3f), new Color(0.36f, 0.25f, 0.15f));
        Box(root, "입구 기둥", Entrance + new Vector3(gap / 2 + 0.15f, top / 2, -0.75f), new Vector3(0.3f, top, 0.3f), new Color(0.36f, 0.25f, 0.15f));
        Box(root, "입구 들보", Entrance + new Vector3(0, top + 0.15f, -0.75f), new Vector3(gap + 0.9f, 0.3f, 0.3f), new Color(0.36f, 0.25f, 0.15f));
        Wagon = Wagon.Create(root, WagonPos);
    }

    // ───────── 던전 생성 ─────────

    /// 이번 던전의 칸 지도. 0 암반, 1 복도, 2 이상은 방 번호. 양피지 지도를 그릴 때 쓴다.
    public static int[,] Grid;
    /// 이 자리가 던전의 어느 칸인가. 던전 밖이면 false.
    public static bool CellOf(Vector3 p, out int x, out int z)
    {
        x = Mathf.FloorToInt((p.x - Entrance.x) / Cell + 0.5f) + GW / 2; z = Mathf.FloorToInt((p.z - Entrance.z) / Cell);
        return x >= 0 && z >= 0 && x < GW && z < GD;
    }

    public static Vector3 CellCenter(int x, int z) { return Entrance + new Vector3((x - GW / 2) * Cell, 0, z * Cell + Cell / 2); }

    private static readonly Vector2Int[] Dirs = { new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(-1, 0), new Vector2Int(0, -1) };   // 동 북 서 남

    private static int EdgeKey(Vector2Int a, Vector2Int b)
    {
        if (b.x == a.x + 1) return (a.x * GD + a.y) * 2;
        if (a.x == b.x + 1) return (b.x * GD + b.y) * 2;
        if (b.y == a.y + 1) return (a.x * GD + a.y) * 2 + 1;
        return (b.x * GD + b.y) * 2 + 1;
    }

    private static void Shuffle<T>(List<T> list, System.Random r)
    {
        for (int i = list.Count - 1; i > 0; i--) { int j = r.Next(i + 1); var t = list[i]; list[i] = list[j]; list[j] = t; }
    }

    // ───────── 돌·나무 질감 ─────────
    // 그림 한 장에 4×4로 든 질감을 잘라 쓴다. 이음매가 안 보이게 거울처럼 뒤집어 네 장을 붙인다.

    public const int TRock = 0, TCobble = 2, TWood = 3, TIron = 4, TBrick = 6, TBlock = 7, TLime = 8, TCloth = 11, TSoot = 15;
    private static Texture2D[] tileA, tileN; private static bool tilesTried;
    private static readonly Dictionary<(int, Color), Material> skins = new Dictionary<(int, Color), Material>();
    private static MaterialPropertyBlock block;

    private static void LoadTiles()
    {
        tilesTried = true;
        var a = Resources.Load<Texture2D>("Surfaces"); var n = Resources.Load<Texture2D>("Relief");
        if (!a || !n || !a.isReadable || !n.isReadable || a.width != n.width) return;
        var albedo = new Texture2D[16]; var normal = new Texture2D[16];
        int cell = a.width / 4, pad = cell / 32, size = cell - pad * 2;
        for (int i = 0; i < 16; i++)
        {
            int x0 = (i % 4) * cell + pad, y0 = (3 - i / 4) * cell + pad;
            albedo[i] = Mirror(a.GetPixels(x0, y0, size, size), size, false);
            normal[i] = Mirror(n.GetPixels(x0, y0, size, size), size, true);
        }
        tileA = albedo; tileN = normal;
    }

    private static Texture2D Mirror(Color[] src, int size, bool normal)
    {
        var t = new Texture2D(size * 2, size * 2, TextureFormat.RGBA32, true, normal);
        var dst = new Color[size * size * 4];
        for (int y = 0; y < size * 2; y++) for (int x = 0; x < size * 2; x++)
        {
            bool fx = x >= size, fy = y >= size;
            var c = src[(fy ? size * 2 - 1 - y : y) * size + (fx ? size * 2 - 1 - x : x)];
            if (normal) { if (fx) c.r = 1f - c.r; if (fy) c.g = 1f - c.g; c.a = 1f; }
            dst[y * size * 2 + x] = c;
        }
        t.SetPixels(dst); t.wrapMode = TextureWrapMode.Repeat; t.anisoLevel = 4; t.Apply(true, true);
        return t;
    }

    /// 상자에 질감을 입힌다. 크기에 맞춰 무늬가 늘어나지 않게 반복 횟수를 정한다.
    public static GameObject Skin(GameObject go, int tile, Color tint)
    {
        if (!tilesTried) LoadTiles();
        var rend = go.GetComponent<Renderer>();
        if (tileA == null) { rend.sharedMaterial = Mat(tint * 0.45f); return go; }
        if (!skins.TryGetValue((tile, tint), out var m) || !m)
        {
            var rough = Resources.Load<Material>("Rough");
            m = rough ? new Material(rough) : new Material(Shader.Find("Standard"));
            m.mainTexture = tileA[tile]; m.SetTexture("_BumpMap", tileN[tile]); m.EnableKeyword("_NORMALMAP");
            m.SetFloat("_BumpScale", 1.0f); m.SetFloat("_Glossiness", 0.12f); m.color = tint;
            skins[(tile, tint)] = m;
        }
        rend.sharedMaterial = m;
        var s = go.transform.lossyScale; var p = go.transform.position;
        var st = s.y <= 0.35f ? new Vector2(s.x, s.z) : new Vector2(Mathf.Max(s.x, s.z), s.y);
        if (block == null) block = new MaterialPropertyBlock();
        block.SetVector("_MainTex_ST", new Vector4(st.x / 4f, st.y / 4f, Mathf.Repeat((p.x + p.z) * 0.37f, 1f), Mathf.Repeat(p.y * 0.25f, 1f)));
        rend.SetPropertyBlock(block);
        return go;
    }

    // ───────── 은신처 ─────────

    /// 은신처 틈의 높이보다 몸이 낮으면 숨은 것이다. 키 작은 종족은 서서도 들어가는 곳이 있다.
    public static int HideAt(Vector3 feet, float bodyHeight)
    {
        int i = HideZone(feet);
        if (i < 0) return -1;
        var h = Hides[i];
        return bodyHeight <= h.box.size.y + 0.02f && (!h.door || !h.door.open) ? i : -1;
    }

    public static int HideAt(Vector3 feet, bool crouched, bool prone = false)
    {
        return HideAt(feet, prone ? Merc.ProneHeight : crouched ? Merc.CrouchHeight : Merc.StandHeight);
    }

    /// 자세나 문과 상관없이, 발이 어느 은신처 자리에 들어와 있는지.
    public static int HideZone(Vector3 feet)
    {
        var p = feet + Vector3.up * 0.3f;
        for (int i = 0; i < Hides.Count; i++) if (Hides[i].box.Contains(p)) return i;
        return -1;
    }

    private static readonly List<NavMeshBuildSource> noWalk = new List<NavMeshBuildSource>();   // 적이 들어가지 못하는 곳

    private static void AddHide(Spot s, Vector3 center, Vector3 size, Vector3 front, int need, Door door = null)
    {
        var q = Quaternion.Euler(0, s.yaw, 0); var e = q * size;
        Hides.Add(new Hide { box = new Bounds(s.pos + q * center, new Vector3(Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z))), front = s.pos + q * front, need = need, spot = s, door = door });
    }

    private static readonly Color Teal = new Color(0.55f, 0.95f, 0.9f);

    /// 벽에 붙은 낮은 평상. 엎드려야(Z) 밑으로 기어 들어간다.
    private static void LeanTo(Spot s)
    {
        var wood = new Color(0.8f, 0.7f, 0.6f);
        Skin(Place(s, new Vector3(0, 0.84f, 0.55f), new Vector3(2.0f, 0.08f, 1.1f), wood), TWood, wood);
        foreach (float x in new[] { -0.96f, 0.96f }) Skin(Place(s, new Vector3(x, 0.40f, 0.55f), new Vector3(0.08f, 0.80f, 1.1f), wood), TWood, wood);
        for (int i = 0; i < 5; i++)   // 앞을 가리는 천 조각. 사이로 밖이 보인다.
            Skin(Place(s, new Vector3(-0.74f + i * 0.37f, 0.56f - (i % 2) * 0.05f, 1.12f), new Vector3(0.27f, 0.44f + (i % 2) * 0.10f, 0.02f), Teal, false), TCloth, Teal);
        Place(s, new Vector3(0, 0.03f, 0.55f), new Vector3(1.7f, 0.06f, 0.9f), new Color(0.42f, 0.37f, 0.2f), false);   // 짚
        AddHide(s, new Vector3(0, 0.40f, 0.55f), new Vector3(1.84f, 0.80f, 1.1f), new Vector3(0, 0.6f, 1.5f), 2);
    }

    /// 문 달린 옷장. 들어가서 문을 직접 닫아야 숨은 것이다. 문이 열려 있으면 그냥 서 있는 것과 같다.
    private static void Wardrobe(Spot s)
    {
        if (Doors.Count >= 60) { LeanTo(s); return; }
        var wood = new Color(0.7f, 0.58f, 0.5f); var q = Quaternion.Euler(0, s.yaw, 0);
        Skin(Place(s, new Vector3(0, 1.16f, 0.05f), new Vector3(1.5f, 2.32f, 0.06f), wood), TWood, wood);
        foreach (float x in new[] { -0.72f, 0.72f }) Skin(Place(s, new Vector3(x, 1.16f, 0.52f), new Vector3(0.07f, 2.32f, 1.0f), wood), TWood, wood);
        Skin(Place(s, new Vector3(0, 2.29f, 0.52f), new Vector3(1.5f, 0.07f, 1.0f), wood), TWood, wood);
        Skin(Place(s, new Vector3(0, 2.26f, 1.04f), new Vector3(1.3f, 0.14f, 0.02f), Teal, false), TCloth, Teal);   // 은신처 표시
        var door = Door.Create(dungeon, Doors.Count, s.pos + q * new Vector3(0, 0, 1.0f), s.yaw, false, true);
        Doors.Add(door);
        AddHide(s, new Vector3(0, 1.0f, 0.5f), new Vector3(1.3f, 2.0f, 0.9f), new Vector3(0, 1.2f, 1.5f), 0, door);
        noWalk.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Box, size = new Vector3(1.5f, 2.4f, 1.1f), transform = Matrix4x4.TRS(s.pos + q * new Vector3(0, 1.1f, 0.5f), q, Vector3.one), area = 1 });
    }

    /// 높은 선반. 옆의 궤짝을 딛고 뛰어올라 웅크리면 아래에서는 안 보인다.
    private static void Loft(Spot s)
    {
        var wood = new Color(0.75f, 0.64f, 0.54f);
        Skin(Place(s, new Vector3(-0.3f, 1.04f, 0.6f), new Vector3(1.6f, 0.12f, 1.2f), wood), TWood, wood);
        foreach (float x in new[] { -1.04f, 0.44f }) Skin(Place(s, new Vector3(x, 0.49f, 1.12f), new Vector3(0.12f, 0.98f, 0.12f), wood, false), TWood, wood);
        Skin(Place(s, new Vector3(0.84f, 0.275f, 0.5f), new Vector3(0.66f, 0.55f, 0.7f), wood), TWood, wood * 0.9f);   // 디딤 궤짝
        for (int i = 0; i < 4; i++)
            Skin(Place(s, new Vector3(-0.9f + i * 0.4f, 0.76f - (i % 2) * 0.07f, 1.21f), new Vector3(0.3f, 0.44f + (i % 2) * 0.14f, 0.02f), Teal, false), TCloth, Teal);
        Place(s, new Vector3(-0.3f, 1.13f, 0.55f), new Vector3(1.3f, 0.06f, 0.9f), new Color(0.42f, 0.37f, 0.2f), false);   // 짚
        AddHide(s, new Vector3(-0.3f, 1.7f, 0.6f), new Vector3(1.6f, 1.2f, 1.2f), new Vector3(-0.3f, 1.0f, 1.7f), 1);
    }

    /// 방을 서로 맞붙여 덩어리로 짓는다. 복도는 샛길 몇 줄뿐이고, 방 사이는 문이나 트인 벽으로 이어진다.
    public static void BuildDungeon(int seed, int rooms, int chests, int bodies, int mines, int pits)
    {
        if (dungeon) { dungeon.gameObject.SetActive(false); Object.Destroy(dungeon.gameObject); }
        dungeon = new GameObject("던전 " + seed).transform;
        LootSpots.Clear(); PatrolPoints.Clear(); ChestSpots.Clear(); Nooks.Clear(); Doors.Clear(); Chests.Clear(); Mines.Clear(); Hides.Clear(); noWalk.Clear();
        BuiltSeed = seed;
        var r = new System.Random(seed);
        var kind = new int[GW, GD];        // 0 암반, 1 복도, 2 이상은 방 번호
        Grid = kind;
        var side = new bool[GW, GD];       // 없어도 길이 이어지는 샛길
        var hole = new bool[GW, GD];
        var portals = new HashSet<int>();
        var rects = new List<RectInt>(); var zoneOf = new List<int>();
        var links = new List<Vector2Int>();   // 문이 날 자리. 두 칸씩 짝이다
        var vest = new List<Vector3Int>();    // 방에 딸린 한 칸짜리 곁방 (x, z, 방 번호)
        int cx = GW / 2, zones = 0;

        // 방 배치. 다 안 들어가면 처음부터 다시 굴린다. 같은 씨앗이면 늘 같은 결과다.
        for (int attempt = 0; attempt < 60; attempt++)
        {
            var rr = new System.Random(seed * 31 + attempt);
            var taken = new bool[GW, GD];
            rects.Clear(); zoneOf.Clear(); links.Clear(); vest.Clear(); zones = 0;
            int cap = attempt < 30 ? 5 : 4;
            bool Fits(int x, int z, int w, int d)
            {
                if (x < 1 || z < 2 || x + w > GW - 1 || z + d > GD - 1) return false;
                for (int i = x; i < x + w; i++) for (int j = z; j < z + d; j++) if (taken[i, j]) return false;
                return true;
            }
            void Take(int x, int z, int w, int d, int zone)
            {
                for (int i = x; i < x + w; i++) for (int j = z; j < z + d; j++) taken[i, j] = true;
                rects.Add(new RectInt(x, z, w, d)); zoneOf.Add(zone);
            }
            {
                int w = rr.Next(3, 5), d = rr.Next(2, 4), x = Mathf.Clamp(cx - rr.Next(w), 1, GW - 1 - w);
                Take(x, 2, w, d, zones++);
                links.Add(new Vector2Int(cx, 1)); links.Add(new Vector2Int(cx, 2));
            }
            for (int tries = 0; tries < 900 && rects.Count < rooms; tries++)
            {
                // 방이 한쪽으로만 뻗지 않게, 후보 셋 가운데 방이 적은 쪽(입구 기준 왼쪽·오른쪽)에 있는 방에서 뻗는다.
                int onLeft = 0, onRight = 0;
                foreach (var have in rects) { if (have.center.x < cx) onLeft++; else onRight++; }
                int pi = rr.Next(rects.Count);
                for (int c = 0; c < 2; c++)
                {
                    int other = rr.Next(rects.Count);
                    bool otherLeft = rects[other].center.x < cx, pickLeft = rects[pi].center.x < cx;
                    if (otherLeft != pickLeft && otherLeft == (onLeft < onRight)) pi = other;
                }
                var p = rects[pi];
                int w = rr.Next(2, cap), d = rr.Next(2, cap);
                if (w * d < 6 && rr.Next(3) > 0) continue;   // 좁은 방은 드물게
                int gap = rr.Next(6) == 0 ? 1 : 0, dir = rr.Next(4), x, z;
                Vector2Int a, b;   // a는 부모 방의 가장자리 칸, b는 그 바로 바깥 칸
                if (dir == 0 || dir == 2)
                {
                    z = p.yMin + rr.Next(-(d - 1), p.height);
                    x = dir == 0 ? p.xMax + gap : p.xMin - gap - w;
                    int at = rr.Next(Mathf.Max(z, p.yMin), Mathf.Min(z + d, p.yMax));
                    a = new Vector2Int(dir == 0 ? p.xMax - 1 : p.xMin, at); b = a + new Vector2Int(dir == 0 ? 1 : -1, 0);
                }
                else
                {
                    x = p.xMin + rr.Next(-(w - 1), p.width);
                    z = dir == 1 ? p.yMax + gap : p.yMin - gap - d;
                    int at = rr.Next(Mathf.Max(x, p.xMin), Mathf.Min(x + w, p.xMax));
                    a = new Vector2Int(at, dir == 1 ? p.yMax - 1 : p.yMin); b = a + new Vector2Int(0, dir == 1 ? 1 : -1);
                }
                if (!Fits(x, z, w, d)) continue;
                if (gap == 1 && (b.x < 1 || b.x >= GW - 1 || b.y < 2 || b.y >= GD - 1 || taken[b.x, b.y])) continue;
                bool merge = gap == 0 && rr.Next(100) < 30;   // 벽 없이 이어 붙여 ㄱ자·ㄷ자 방을 만든다
                int zone = merge ? zoneOf[pi] : zones++;
                Take(x, z, w, d, zone);
                if (gap == 1) { taken[b.x, b.y] = true; vest.Add(new Vector3Int(b.x, b.y, zone)); }
                if (!merge) { links.Add(a); links.Add(b); }
            }
            if (rects.Count >= rooms) break;
        }
        for (int n = 0; n < rects.Count; n++)
            for (int i = rects[n].xMin; i < rects[n].xMax; i++) for (int j = rects[n].yMin; j < rects[n].yMax; j++) kind[i, j] = zoneOf[n] + 2;
        foreach (var v in vest) kind[v.x, v.y] = v.z + 2;
        kind[cx, 0] = kind[cx, 1] = 1;
        for (int i = 0; i < links.Count; i += 2) portals.Add(EdgeKey(links[i], links[i + 1]));

        bool In(Vector2Int c) { return c.x >= 0 && c.y >= 0 && c.x < GW && c.y < GD; }
        int K(Vector2Int c) { return In(c) ? kind[c.x, c.y] : 0; }
        bool Open(Vector2Int a, Vector2Int b) { int ka = K(a), kb = K(b); return ka != 0 && kb != 0 && (ka == kb || portals.Contains(EdgeKey(a, b))); }
        bool HasPortal(Vector2Int c) { foreach (var d in Dirs) if (In(c + d) && portals.Contains(EdgeKey(c, c + d))) return true; return false; }

        // 맞닿아 있지만 이어지지 않은 방 사이에도 가끔 문을 낸다. 쫓길 때 돌아 나갈 길이 된다.
        var joined = new HashSet<int>(); var touching = new Dictionary<int, List<int>>();
        for (int x = 0; x < GW; x++) for (int z = 0; z < GD; z++) for (int d = 0; d < 2; d++)
        {
            var a = new Vector2Int(x, z); var b = a + Dirs[d]; int ka = K(a), kb = K(b);
            if (ka < 2 || kb < 2 || ka == kb) continue;
            int pair = Mathf.Min(ka, kb) * 1000 + Mathf.Max(ka, kb), edge = EdgeKey(a, b);
            if (portals.Contains(edge)) { joined.Add(pair); continue; }
            if (HasPortal(a) || HasPortal(b)) continue;
            if (!touching.TryGetValue(pair, out var list)) touching[pair] = list = new List<int>();
            list.Add(edge);
        }
        var pairs = new List<int>(touching.Keys); pairs.Sort();
        foreach (int pair in pairs)
        {
            bool roll = r.Next(100) < Data.I("dungeon.extra_door_pct"); int pick = r.Next(touching[pair].Count);
            if (roll && !joined.Contains(pair)) portals.Add(touching[pair][pick]);
        }

        // 샛길: 방 두 곳을 암반을 뚫어 잇는다. 구덩이는 여기에만 생긴다.
        void Carve(Vector2Int a, Vector2Int b)
        {
            var p = a; bool xFirst = r.Next(2) == 0;
            while (p != b)
            {
                var q = p;
                if (xFirst ? p.x != b.x : p.y == b.y) q.x += System.Math.Sign(b.x - p.x); else q.y += System.Math.Sign(b.y - p.y);
                if (kind[q.x, q.y] == 0) { kind[q.x, q.y] = 1; side[q.x, q.y] = true; }
                int kp = kind[p.x, p.y], kq = kind[q.x, q.y];
                if (kp != kq && (kp > 1 || kq > 1)) portals.Add(EdgeKey(p, q));
                p = q;
            }
        }
        Vector2Int Mid(RectInt rc) { return new Vector2Int(rc.x + rc.width / 2, rc.y + rc.height / 2); }
        for (int i = 0; rects.Count > 3 && i < 2; i++)
        {
            int a = r.Next(rects.Count), b = r.Next(rects.Count);
            if (a != b) Carve(Mid(rects[a]), Mid(rects[b]));
        }

        // 구덩이: 곧게 뻗은 샛길 칸에만 판다. 널빤지 하나만 걸쳐 있어 사람은 건너고 적은 돌아가야 한다.
        var pitCells = new List<Vector2Int>(); var pitAlongX = new Dictionary<Vector2Int, bool>();
        for (int x = 0; x < GW; x++) for (int z = 2; z < GD; z++)
        {
            var c = new Vector2Int(x, z);
            if (kind[x, z] != 1 || !side[x, z] || HasPortal(c)) continue;
            bool e = K(c + Dirs[0]) == 1, n = K(c + Dirs[1]) == 1, w = K(c + Dirs[2]) == 1, s = K(c + Dirs[3]) == 1;
            bool eo = K(c + Dirs[0]) != 0, no = K(c + Dirs[1]) != 0, wo = K(c + Dirs[2]) != 0, so = K(c + Dirs[3]) != 0;
            if (e && w && !no && !so) { pitCells.Add(c); pitAlongX[c] = true; }
            else if (n && s && !eo && !wo) { pitCells.Add(c); pitAlongX[c] = false; }
        }
        Shuffle(pitCells, r);
        int dug = 0;
        foreach (var c in pitCells)
        {
            if (dug >= pits) break;
            bool lonely = true;
            foreach (var d in Dirs) lonely &= !(In(c + d) && hole[c.x + d.x, c.y + d.y]);
            if (!lonely) continue;
            hole[c.x, c.y] = true; dug++;
        }

        // 방마다 천장 높이와 돌 종류가 다르다.
        var zoneH = new float[zones + 1]; var zoneWall = new int[zones + 1]; var zoneTint = new Color[zones + 1];
        for (int i = 0; i <= zones; i++)
        {
            zoneH[i] = 3.15f + (float)r.NextDouble() * 1.05f;
            zoneWall[i] = r.Next(2) == 0 ? TBlock : TBrick;
            float warm = (float)r.NextDouble() * 0.12f;
            zoneTint[i] = new Color(0.86f + warm, 0.84f, 0.84f - warm);
        }

        // 바닥, 천장, 벽, 문
        var rockTint = new Color(0.8f, 0.78f, 0.76f); var roofTint = new Color(0.5f, 0.48f, 0.47f); var floorTint = new Color(0.78f, 0.74f, 0.7f);
        var timber = new Color(0.33f, 0.23f, 0.14f); var beam = new Color(0.75f, 0.62f, 0.5f);
        var plain = new List<Vector2Int>();
        for (int x = 0; x < GW; x++) for (int z = 0; z < GD; z++)
        {
            if (kind[x, z] == 0) continue;
            var cell = new Vector2Int(x, z); var c = CellCenter(x, z);
            bool room = kind[x, z] > 1; int zone = room ? kind[x, z] - 2 : 0;
            float h = room ? zoneH[zone] : HallHeight;
            int wallTile = room ? zoneWall[zone] : TRock; var wallTint = room ? zoneTint[zone] : rockTint;
            if (hole[x, z]) Pit(c, pitAlongX[cell], timber);
            else
            {
                var floor = Skin(Box(dungeon, "바닥", c + Vector3.down * 0.15f, new Vector3(Cell, 0.3f, Cell), Color.gray), room ? TCobble : TRock, floorTint);
                bool laid = room ? Kit.Put(dungeon, "floor_tile_large", c + Vector3.down * 0.07f, new Vector3(Cell, 0.15f, Cell), Quaternion.Euler(0, 90 * ((x + z) % 4), 0), Kit.Fit.Stretch)
                                 : Kit.Put(dungeon, "floor_dirt_large", c + Vector3.down * 0.1f, new Vector3(Cell, 0.21f, Cell), Quaternion.Euler(0, 90 * ((x + z) % 4), 0), Kit.Fit.Stretch);
                if (laid) floor.GetComponent<Renderer>().enabled = false;
            }
            Skin(Box(dungeon, "천장", c + Vector3.up * (h + 0.15f), new Vector3(Cell, 0.3f, Cell), Color.gray), TRock, roofTint);
            for (int d = 0; d < 4; d++)
            {
                var n = cell + Dirs[d]; bool alongX = d == 1 || d == 3;
                var edge = c + new Vector3(Dirs[d].x, 0, Dirs[d].y) * (Cell / 2);
                if (K(n) == 0)
                {
                    if (x == cx && z == 0 && d == 3) continue;   // 입구
                    WallSeg(edge, alongX, Cell + Wall, wallTile, wallTint);
                    continue;
                }
                if (d >= 2) continue;   // 서로 맞닿은 면은 한 번만 짓는다
                if (!Open(cell, n)) { WallSeg(edge, alongX, Cell + Wall, wallTile, wallTint); continue; }
                if (!portals.Contains(EdgeKey(cell, n))) continue;
                float jamb = (Cell - Door.Width) / 2;
                var axis = alongX ? Vector3.right : Vector3.forward;
                var jambA = WallSeg(edge - axis * (Door.Width + jamb) / 2, alongX, jamb, wallTile, wallTint, false);
                var jambB = WallSeg(edge + axis * (Door.Width + jamb) / 2, alongX, jamb, wallTile, wallTint, false);
                var lintel = Skin(Box(dungeon, "문틀 위", edge + Vector3.up * (Door.Height + RoomHeight) / 2, alongX ? new Vector3(Door.Width, RoomHeight - Door.Height, Wall) : new Vector3(Wall, RoomHeight - Door.Height, Door.Width), Color.gray), wallTile, wallTint);
                if (Kit.Put(dungeon, "wall_doorway", edge + Vector3.up * RoomHeight / 2, new Vector3(Cell, RoomHeight, WallLook), Quaternion.Euler(0, alongX ? 0 : 90, 0), Kit.Fit.Stretch, 0, null, "_door"))
                    foreach (var piece in new[] { jambA, jambB, lintel }) piece.GetComponent<Renderer>().enabled = false;
                bool hasDoor = r.Next(100) < Data.I("dungeon.door_pct"), startOpen = r.Next(100) < Data.I("dungeon.door_open_pct");
                if (hasDoor && Doors.Count < 46) Doors.Add(Door.Create(dungeon, Doors.Count, edge, alongX ? 0 : 90, startOpen));
            }
            if (!hole[x, z] && z >= 2 && !HasPortal(cell)) plain.Add(cell);


            // 복도 버팀목: 좁고 낮은 갱도처럼 보이게 한다.
            if (!room && !hole[x, z] && r.NextDouble() < 0.6)
            {
                bool ew = K(cell + Dirs[0]) != 0 || K(cell + Dirs[2]) != 0, ns = K(cell + Dirs[1]) != 0 || K(cell + Dirs[3]) != 0;
                if (ew == ns) continue;
                var across = ew ? Vector3.forward : Vector3.right;
                float reach = Cell / 2 - Wall / 2 - 0.12f;
                Skin(Round(Box(dungeon, "버팀목", c + across * reach + Vector3.up * HallHeight / 2, new Vector3(0.22f, HallHeight, 0.22f), timber), PrimitiveType.Cylinder), TWood, beam);
                Skin(Round(Box(dungeon, "버팀목", c - across * reach + Vector3.up * HallHeight / 2, new Vector3(0.22f, HallHeight, 0.22f), timber), PrimitiveType.Cylinder), TWood, beam);
                Skin(Box(dungeon, "들보", c + Vector3.up * (HallHeight - 0.11f), ew ? new Vector3(0.2f, 0.22f, Cell - Wall) : new Vector3(Cell - Wall, 0.22f, 0.2f), timber, false), TWood, beam);
            }
        }

        // 벽을 따라 놓을 자리를 모은다. 한 칸에는 한 가지만 놓는다.
        var slots = new List<Spot>(); var slotCell = new Dictionary<Vector3, Vector2Int>(); var used = new HashSet<Vector2Int>();
        // 방마다 종류(창고, 숙소, 식당…)를 뽑는다. 종류에 따라 놓이는 가구가 달라진다. 종류와 비율은 Resources/Data/room.csv.
        var roomKinds = Data.Table("room"); var roomKind = new Data.Row[rects.Count]; var slotRoom = new Dictionary<Vector3, int>();
        for (int i = 0; i < rects.Count; i++) roomKind[i] = roomKinds[Weighted(r, roomKinds.Count, k => roomKinds[k].I("pick_weight"))];
        RoomNames.Clear(); foreach (var k in roomKind) RoomNames.Add(k.S("name_ko"));
        bool Free(Spot s) { return !used.Contains(slotCell[s.pos]); }
        void Use(Spot s) { used.Add(slotCell[s.pos]); }
        for (int i = 0; i < rects.Count; i++)
        {
            var rc = rects[i]; var mine = new List<Spot>(); float h = zoneH[zoneOf[i]];
            for (int x = rc.xMin; x < rc.xMax; x++) for (int z = rc.yMin; z < rc.yMax; z++)
            {
                var cell = new Vector2Int(x, z);
                if (HasPortal(cell)) continue;
                for (int d = 0; d < 4; d++)
                {
                    if (Open(cell, cell + Dirs[d])) continue;
                    var into = -new Vector3(Dirs[d].x, 0, Dirs[d].y);
                    var s = new Spot { pos = CellCenter(x, z) - into * (Cell / 2 - Wall / 2), yaw = Quaternion.LookRotation(into).eulerAngles.y };
                    mine.Add(s); slotCell[s.pos] = cell; slotRoom[s.pos] = i;
                }
            }
            Shuffle(mine, r);
            // 방마다 은신처 하나와 탁자 하나는 꼭 둔다.
            int put = 0;
            foreach (var s in mine)
            {
                if (put >= 2) break;
                if (!Free(s)) continue;
                if (put == 0) { if (i % 3 == 0) LeanTo(s); else if (i % 3 == 1) Wardrobe(s); else Loft(s); } else Table(s);
                Use(s); put++;
            }
            slots.AddRange(mine);

            var center = Entrance + new Vector3((rc.center.x - GW / 2 - 0.5f) * Cell, 0, rc.center.y * Cell);
            if (rc.width >= 3 && rc.height >= 3)
            {
                Centerpiece(center, h, zoneTint[zoneOf[i]], r, roomKind[i]);
                for (int x = rc.xMin; x < rc.xMax; x++) for (int z = rc.yMin; z < rc.yMax; z++)
                    if (Vector3.Distance(CellCenter(x, z), center) < 1.9f) used.Add(new Vector2Int(x, z));
                center += new Vector3(1.6f, 0, 1.6f);
            }
            PatrolPoints.Add(center);
            LootSpots.Add(center + new Vector3(-0.7f, 0.3f, -0.5f));
            // 방 바닥 여기저기에 장물 자리를 더 둔다.
            for (int n = Data.I("dungeon.extra_item_spots_per_room"); n > 0; n--)
            {
                int lx = r.Next(rc.xMin, rc.xMax), lz = r.Next(rc.yMin, rc.yMax);
                LootSpots.Add(CellCenter(lx, lz) + new Vector3((float)r.NextDouble() * 1.4f - 0.7f, 0.4f, (float)r.NextDouble() * 1.4f - 0.7f));
            }
        }
        Shuffle(slots, r);
        int next = 0;
        bool Pop(out Spot s)
        {
            for (; next < slots.Count; next++) if (Free(slots[next])) { s = slots[next++]; Use(s); return true; }
            s = default; return false;
        }
        for (int i = 0; i < chests + 2 && Pop(out var s); i++)
            ChestSpots.Add(new Spot { pos = s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(0, 0, 0.42f), yaw = s.yaw });
        for (int i = 0; i < 4 && Pop(out var s); i++)
        {
            var q = Quaternion.Euler(0, s.yaw, 0);
            Place(s, new Vector3(0, 0.06f, 0.5f), new Vector3(1.3f, 0.12f, 0.8f), new Color(0.50f, 0.44f, 0.22f), false);   // 짚자리
            Nooks.Add(new Spot { pos = s.pos + q * new Vector3(0, 0, 0.5f), yaw = s.yaw });
        }
        for (int i = 0; i < (rects.Count + 1) / 2 && Pop(out var s); i++) { int pick = r.Next(3); if (pick == 0) LeanTo(s); else if (pick == 1) Wardrobe(s); else Loft(s); }
        // 남은 벽 자리를 가구로 채운다. 탁자·침대·수레 밑과 벽걸이 천 뒤는 숨을 수 있다.
        int left = 0; for (int i = next; i < slots.Count; i++) if (Free(slots[i])) left++;
        for (int i = left * Data.I("dungeon.furniture_fill_pct") / 100; i > 0 && Pop(out var s); i--)
        {
            var kindRow = roomKind[slotRoom[s.pos]];
            switch (Weighted(r, FurnitureKeys.Length, k => kindRow.I(FurnitureKeys[k])))
            {
                case 0: Shelf(s); break; case 1: Crates(s, r); break; case 2: Barrels(s, r); break; case 3: Bones(s, r); break;
                case 4: Table(s); break; case 5: Bed(s, r); break; case 6: Cart(s); break; case 7: Curtain(s, r); break;
                case 8: Rack(s, r); break; case 9: Sacks(s, r); break; default: Rubble(s, r); break;
            }
        }
        // 방마다 켜진 벽 횃불을 0개 또는 1개 건다.
        var lit = new HashSet<Vector3>();
        for (int i = 0; i < rects.Count; i++)
        {
            if (r.Next(100) >= Data.I("dungeon.room_torch_pct")) continue;
            var walls = slots.FindAll(s => slotRoom.TryGetValue(s.pos, out int room) && room == i);
            if (walls.Count > 0) lit.Add(walls[r.Next(walls.Count)].pos);
        }
        foreach (var s in slots)
        {
            if (lit.Contains(s.pos)) Sconce(s);
            else if (r.Next(100) < Data.I("dungeon.wall_decor_pct")) WallDecor(s, r);
        }
        float perCell = Data.F("dungeon.clutter_per_cell");
        for (int x = 0; x < GW; x++) for (int z = 0; z < GD; z++)
        {
            if (kind[x, z] == 0 || hole[x, z]) continue;
            var c = CellCenter(x, z); bool room = kind[x, z] >= 2;
            int count = (int)perCell + (r.NextDouble() < perCell - (int)perCell ? 1 : 0);
            for (int n = room ? count : count / 2; n > 0; n--)
                Clutter(c + new Vector3((float)r.NextDouble() * 2.2f - 1.1f, 0, (float)r.NextDouble() * 2.2f - 1.1f), r);
            if (room && r.Next(100) < 45) Hanging(c + new Vector3((float)r.NextDouble() * 2.0f - 1.0f, 0, (float)r.NextDouble() * 2.0f - 1.0f), zoneH[kind[x, z] - 2], r);
        }
        for (int i = 0; i < chests && i < ChestSpots.Count; i++) Chests.Add(Chest.Create(dungeon, i, ChestSpots[i].pos, ChestSpots[i].yaw));

        // 방 모서리를 둥글게 휘어 막아 네모난 느낌을 줄인다. 가구가 놓인 칸은 건너뛴다.
        for (int x = 0; x < GW; x++) for (int z = 0; z < GD; z++)
        {
            var cell = new Vector2Int(x, z);
            if (kind[x, z] < 2 || used.Contains(cell)) continue;
            int zone = kind[x, z] - 2; float h = zoneH[zone]; var c = CellCenter(x, z);
            for (int d = 0; d < 4; d++)
            {
                var da = Dirs[d]; var db = Dirs[(d + 1) % 4];
                if (Open(cell, cell + da) || Open(cell, cell + db)) continue;
                var a = new Vector3(da.x, 0, da.y); var b = new Vector3(db.x, 0, db.y);
                float bend = Data.F("dungeon.corner_round_m"); int parts = 5;
                var pivot = c + (a + b) * (Cell / 2 - Wall / 2 - bend);
                for (int k = 0; k < parts; k++)
                {
                    float turn = (k + 0.5f) / parts * Mathf.PI / 2;
                    var outward = a * Mathf.Cos(turn) + b * Mathf.Sin(turn);
                    var slab = Box(dungeon, "모서리", pivot + outward * (bend + 0.13f) + Vector3.up * h / 2, new Vector3(2f * bend * Mathf.Tan(Mathf.PI / 4 / parts) + 0.1f, h, 0.3f), Color.gray);
                    slab.transform.rotation = Quaternion.LookRotation(-outward);
                    if (Kit.Has("wall")) slab.GetComponent<Renderer>().sharedMaterial = Mat(new Color(0.36f, 0.38f, 0.42f));
                    else Skin(slab, zoneWall[zone], zoneTint[zone] * 0.92f);
                }
            }
        }

        // 모험가 시체: 방 안쪽 바닥에 쓰러져 있다. 뒤지면 유품이 나온다.
        var floorCells = new List<Vector2Int>(); var spare = new List<Vector2Int>();
        for (int i = 0; i < rects.Count; i++)
            for (int x = rects[i].xMin; x < rects[i].xMax; x++) for (int z = rects[i].yMin; z < rects[i].yMax; z++)
            {
                var cell = new Vector2Int(x, z);
                if (x == cx && z == 2) continue;
                if (!used.Contains(cell) && !HasPortal(cell)) floorCells.Add(cell); else spare.Add(cell);
            }
        Shuffle(floorCells, r); Shuffle(spare, r);
        floorCells.AddRange(spare);   // 빈 칸이 모자라면 가구 옆이나 문 앞에도 쓰러져 있다
        var bodyCells = new HashSet<Vector2Int>();
        for (int i = 0; i < bodies && i < floorCells.Count; i++)
        {
            var cell = floorCells[i]; bodyCells.Add(cell);
            var at = CellCenter(cell.x, cell.y) + new Vector3((float)(r.NextDouble() - 0.5) * 0.8f, 0, (float)(r.NextDouble() - 0.5) * 0.8f);
            Chests.Add(Chest.Create(dungeon, Chests.Count, at, r.Next(360), true));
        }

        plain.RemoveAll(cell => bodyCells.Contains(cell));
        var open = plain.FindAll(cell => !used.Contains(cell));   // 가구 밑에 발판이 깔리지 않게
        if (open.Count >= mines) plain = open;
        Shuffle(plain, r);
        for (int i = 0; i < mines && i < plain.Count && i < 32; i++)
        {
            var at = CellCenter(plain[i].x, plain[i].y) + new Vector3((float)(r.NextDouble() - 0.5) * 1.2f, 0, (float)(r.NextDouble() - 0.5) * 1.2f);
            Mines.Add(Mine.Create(dungeon, i, at));
        }

        var text = new System.Text.StringBuilder();
        for (int z = GD - 1; z >= 0; z--)
        {
            for (int x = 0; x < GW; x++) text.Append(hole[x, z] ? 'o' : kind[x, z] == 0 ? '#' : kind[x, z] == 1 ? '.' : (char)('A' + kind[x, z] - 2));
            text.Append('|');
        }
        Ascii = text.ToString();

        Physics.SyncTransforms();
        BakeNavigation();
    }

    private const float WallLook = 0.5f;   // 벽 모형의 두께. 부딪히는 두께(Wall)보다 조금 두껍다

    private static GameObject WallSeg(Vector3 edge, bool alongX, float length, int tile, Color tint, bool dress = true)
    {
        var box = Skin(Box(dungeon, "벽", edge + Vector3.up * RoomHeight / 2, alongX ? new Vector3(length, RoomHeight, Wall) : new Vector3(Wall, RoomHeight, length), Color.gray), tile, tint);
        // 이웃한 벽 모형끼리 겹쳐 깜박이지 않게 한 칸 길이까지만 그린다.
        if (dress && Kit.Put(dungeon, "wall", edge + Vector3.up * RoomHeight / 2, new Vector3(Mathf.Min(length, Cell), RoomHeight, WallLook), Quaternion.Euler(0, alongX ? 0 : 90, 0), Kit.Fit.Stretch))
            box.GetComponent<Renderer>().enabled = false;
        return box;
    }

    private static void Pit(Vector3 c, bool alongX, Color timber)
    {
        var dark = new Color(0.10f, 0.10f, 0.11f); const float deep = 6f;
        Box(dungeon, "널빤지", c + Vector3.down * 0.06f, alongX ? new Vector3(Cell + 0.1f, 0.12f, 0.6f) : new Vector3(0.6f, 0.12f, Cell + 0.1f), timber);
        Box(dungeon, "구덩이 바닥", c + Vector3.down * (deep + 0.1f), new Vector3(Cell, 0.2f, Cell), dark);
        for (int d = 0; d < 4; d++)
        {
            var dir = new Vector3(Dirs[d].x, 0, Dirs[d].y); bool wallAlongX = d == 1 || d == 3;
            Box(dungeon, "구덩이 벽", c + dir * (Cell / 2 - 0.1f) + Vector3.down * (0.3f + (deep - 0.3f) / 2), wallAlongX ? new Vector3(Cell, deep - 0.3f, 0.2f) : new Vector3(0.2f, deep - 0.3f, Cell), dark);
        }
        for (int i = 0; i < 6; i++)
            Box(dungeon, "말뚝", c + new Vector3(-0.9f + (i % 3) * 0.9f, -deep + 0.45f, i < 3 ? -0.6f : 0.6f), new Vector3(0.12f, 0.9f, 0.12f), new Color(0.6f, 0.58f, 0.5f), false);
    }

    /// 벽에 붙은 자리 기준 좌표로 상자 하나를 놓는다. +Z가 방 안쪽이다.
    private static GameObject Place(Spot s, Vector3 local, Vector3 size, Color color, bool collide = true, PrimitiveType type = PrimitiveType.Cube)
    {
        var q = Quaternion.Euler(0, s.yaw, 0);
        var go = Shape(type, dungeon, "가구", s.pos + q * local, size, color, collide);
        go.transform.rotation = q;
        return go;
    }

    private static void Table(Spot s)
    {
        var wood = new Color(0.36f, 0.26f, 0.16f);
        Begin();
        Place(s, new Vector3(0, 0.80f, 0.55f), new Vector3(1.5f, 0.08f, 0.8f), wood);
        foreach (float x in new[] { -0.65f, 0.65f }) foreach (float z in new[] { 0.25f, 0.85f })
            Place(s, new Vector3(x, 0.38f, z), new Vector3(0.1f, 0.76f, 0.1f), wood, false);
        Dress(s, "table_medium", new Vector3(0, 0.42f, 0.55f), new Vector3(1.5f, 0.84f, 0.8f));
        AddHide(s, new Vector3(0, 0.38f, 0.55f), new Vector3(1.4f, 0.76f, 0.8f), new Vector3(0, 0.6f, 1.5f), 2);   // 탁자 밑에 엎드려 숨는다
        LootSpots.Add(s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(0, 1.05f, 0.55f));
    }

    /// 침대. 밑으로 기어 들어가 숨는다.
    private static void Bed(Spot s, System.Random r)
    {
        var wood = new Color(0.34f, 0.24f, 0.15f); var sheet = new Color(0.62f, 0.58f, 0.48f);
        Begin();
        Place(s, new Vector3(0, 0.80f, 0.58f), new Vector3(1.9f, 0.16f, 0.95f), wood);
        Place(s, new Vector3(0.05f, 0.92f, 0.58f), new Vector3(1.6f, 0.1f, 0.85f), r.Next(2) == 0 ? new Color(0.45f, 0.20f, 0.18f) : new Color(0.25f, 0.32f, 0.42f), false);   // 이불
        Place(s, new Vector3(-0.72f, 0.94f, 0.58f), new Vector3(0.36f, 0.12f, 0.6f), sheet, false);   // 베개
        Place(s, new Vector3(-0.97f, 0.75f, 0.58f), new Vector3(0.06f, 1.5f, 0.95f), wood, false);    // 머리판
        Dress(s, "bed_frame", new Vector3(0, 1.0f, 0.58f), new Vector3(1.9f, 0.56f, 0.95f), Kit.Fit.Stretch, 1);
        foreach (float x in new[] { -0.9f, 0.9f }) foreach (float z in new[] { 0.16f, 1.0f })
            Place(s, new Vector3(x, 0.36f, z), new Vector3(0.1f, 0.72f, 0.1f), wood, false);
        AddHide(s, new Vector3(0, 0.36f, 0.58f), new Vector3(1.8f, 0.72f, 0.9f), new Vector3(0, 0.6f, 1.6f), 2);
    }

    /// 손수레. 밑으로 기어 들어가 숨는다.
    private static void Cart(Spot s)
    {
        var wood = new Color(0.40f, 0.29f, 0.17f); var dark = new Color(0.22f, 0.16f, 0.10f);
        Place(s, new Vector3(0, 0.86f, 0.70f), new Vector3(1.7f, 0.1f, 1.0f), wood);
        foreach (float z in new[] { 0.22f, 1.18f }) Place(s, new Vector3(0, 1.06f, z), new Vector3(1.7f, 0.3f, 0.06f), wood * 0.85f, false);
        foreach (float x in new[] { -0.84f, 0.84f }) Place(s, new Vector3(x, 1.06f, 0.70f), new Vector3(0.06f, 0.3f, 1.0f), wood * 0.85f, false);
        foreach (float z in new[] { 0.12f, 1.28f })
        {
            var wheel = Place(s, new Vector3(-0.2f, 0.42f, z), new Vector3(0.84f, 0.05f, 0.84f), dark, false, PrimitiveType.Cylinder);
            wheel.transform.Rotate(90, 0, 0);
        }
        Place(s, new Vector3(0.82f, 0.40f, 0.70f), new Vector3(0.1f, 0.8f, 0.1f), dark, false);   // 받침 다리
        Place(s, new Vector3(1.25f, 0.95f, 0.70f), new Vector3(0.9f, 0.07f, 0.07f), dark, false); // 손잡이
        Place(s, new Vector3(-0.3f, 1.12f, 0.70f), new Vector3(0.6f, 0.42f, 0.5f), new Color(0.55f, 0.48f, 0.34f), false);   // 자루
        Place(s, new Vector3(0.4f, 1.06f, 0.62f), new Vector3(0.45f, 0.3f, 0.45f), wood * 1.1f, false);
        AddHide(s, new Vector3(0, 0.40f, 0.70f), new Vector3(1.6f, 0.80f, 0.9f), new Vector3(0, 0.6f, 1.7f), 2);
    }

    /// 벽걸이 천. 뒤로 들어가 서 있으면 안 보인다.
    private static void Curtain(Spot s, System.Random r)
    {
        var cloth = r.Next(2) == 0 ? new Color(0.50f, 0.20f, 0.18f) : new Color(0.24f, 0.30f, 0.44f); var q = Quaternion.Euler(0, s.yaw, 0);
        Place(s, new Vector3(0, 2.25f, 0.62f), new Vector3(2.0f, 0.07f, 0.07f), new Color(0.25f, 0.18f, 0.12f), false);
        foreach (float x in new[] { -0.95f, 0.95f }) Place(s, new Vector3(x, 2.25f, 0.38f), new Vector3(0.07f, 0.07f, 0.5f), new Color(0.25f, 0.18f, 0.12f), false);
        for (int i = 0; i < 4; i++)
            Skin(Place(s, new Vector3(-0.69f + i * 0.46f, 1.2f - (i % 2) * 0.05f, 0.62f + (i % 2) * 0.03f), new Vector3(0.44f, 2.05f + (i % 2) * 0.1f, 0.03f), cloth, false), TCloth, cloth);
        AddHide(s, new Vector3(0, 1.0f, 0.33f), new Vector3(1.8f, 2.0f, 0.55f), new Vector3(0, 1.2f, 1.3f), 0);
        noWalk.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Box, size = new Vector3(2.0f, 2.2f, 0.7f), transform = Matrix4x4.TRS(s.pos + q * new Vector3(0, 1.1f, 0.35f), q, Vector3.one), area = 1 });
    }

    /// 무기 걸이. 장식이다.
    private static void Rack(Spot s, System.Random r)
    {
        var wood = new Color(0.30f, 0.21f, 0.13f); var iron = new Color(0.45f, 0.46f, 0.50f);
        Begin();
        Place(s, new Vector3(0, 0.9f, 0.22f), new Vector3(1.6f, 1.8f, 0.2f), wood, true).GetComponent<Renderer>().enabled = false;
        foreach (float y in new[] { 0.5f, 1.5f }) Place(s, new Vector3(0, y, 0.2f), new Vector3(1.6f, 0.1f, 0.14f), wood, false);
        for (int i = 0; i < 4; i++)
        {
            if (r.Next(4) == 0) continue;
            float x = -0.6f + i * 0.4f;
            Place(s, new Vector3(x, 1.05f, 0.3f), new Vector3(0.05f, 1.9f, 0.05f), wood * 1.3f, false);
            Place(s, new Vector3(x, 2.08f, 0.3f), new Vector3(0.1f, 0.26f, 0.03f), iron, false);
        }
        Dress(s, r.Next(3) == 0 ? "sword_shield_gold" : "sword_shield", new Vector3(0, 1.45f, 0.3f), new Vector3(1.5f, 1.2f, 0.3f), Kit.Fit.Middle);
    }

    /// 자루 더미. 장식이다.
    private static void Sacks(Spot s, System.Random r)
    {
        var sack = new Color(0.52f, 0.45f, 0.30f);
        Round(Place(s, new Vector3(-0.35f, 0.3f, 0.5f), new Vector3(0.9f, 0.66f, 0.7f), sack)).transform.Rotate(0, r.Next(-15, 15), 0);
        Round(Place(s, new Vector3(0.45f, 0.26f, 0.55f), new Vector3(0.8f, 0.58f, 0.7f), sack * 0.9f)).transform.Rotate(0, r.Next(-15, 15), 0);
        Round(Place(s, new Vector3(0.0f, 0.72f, 0.48f), new Vector3(0.8f, 0.5f, 0.65f), sack * 1.08f, false)).transform.Rotate(0, r.Next(-20, 20), 8);
    }

    /// 무너진 돌무더기. 장식이다.
    private static void Rubble(Spot s, System.Random r)
    {
        var rock = new Color(0.34f, 0.33f, 0.32f);
        Begin();
        Skin(Round(Place(s, new Vector3(0, 0.25f, 0.5f), new Vector3(1.5f, 0.9f, 1.0f), rock)), TRock, Color.gray).transform.Rotate(0, r.Next(-20, 20), 0);
        for (int i = 0; i < 5; i++)
        {
            float size = 0.2f + (float)r.NextDouble() * 0.35f;
            var go = Place(s, new Vector3((float)r.NextDouble() * 1.8f - 0.9f, size * 0.4f + (i < 2 ? 0.55f : 0f), 0.3f + (float)r.NextDouble() * 1.0f), Vector3.one * size, rock * (0.8f + (float)r.NextDouble() * 0.4f), false);
            Round(go); go.transform.localScale = new Vector3(size * 1.3f, size * 0.9f, size * 1.1f);
            go.transform.Rotate(r.Next(40), r.Next(90), r.Next(40));
        }
        Dress(s, "rubble_half", new Vector3(0, 0.5f, 0.6f), new Vector3(1.8f, 1.0f, 1.2f));
    }

    /// 방 한가운데 놓는 것: 기둥, 긴 식탁(밑에 숨을 수 있다), 석상, 모닥불 자리.
    private static void Centerpiece(Vector3 center, float h, Color tint, System.Random r, Data.Row kindRow)
    {
        int pillarW = kindRow.I("center_pillar_weight"), tableW = kindRow.I("center_table_weight"), statueW = kindRow.I("center_statue_weight"), fireW = kindRow.I("center_fire_weight");
        int roll = r.Next(Mathf.Max(1, pillarW + tableW + statueW + fireW));
        var s = new Spot { pos = center, yaw = r.Next(2) * 90 };
        if (roll < pillarW)
        {
            Begin();
            Skin(Round(Box(dungeon, "기둥", center + Vector3.up * h / 2, new Vector3(0.78f, h, 0.78f), Color.gray), PrimitiveType.Cylinder), TBlock, tint);
            Skin(Round(Box(dungeon, "기둥 받침", center + Vector3.up * 0.14f, new Vector3(1.15f, 0.28f, 1.15f), Color.gray, false), PrimitiveType.Cylinder), TBlock, tint * 0.9f);
            Skin(Round(Box(dungeon, "기둥 머리", center + Vector3.up * (h - 0.14f), new Vector3(1.15f, 0.28f, 1.15f), Color.gray, false), PrimitiveType.Cylinder), TBlock, tint * 0.9f);
            Dress(s, "pillar", new Vector3(0, h / 2, 0), new Vector3(1.05f, h, 1.05f));
            return;
        }
        if (roll < pillarW + tableW)
        {
            var wood = new Color(0.36f, 0.26f, 0.16f);
            Begin();
            Place(s, new Vector3(0, 0.84f, 0), new Vector3(2.4f, 0.08f, 1.0f), wood);
            foreach (float x in new[] { -1.1f, 1.1f }) foreach (float z in new[] { -0.4f, 0.4f }) Round(Place(s, new Vector3(x, 0.40f, z), new Vector3(0.13f, 0.8f, 0.13f), wood, false), PrimitiveType.Cylinder);
            Dress(s, "table_long", new Vector3(0, 0.44f, 0), new Vector3(2.4f, 0.88f, 1.0f), Kit.Fit.Stretch, 1);
            foreach (float z in new[] { -0.85f, 0.85f })
            {
                Place(s, new Vector3(0, 0.45f, z), new Vector3(2.2f, 0.08f, 0.34f), wood * 0.9f);
                foreach (float x in new[] { -1.0f, 1.0f }) Place(s, new Vector3(x, 0.2f, z), new Vector3(0.08f, 0.4f, 0.3f), wood * 0.9f, false);
            }
            Round(Place(s, new Vector3(0.5f, 0.90f, 0.1f), new Vector3(0.34f, 0.04f, 0.34f), new Color(0.5f, 0.5f, 0.52f), false), PrimitiveType.Cylinder);    // 접시
            Round(Place(s, new Vector3(-0.6f, 0.98f, -0.15f), new Vector3(0.13f, 0.2f, 0.13f), new Color(0.45f, 0.32f, 0.2f), false), PrimitiveType.Cylinder);   // 잔
            AddHide(s, new Vector3(0, 0.40f, 0), new Vector3(2.3f, 0.80f, 0.9f), new Vector3(1.9f, 0.6f, 0), 2);
            LootSpots.Add(center + Vector3.up * 1.1f);
            var tq = Quaternion.Euler(0, s.yaw, 0);
            noWalk.Add(new NavMeshBuildSource { shape = NavMeshBuildSourceShape.Box, size = new Vector3(2.6f, 0.8f, 2.2f), transform = Matrix4x4.TRS(center + Vector3.up * 0.9f, tq, Vector3.one), area = 1 });
            return;
        }
        if (roll < pillarW + tableW + statueW)
        {
            Skin(Round(Box(dungeon, "석상 받침", center + Vector3.up * 0.3f, new Vector3(1.25f, 0.6f, 1.25f), Color.gray), PrimitiveType.Cylinder), TBlock, tint);
            var stone = new Color(0.42f, 0.43f, 0.42f);
            Round(Box(dungeon, "석상", center + Vector3.up * 1.25f, new Vector3(0.6f, 1.3f, 0.45f), stone), PrimitiveType.Capsule);
            Round(Box(dungeon, "석상 머리", center + Vector3.up * 2.1f, new Vector3(0.4f, 0.44f, 0.4f), stone, false));
            Tilt(Round(Box(dungeon, "석상 팔", center + new Vector3(0.42f, 1.55f, 0.15f), new Vector3(0.17f, 0.8f, 0.17f), stone, false), PrimitiveType.Capsule), 40, s.yaw, 0);
            return;
        }
        var ash = new Color(0.12f, 0.11f, 0.10f);
        Shape(PrimitiveType.Cylinder, dungeon, "모닥불 자리", center + Vector3.up * 0.03f, new Vector3(1.3f, 0.03f, 1.3f), ash, false);
        for (int i = 0; i < 8; i++)
        {
            var at = center + Quaternion.Euler(0, i * 45, 0) * Vector3.forward * 0.7f;
            Skin(Round(Box(dungeon, "모닥불 돌", at + Vector3.up * 0.1f, new Vector3(0.36f, 0.28f, 0.32f), Color.gray)), TRock, Color.gray).transform.Rotate(0, i * 45 + r.Next(30), 0);
        }
        for (int i = 0; i < 3; i++) Tilt(Box(dungeon, "타다 만 장작", center + Vector3.up * 0.1f, new Vector3(0.1f, 0.1f, 0.8f), new Color(0.2f, 0.13f, 0.08f), false), 0, i * 60 + r.Next(20), 8);
        Box(dungeon, "통나무 걸상", center + Quaternion.Euler(0, s.yaw + 30, 0) * Vector3.forward * 1.5f + Vector3.up * 0.2f, new Vector3(1.2f, 0.4f, 0.4f), new Color(0.33f, 0.24f, 0.15f)).transform.Rotate(0, s.yaw + 120, 0);
    }

    /// 바닥에 흩어진 잡동사니. 밟고 지나간다.
    private static void Clutter(Vector3 at, System.Random r)
    {
        int roll = r.Next(100); float turn = r.Next(360);
        if (roll < 30)
            for (int i = 0; i < 3; i++)
            {
                float size = 0.08f + (float)r.NextDouble() * 0.14f;
                Tilt(Round(Box(dungeon, "돌조각", at + new Vector3((float)r.NextDouble() * 0.6f - 0.3f, size * 0.3f, (float)r.NextDouble() * 0.6f - 0.3f), new Vector3(size * 1.4f, size * 0.9f, size * 1.1f), new Color(0.30f, 0.29f, 0.28f), false)), r.Next(40), r.Next(90), r.Next(40));
            }
        else if (roll < 48) Tilt(Box(dungeon, "뼈", at + Vector3.up * 0.04f, new Vector3(0.07f, 0.07f, 0.42f), new Color(0.78f, 0.76f, 0.66f), false), 0, turn, 0);
        else if (roll < 62) Tilt(Box(dungeon, "부러진 널", at + Vector3.up * 0.03f, new Vector3(0.18f, 0.05f, 0.5f + (float)r.NextDouble() * 0.6f), new Color(0.33f, 0.24f, 0.15f), false), 0, turn, 0);
        else if (roll < 76) Tilt(Round(Box(dungeon, "물웅덩이", at + Vector3.up * 0.012f, new Vector3(0.7f + (float)r.NextDouble() * 0.8f, 0.01f, 0.6f + (float)r.NextDouble() * 0.6f), new Color(0.06f, 0.08f, 0.10f), false), PrimitiveType.Cylinder), 0, turn, 0);
        else if (roll < 88) Tilt(Round(Box(dungeon, "이끼", at + Vector3.up * 0.014f, new Vector3(0.6f + (float)r.NextDouble() * 0.7f, 0.012f, 0.5f + (float)r.NextDouble() * 0.6f), new Color(0.16f, 0.24f, 0.13f), false), PrimitiveType.Cylinder), 0, turn, 0);
        else
            for (int i = 0; i < 3; i++)
            {
                var p = at + new Vector3((float)r.NextDouble() * 0.4f - 0.2f, 0, (float)r.NextDouble() * 0.4f - 0.2f); float tall = 0.08f + (float)r.NextDouble() * 0.12f;
                Round(Box(dungeon, "버섯 대", p + Vector3.up * tall / 2, new Vector3(0.05f, tall, 0.05f), new Color(0.80f, 0.76f, 0.66f), false), PrimitiveType.Cylinder);
                Round(Box(dungeon, "버섯 갓", p + Vector3.up * tall, new Vector3(0.17f, 0.1f, 0.17f), new Color(0.62f, 0.42f, 0.30f), false));
            }
    }

    /// 천장에 매달린 것.
    private static void Hanging(Vector3 at, float ceiling, System.Random r)
    {
        if (r.Next(2) == 0)
        {
            float len = 0.3f + (float)r.NextDouble() * 0.7f;
            Skin(Round(Box(dungeon, "종유석", at + Vector3.up * (ceiling - len / 2 + 0.1f), new Vector3(0.2f + len * 0.16f, len + 0.2f, 0.2f + len * 0.16f), Color.gray, false), PrimitiveType.Capsule), TRock, Color.gray);
            return;
        }
        float chain = 0.6f + (float)r.NextDouble() * 0.9f;
        Box(dungeon, "쇠사슬", at + Vector3.up * (ceiling - chain / 2), new Vector3(0.05f, chain, 0.05f), new Color(0.25f, 0.25f, 0.27f), false);
        if (r.Next(2) == 0) Box(dungeon, "쇠고리", at + Vector3.up * (ceiling - chain - 0.1f), new Vector3(0.24f, 0.2f, 0.06f), new Color(0.25f, 0.25f, 0.27f), false);
    }

    /// 벽에 걸린 켜진 횃불. 방을 어렴풋이 밝힌다.
    private static void Sconce(Spot s)
    {
        Begin();
        Place(s, new Vector3(0, 2.2f, 0.22f), new Vector3(0.1f, 0.1f, 0.24f), new Color(0.22f, 0.22f, 0.24f), false);
        Place(s, new Vector3(0, 2.36f, 0.32f), new Vector3(0.07f, 0.4f, 0.07f), new Color(0.20f, 0.13f, 0.08f), false);
        bool kit = Dress(s, "torch_mounted", new Vector3(0, 2.3f, 0.34f), new Vector3(0.42f, 0.78f, 0.5f), Kit.Fit.Middle);
        Flame.Create(dungeon, s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(0, kit ? 2.72f : 2.62f, kit ? 0.42f : 0.32f));
    }

    /// 벽 높은 곳에 거는 장식.
    private static void WallDecor(Spot s, System.Random r)
    {
        int roll = r.Next(3);
        if (roll == 0)
        {
            var cloth = new[] { new Color(0.42f, 0.16f, 0.14f), new Color(0.20f, 0.26f, 0.40f), new Color(0.38f, 0.33f, 0.16f) }[r.Next(3)];
            Begin();
            Skin(Place(s, new Vector3(0, 2.65f, 0.19f), new Vector3(0.7f, 0.95f, 0.03f), cloth, false), TCloth, cloth);
            Place(s, new Vector3(0, 3.15f, 0.2f), new Vector3(0.86f, 0.06f, 0.06f), new Color(0.25f, 0.18f, 0.12f), false);
            Dress(s, cloth.r > 0.4f ? "banner_patternA_red" : cloth.b > 0.35f ? "banner_shield_blue" : "banner_patternB_yellow", new Vector3(0, 2.2f, 0.24f), new Vector3(0.85f, 1.8f, 0.16f));
        }
        else if (roll == 1)
        {
            var iron = new Color(0.22f, 0.22f, 0.24f);
            Place(s, new Vector3(0, 2.75f, 0.2f), new Vector3(0.12f, 0.12f, 0.1f), iron, false);
            foreach (float x in new[] { -0.22f, 0.22f })
            {
                Place(s, new Vector3(x, 2.45f, 0.2f), new Vector3(0.04f, 0.6f, 0.04f), iron, false);
                Place(s, new Vector3(x, 2.12f, 0.2f), new Vector3(0.16f, 0.1f, 0.1f), iron, false);
            }
        }
        else
        {
            Begin();
            Place(s, new Vector3(0, 2.5f, 0.22f), new Vector3(0.1f, 0.1f, 0.24f), new Color(0.22f, 0.22f, 0.24f), false);
            Place(s, new Vector3(0, 2.68f, 0.32f), new Vector3(0.07f, 0.4f, 0.07f), new Color(0.20f, 0.13f, 0.08f), false);   // 꺼진 횃불
            Dress(s, "torch_mounted", new Vector3(0, 2.5f, 0.34f), new Vector3(0.42f, 0.78f, 0.5f), Kit.Fit.Middle);
        }
    }

    private static void Shelf(Spot s)
    {
        var wood = new Color(0.30f, 0.21f, 0.13f);
        Place(s, new Vector3(0, 0.95f, 0.38f), new Vector3(1.5f, 1.9f, 0.45f), wood, true).GetComponent<Renderer>().enabled = false;
        Begin();
        Place(s, new Vector3(0, 0.95f, 0.18f), new Vector3(1.5f, 1.9f, 0.05f), wood, false);
        foreach (float x in new[] { -0.75f, 0.75f }) Place(s, new Vector3(x, 0.95f, 0.38f), new Vector3(0.07f, 1.9f, 0.45f), wood, false);
        foreach (float y in new[] { 0.45f, 1.05f, 1.65f }) Place(s, new Vector3(0, y, 0.38f), new Vector3(1.5f, 0.06f, 0.45f), wood, false);
        Dress(s, "shelves", new Vector3(0, 0.95f, 0.38f), new Vector3(1.5f, 1.9f, 0.45f));
        LootSpots.Add(s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(0.2f, 1.22f, 0.65f));
    }

    private static void Crates(Spot s, System.Random r)
    {
        var wood = new Color(0.40f, 0.29f, 0.17f);
        Kit.Swap(Place(s, new Vector3(-0.45f, 0.45f, 0.62f), Vector3.one * 0.9f, wood), "box_large");
        Kit.Swap(Place(s, new Vector3(0.50f, 0.40f, 0.58f), Vector3.one * 0.8f, wood * 0.9f), "box_small_decorated");
        if (r.NextDouble() < 0.6) Kit.Swap(Place(s, new Vector3(-0.3f, 1.25f, 0.60f), Vector3.one * 0.7f, wood * 1.1f), "box_small");
    }

    private static void Barrels(Spot s, System.Random r)
    {
        var wood = new Color(0.38f, 0.24f, 0.14f);
        Drum(Place(s, new Vector3(-0.4f, 0.55f, 0.55f), new Vector3(0.75f, 0.55f, 0.75f), wood, true, PrimitiveType.Cylinder));
        if (r.NextDouble() < 0.7) Drum(Place(s, new Vector3(0.45f, 0.55f, 0.6f), new Vector3(0.75f, 0.55f, 0.75f), wood * 0.9f, true, PrimitiveType.Cylinder), "barrel_large_decorated");
    }

    private static void Bones(Spot s, System.Random r)
    {
        var bone = new Color(0.78f, 0.76f, 0.66f);
        for (int i = 0; i < 5; i++)
        {
            var go = Place(s, new Vector3((float)r.NextDouble() * 1.2f - 0.6f, 0.04f, 0.3f + (float)r.NextDouble() * 0.7f), new Vector3(0.07f, 0.07f, 0.4f), bone, false);
            go.transform.Rotate(0, (float)r.NextDouble() * 180f, 0);
        }
        Place(s, new Vector3(0.1f, 0.11f, 0.5f), Vector3.one * 0.22f, bone, false);   // 두개골
        LootSpots.Add(s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(-0.3f, 0.3f, 0.6f));
    }

    private static void BakeNavigation()
    {
        var size = new Vector3(GW * Cell + 10, 20, GD * Cell + 40);
        var bounds = new Bounds(Entrance + new Vector3(0, 0, GD * Cell / 2 - 10), size);
        var sources = new List<NavMeshBuildSource>();
        NavMeshBuilder.CollectSources(bounds, 1 << 0, NavMeshCollectGeometry.PhysicsColliders, 0, new List<NavMeshBuildMarkup>(), sources);
        sources.AddRange(noWalk);
        var settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = 0.3f;   // 문틀은 지나가고 구덩이 널빤지는 못 건너는 굵기
        settings.overrideVoxelSize = true; settings.voxelSize = 0.1f;
        var data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
        NavMesh.RemoveAllNavMeshData();
        NavMesh.AddNavMeshData(data);
    }
}
