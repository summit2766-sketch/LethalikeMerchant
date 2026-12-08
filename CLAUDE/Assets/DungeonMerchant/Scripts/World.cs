using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// 마을과 던전 지형. 마을과 입구 앞마당은 고정이고, 던전 안쪽은 원정마다 씨앗 숫자로 새로 짓는다.
/// 같은 씨앗이면 호스트와 참가자가 똑같은 던전을 얻는다.
public static class World
{
    public const float Cell = 2.8f, RoomHeight = 3.4f, HallHeight = 2.5f, Wall = 0.3f;
    public const int GW = 17, GD = 13;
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

    /// 방을 흩어 놓고 한 칸 폭 복도로 잇는다. 방 입구에는 문이 달리고, 샛길에는 구덩이가 생긴다.
    public static void BuildDungeon(int seed, int rooms, int chests, int mines, int pits)
    {
        if (dungeon) { dungeon.gameObject.SetActive(false); Object.Destroy(dungeon.gameObject); }
        dungeon = new GameObject("던전 " + seed).transform;
        LootSpots.Clear(); PatrolPoints.Clear(); ChestSpots.Clear(); Nooks.Clear(); Doors.Clear(); Chests.Clear(); Mines.Clear();
        BuiltSeed = seed;
        var r = new System.Random(seed);
        var kind = new int[GW, GD];        // 0 암반, 1 복도, 2 이상은 방 번호
        var side = new bool[GW, GD];       // 없어도 길이 이어지는 샛길
        var hole = new bool[GW, GD];
        var portals = new HashSet<int>();
        var rects = new List<RectInt>();
        int cx = GW / 2;

        // 방이 다 안 들어가면 배치를 처음부터 다시 굴린다. 같은 씨앗이면 늘 같은 결과다.
        for (int attempt = 0; attempt < 40 && rects.Count < rooms; attempt++)
        {
            rects.Clear();
            var rr = new System.Random(seed * 31 + attempt);
            for (int tries = 0; tries < 600 && rects.Count < rooms; tries++)
            {
                int w = rr.Next(5) == 0 ? 4 : rr.Next(2, 4), d = rr.Next(2, 4), x = rr.Next(1, GW - w), z = rr.Next(2, GD - d);
                bool free = true;
                foreach (var o in rects) free &= !(x < o.xMax + 1 && o.xMin < x + w + 1 && z < o.yMax + 1 && o.yMin < z + d + 1);
                if (free) rects.Add(new RectInt(x, z, w, d));
            }
        }
        for (int n = 0; n < rects.Count; n++)
            for (int i = rects[n].xMin; i < rects[n].xMax; i++) for (int j = rects[n].yMin; j < rects[n].yMax; j++) kind[i, j] = n + 2;
        kind[cx, 0] = kind[cx, 1] = 1;

        void Carve(Vector2Int a, Vector2Int b, bool isSide)
        {
            var p = a; bool xFirst = r.Next(2) == 0;
            while (p != b)
            {
                var q = p;
                if (xFirst ? p.x != b.x : p.y == b.y) q.x += System.Math.Sign(b.x - p.x); else q.y += System.Math.Sign(b.y - p.y);
                if (kind[q.x, q.y] == 0) { kind[q.x, q.y] = 1; side[q.x, q.y] = isSide; }
                int kp = kind[p.x, p.y], kq = kind[q.x, q.y];
                if (kp != kq && (kp > 1 || kq > 1)) portals.Add(EdgeKey(p, q));
                p = q;
            }
        }
        Vector2Int Mid(RectInt rc) { return new Vector2Int(rc.x + rc.width / 2, rc.y + rc.height / 2); }
        int Far(Vector2Int a, Vector2Int b) { return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y); }

        var gate = new Vector2Int(cx, 1);
        var order = new List<RectInt>(rects);
        order.Sort((a, b) => Far(Mid(a), gate).CompareTo(Far(Mid(b), gate)));
        var nodes = new List<Vector2Int> { gate };
        foreach (var rc in order)
        {
            var from = Mid(rc); var best = nodes[0];
            foreach (var n in nodes) if (Far(n, from) < Far(best, from)) best = n;
            Carve(from, best, false);
            nodes.Add(from);
        }
        for (int i = 0; rects.Count > 2 && i < 2 + rects.Count / 3; i++)
        {
            int a = r.Next(rects.Count), b = r.Next(rects.Count);
            if (a != b) Carve(Mid(rects[a]), Mid(rects[b]), true);
        }

        bool In(Vector2Int c) { return c.x >= 0 && c.y >= 0 && c.x < GW && c.y < GD; }
        int K(Vector2Int c) { return In(c) ? kind[c.x, c.y] : 0; }
        bool Open(Vector2Int a, Vector2Int b) { int ka = K(a), kb = K(b); return ka != 0 && kb != 0 && (ka == kb || portals.Contains(EdgeKey(a, b))); }
        bool HasPortal(Vector2Int c) { foreach (var d in Dirs) if (In(c + d) && portals.Contains(EdgeKey(c, c + d))) return true; return false; }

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

        // 바닥, 천장, 벽, 문
        var stone = new Color(0.31f, 0.30f, 0.30f); var roomStone = new Color(0.34f, 0.32f, 0.29f);
        var floorA = new Color(0.22f, 0.21f, 0.20f); var floorB = new Color(0.25f, 0.23f, 0.21f); var roof = new Color(0.16f, 0.15f, 0.15f);
        var timber = new Color(0.33f, 0.23f, 0.14f);
        var plain = new List<Vector2Int>();
        for (int x = 0; x < GW; x++) for (int z = 0; z < GD; z++)
        {
            if (kind[x, z] == 0) continue;
            var cell = new Vector2Int(x, z); var c = CellCenter(x, z);
            bool room = kind[x, z] > 1; float h = room ? RoomHeight : HallHeight;
            if (hole[x, z]) Pit(c, pitAlongX[cell], timber);
            else Box(dungeon, "바닥", c + Vector3.down * 0.15f, new Vector3(Cell, 0.3f, Cell), (x + z) % 2 == 0 ? floorA : floorB);
            Box(dungeon, "천장", c + Vector3.up * (h + 0.15f), new Vector3(Cell, 0.3f, Cell), roof);
            for (int d = 0; d < 4; d++)
            {
                var n = cell + Dirs[d]; bool alongX = d == 1 || d == 3;
                var edge = c + new Vector3(Dirs[d].x, 0, Dirs[d].y) * (Cell / 2);
                if (K(n) == 0)
                {
                    if (x == cx && z == 0 && d == 3) continue;   // 입구
                    WallSeg(edge, alongX, Cell + Wall, room ? roomStone : stone);
                    continue;
                }
                if (d >= 2) continue;   // 서로 맞닿은 면은 한 번만 짓는다
                if (!Open(cell, n)) { WallSeg(edge, alongX, Cell + Wall, roomStone); continue; }
                if (!portals.Contains(EdgeKey(cell, n))) continue;
                float jamb = (Cell - Door.Width) / 2;
                var axis = alongX ? Vector3.right : Vector3.forward;
                WallSeg(edge - axis * (Door.Width + jamb) / 2, alongX, jamb, roomStone);
                WallSeg(edge + axis * (Door.Width + jamb) / 2, alongX, jamb, roomStone);
                Box(dungeon, "문틀 위", edge + Vector3.up * (Door.Height + RoomHeight) / 2, alongX ? new Vector3(Door.Width, RoomHeight - Door.Height, Wall) : new Vector3(Wall, RoomHeight - Door.Height, Door.Width), roomStone);
                bool hasDoor = r.NextDouble() < 0.75, startOpen = r.NextDouble() < 0.25;
                if (hasDoor && Doors.Count < 32) Doors.Add(Door.Create(dungeon, Doors.Count, edge, alongX, startOpen));
            }
            if (!hole[x, z] && z >= 2 && !HasPortal(cell)) plain.Add(cell);

            // 복도 버팀목: 좁고 낮은 갱도처럼 보이게 한다.
            if (!room && !hole[x, z] && r.NextDouble() < 0.45)
            {
                bool ew = K(cell + Dirs[0]) != 0 || K(cell + Dirs[2]) != 0, ns = K(cell + Dirs[1]) != 0 || K(cell + Dirs[3]) != 0;
                if (ew == ns) continue;
                var across = ew ? Vector3.forward : Vector3.right;
                float reach = Cell / 2 - Wall / 2 - 0.12f;
                Box(dungeon, "버팀목", c + across * reach + Vector3.up * HallHeight / 2, new Vector3(0.18f, HallHeight, 0.18f), timber);
                Box(dungeon, "버팀목", c - across * reach + Vector3.up * HallHeight / 2, new Vector3(0.18f, HallHeight, 0.18f), timber);
                Box(dungeon, "들보", c + Vector3.up * (HallHeight - 0.11f), ew ? new Vector3(0.2f, 0.22f, Cell - Wall) : new Vector3(Cell - Wall, 0.22f, 0.2f), timber, false);
            }
        }

        // 방마다 벽을 따라 가구를 놓는다.
        var slots = new List<Spot>();
        for (int i = 0; i < rects.Count; i++)
        {
            var rc = rects[i]; var mine = new List<Spot>();
            for (int x = rc.xMin; x < rc.xMax; x++) for (int z = rc.yMin; z < rc.yMax; z++)
            {
                var cell = new Vector2Int(x, z);
                if (HasPortal(cell)) continue;
                for (int d = 0; d < 4; d++)
                {
                    if (Open(cell, cell + Dirs[d])) continue;
                    var into = -new Vector3(Dirs[d].x, 0, Dirs[d].y);
                    mine.Add(new Spot { pos = CellCenter(x, z) - into * (Cell / 2 - Wall / 2), yaw = Quaternion.LookRotation(into).eulerAngles.y });
                }
            }
            Shuffle(mine, r);
            if (mine.Count > 0) { Table(mine[0]); mine.RemoveAt(0); }
            slots.AddRange(mine);

            var center = Entrance + new Vector3((rc.center.x - GW / 2 - 0.5f) * Cell, 0, rc.center.y * Cell);
            if (rc.width >= 3 && rc.height >= 3)
            {
                Box(dungeon, "기둥", center + Vector3.up * RoomHeight / 2, new Vector3(0.6f, RoomHeight, 0.6f), roomStone);
                center += new Vector3(1.0f, 0, 1.0f);
            }
            PatrolPoints.Add(center);
            LootSpots.Add(center + new Vector3(-0.7f, 0.3f, -0.5f));
        }
        Shuffle(slots, r);
        int next = 0;
        for (int i = 0; i < chests + 2 && next < slots.Count; i++, next++)
        {
            var s = slots[next];
            ChestSpots.Add(new Spot { pos = s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(0, 0, 0.42f), yaw = s.yaw });
        }
        for (int i = 0; i < 5 && next < slots.Count; i++, next++)
        {
            var s = slots[next]; var q = Quaternion.Euler(0, s.yaw, 0);
            Place(s, new Vector3(0, 0.06f, 0.5f), new Vector3(1.3f, 0.12f, 0.8f), new Color(0.50f, 0.44f, 0.22f), false);   // 짚자리
            Nooks.Add(new Spot { pos = s.pos + q * new Vector3(0, 0, 0.5f), yaw = s.yaw });
        }
        for (; next < slots.Count; next++)
        {
            double roll = r.NextDouble(); var s = slots[next];
            if (roll < 0.22) Shelf(s);
            else if (roll < 0.42) Crates(s, r);
            else if (roll < 0.57) Barrels(s, r);
            else if (roll < 0.70) Bones(s, r);
        }
        for (int i = 0; i < chests && i < ChestSpots.Count; i++) Chests.Add(Chest.Create(dungeon, i, ChestSpots[i].pos, ChestSpots[i].yaw));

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

    private static void WallSeg(Vector3 edge, bool alongX, float length, Color color)
    {
        Box(dungeon, "벽", edge + Vector3.up * RoomHeight / 2, alongX ? new Vector3(length, RoomHeight, Wall) : new Vector3(Wall, RoomHeight, length), color);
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
        Place(s, new Vector3(0, 0.80f, 0.55f), new Vector3(1.5f, 0.08f, 0.8f), wood);
        foreach (float x in new[] { -0.65f, 0.65f }) foreach (float z in new[] { 0.25f, 0.85f })
            Place(s, new Vector3(x, 0.38f, z), new Vector3(0.1f, 0.76f, 0.1f), wood, false);
        Place(s, new Vector3(0, 0.38f, 0.55f), new Vector3(1.3f, 0.76f, 0.6f), wood, true).GetComponent<Renderer>().enabled = false;   // 다리 사이로 지나가지 못하게
        LootSpots.Add(s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(0, 1.05f, 0.55f));
    }

    private static void Shelf(Spot s)
    {
        var wood = new Color(0.30f, 0.21f, 0.13f);
        Place(s, new Vector3(0, 0.95f, 0.38f), new Vector3(1.5f, 1.9f, 0.45f), wood, true).GetComponent<Renderer>().enabled = false;
        Place(s, new Vector3(0, 0.95f, 0.18f), new Vector3(1.5f, 1.9f, 0.05f), wood, false);
        foreach (float x in new[] { -0.75f, 0.75f }) Place(s, new Vector3(x, 0.95f, 0.38f), new Vector3(0.07f, 1.9f, 0.45f), wood, false);
        foreach (float y in new[] { 0.45f, 1.05f, 1.65f }) Place(s, new Vector3(0, y, 0.38f), new Vector3(1.5f, 0.06f, 0.45f), wood, false);
        LootSpots.Add(s.pos + Quaternion.Euler(0, s.yaw, 0) * new Vector3(0.2f, 1.22f, 0.65f));
    }

    private static void Crates(Spot s, System.Random r)
    {
        var wood = new Color(0.40f, 0.29f, 0.17f);
        Place(s, new Vector3(-0.45f, 0.45f, 0.62f), Vector3.one * 0.9f, wood);
        Place(s, new Vector3(0.50f, 0.40f, 0.58f), Vector3.one * 0.8f, wood * 0.9f);
        if (r.NextDouble() < 0.6) Place(s, new Vector3(-0.3f, 1.25f, 0.60f), Vector3.one * 0.7f, wood * 1.1f);
    }

    private static void Barrels(Spot s, System.Random r)
    {
        var wood = new Color(0.38f, 0.24f, 0.14f);
        Place(s, new Vector3(-0.4f, 0.55f, 0.55f), new Vector3(0.75f, 0.55f, 0.75f), wood, true, PrimitiveType.Cylinder);
        if (r.NextDouble() < 0.7) Place(s, new Vector3(0.45f, 0.55f, 0.6f), new Vector3(0.75f, 0.55f, 0.75f), wood * 0.9f, true, PrimitiveType.Cylinder);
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
        var settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = 0.3f;   // 문틀은 지나가고 구덩이 널빤지는 못 건너는 굵기
        settings.overrideVoxelSize = true; settings.voxelSize = 0.1f;
        var data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
        NavMesh.RemoveAllNavMeshData();
        NavMesh.AddNavMeshData(data);
    }
}
