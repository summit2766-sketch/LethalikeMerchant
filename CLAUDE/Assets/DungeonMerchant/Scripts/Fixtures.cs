using UnityEngine;

/// 여닫는 문. 닫으면 시야와 길을 막고, 쫓아오던 적은 문을 두드려 부수느라 시간을 쓴다.
public sealed class Door : MonoBehaviour
{
    public const int Layer = 11;   // 길 찾기에는 없는 것으로 치고, 몸과 시야는 막는다
    public const float Width = 1.3f, Height = 2.2f;
    public int id; public bool open, closet; public int side = 1;
    public Vector3 Center;
    private Transform hinge; private float swing; private bool shown;

    /// closet이면 옷장 문이다. 늘 바깥으로 열리고, 적이 길을 막는 문으로 치지 않는다.
    public static Door Create(Transform parent, int id, Vector3 center, float yaw, bool startOpen, bool closet = false)
    {
        var root = new GameObject("문 " + id);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(center, Quaternion.Euler(0, yaw, 0));
        var d = root.AddComponent<Door>();
        d.id = id; d.Center = center; d.open = d.shown = startOpen; d.swing = startOpen ? 1f : 0f; d.closet = closet;
        if (closet) d.side = -1;
        d.hinge = new GameObject("경첩").transform;
        d.hinge.SetParent(root.transform, false);
        d.hinge.localPosition = new Vector3(-Width / 2, 0, 0);
        d.hinge.gameObject.AddComponent<Rigidbody>().isKinematic = true;
        var wood = new Color(0.36f, 0.25f, 0.15f);
        var panel = World.Box(d.hinge, "문짝", Vector3.zero, new Vector3(Width - 0.04f, Height, 0.1f), wood);
        panel.transform.localPosition = new Vector3(Width / 2, Height / 2, 0);
        panel.transform.localRotation = Quaternion.identity;
        panel.layer = Layer;
        foreach (float y in new[] { 0.5f, 1.7f })
        {
            var band = World.Box(d.hinge, "철띠", Vector3.zero, new Vector3(Width - 0.02f, 0.1f, 0.13f), new Color(0.2f, 0.2f, 0.22f), false);
            band.transform.localPosition = new Vector3(Width / 2, y, 0); band.transform.localRotation = Quaternion.identity;
        }
        var knob = World.Box(d.hinge, "손잡이", Vector3.zero, new Vector3(0.08f, 0.08f, 0.22f), new Color(0.7f, 0.6f, 0.3f), false);
        knob.transform.localPosition = new Vector3(Width - 0.18f, 1.05f, 0); knob.transform.localRotation = Quaternion.identity;
        // 방문은 모형 문짝으로 보인다. 옷장 문은 상자 그대로다.
        var leaf = closet ? null : Kit.Put(d.hinge, "wall_doorway", panel.transform.position, new Vector3(Width - 0.04f, Height, 0.16f), panel.transform.rotation, Kit.Fit.Stretch, 0, null, null, "_door");
        if (leaf) foreach (var piece in d.hinge.GetComponentsInChildren<Renderer>()) if (!piece.transform.IsChildOf(leaf.transform)) piece.enabled = false;
        var use = panel.AddComponent<Interactable>();
        use.kind = Interactable.DoorKind; use.id = id; use.prompt = closet ? "E  옷장 문 여닫기" : "E  문 여닫기";
        d.Pose();
        return d;
    }

    /// 호스트가 부른다. from 쪽에서 밀어 반대편으로 열린다.
    public void Set(bool value, Vector3 from)
    {
        if (value && !open) side = closet ? -1 : Vector3.Dot(transform.forward, from - Center) >= 0f ? 1 : -1;
        open = value;
    }

    private void Pose() { hinge.localRotation = Quaternion.Euler(0, 100f * swing * side, 0); }

    private void Update()
    {
        if (shown != open) { shown = open; Sfx.Play(Sfx.DoorCreak, Center + Vector3.up, 0.9f); }
        float target = open ? 1f : 0f;
        if (Mathf.Approximately(swing, target)) return;
        swing = Mathf.MoveTowards(swing, target, Time.deltaTime / 0.2f);
        Pose();
    }

    /// pos에서 fwd로 가려는 적을 막고 있는 닫힌 문.
    public static Door Blocking(Vector3 pos, Vector3 fwd)
    {
        foreach (var d in World.Doors)
        {
            if (d.open || d.closet) continue;
            var to = d.Center - pos; to.y = 0f;
            if (to.sqrMagnitude < 1.3f * 1.3f && Vector3.Dot(fwd, to.normalized) > 0.5f) return d;
        }
        return null;
    }
}

/// 보물상자. 열면 안의 물건이 튀어나온다. 미믹도 똑같은 모형을 쓴다.
public sealed class Chest : MonoBehaviour
{
    public int id; public bool opened, body;
    private Transform lid; private float t; private bool shown;

    public struct Model { public GameObject root, body; public Transform lid; }

    public static Model Build(Transform parent, Vector3 pos, float yaw, bool teeth)
    {
        var m = new Model { root = new GameObject("상자") };
        m.root.transform.SetParent(parent, false);
        m.root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
        var wood = new Color(0.33f, 0.22f, 0.12f); var gold = new Color(0.75f, 0.60f, 0.22f);
        m.body = Local(m.root.transform, new Vector3(0, 0.225f, 0), new Vector3(0.9f, 0.45f, 0.6f), wood, true);
        var clasp = Local(m.root.transform, new Vector3(0, 0.25f, 0.305f), new Vector3(0.16f, 0.2f, 0.03f), gold, false);
        m.lid = new GameObject("뚜껑").transform;
        m.lid.SetParent(m.root.transform, false);
        m.lid.localPosition = new Vector3(0, 0.45f, -0.3f);
        var lidA = Local(m.lid, new Vector3(0, 0.08f, 0.3f), new Vector3(0.94f, 0.16f, 0.64f), wood * 1.25f, false);
        var lidB = Local(m.lid, new Vector3(0, 0.08f, 0.3f), new Vector3(0.12f, 0.18f, 0.66f), gold, false);
        // 모형이 있으면 겉모습을 바꾼다. 뚜껑 조각이 따로 있으면 뚜껑 축에 달아 같이 열리게 한다.
        var look = Kit.Put(m.root.transform, "chest", m.root.transform.TransformPoint(0, 0.225f, 0), new Vector3(0.9f, 0.45f, 0.6f), m.root.transform.rotation, Kit.Fit.Stretch, 0, "lid");
        if (look)
        {
            m.body.GetComponent<Renderer>().enabled = false; clasp.GetComponent<Renderer>().enabled = false;
            foreach (var part in look.GetComponentsInChildren<Renderer>())
            {
                if (!part.name.Contains("lid")) continue;
                part.transform.SetParent(m.lid, true);
                lidA.GetComponent<Renderer>().enabled = false; lidB.GetComponent<Renderer>().enabled = false;
            }
        }
        if (teeth)
        {
            for (int i = 0; i < 6; i++) Local(m.lid, new Vector3(-0.36f + i * 0.145f, -0.04f, 0.58f), new Vector3(0.07f, 0.09f, 0.05f), Color.white, false);
            Local(m.root.transform, new Vector3(0, 0.44f, 0.1f), new Vector3(0.5f, 0.04f, 0.4f), new Color(0.7f, 0.15f, 0.2f), false);   // 혀
        }
        return m;
    }

    private static GameObject Local(Transform parent, Vector3 local, Vector3 size, Color color, bool collide)
    {
        var go = World.Box(parent, "조각", Vector3.zero, size, color, collide);
        go.transform.localPosition = local; go.transform.localRotation = Quaternion.identity;
        return go;
    }

    /// 쓰러진 모험가. 뒤지면 지니고 있던 것이 나온다.
    public static Model BuildBody(Transform parent, Vector3 pos, float yaw)
    {
        var m = new Model { root = new GameObject("모험가 시체") };
        m.root.transform.SetParent(parent, false);
        m.root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
        var cloth = new Color(0.36f, 0.30f, 0.22f); var pale = new Color(0.62f, 0.60f, 0.52f); var dark = new Color(0.20f, 0.18f, 0.17f);
        var iron = new Color(0.42f, 0.43f, 0.46f); var leather = new Color(0.45f, 0.30f, 0.16f);
        m.body = Local(m.root.transform, new Vector3(0, 0.13f, 0), new Vector3(0.52f, 0.26f, 0.78f), cloth, true);
        Local(m.root.transform, new Vector3(0.04f, 0.13f, 0.54f), new Vector3(0.26f, 0.24f, 0.26f), pale, false);
        Local(m.root.transform, new Vector3(0.04f, 0.20f, 0.58f), new Vector3(0.31f, 0.15f, 0.30f), iron, false);
        Local(m.root.transform, new Vector3(-0.14f, 0.09f, -0.76f), new Vector3(0.2f, 0.18f, 0.8f), dark, false);
        Local(m.root.transform, new Vector3(0.20f, 0.09f, -0.66f), new Vector3(0.2f, 0.18f, 0.7f), dark, false).transform.localRotation = Quaternion.Euler(0, 24, 0);
        Local(m.root.transform, new Vector3(0.50f, 0.07f, 0.22f), new Vector3(0.62f, 0.14f, 0.16f), cloth, false).transform.localRotation = Quaternion.Euler(0, -28, 0);
        Local(m.root.transform, new Vector3(0.95f, 0.03f, 0.40f), new Vector3(0.06f, 0.04f, 0.75f), iron, false).transform.localRotation = Quaternion.Euler(0, 40, 0);   // 부러진 검
        m.lid = new GameObject("배낭").transform;
        m.lid.SetParent(m.root.transform, false);
        m.lid.localPosition = new Vector3(-0.30f, 0, 0.05f);
        Local(m.lid, new Vector3(-0.20f, 0.18f, 0), new Vector3(0.4f, 0.36f, 0.5f), leather, false);
        Local(m.lid, new Vector3(-0.20f, 0.37f, 0), new Vector3(0.42f, 0.05f, 0.3f), leather * 0.7f, false);
        return m;
    }

    public static Chest Create(Transform parent, int id, Vector3 pos, float yaw, bool body = false)
    {
        var m = body ? BuildBody(parent, pos, yaw) : Build(parent, pos, yaw, false);
        var c = m.root.AddComponent<Chest>();
        c.id = id; c.lid = m.lid; c.body = body;
        var use = m.body.AddComponent<Interactable>();
        use.kind = Interactable.ChestKind; use.id = id; use.prompt = body ? "E  시체 뒤지기" : "E  상자 열기";
        return c;
    }

    private void Update()
    {
        if (shown != opened)
        {
            shown = opened;
            if (body) Sfx.Play(Sfx.Thud, transform.position, 0.7f, 1.4f); else Sfx.Play(Sfx.DoorCreak, transform.position, 0.7f, 1.5f);
            var use = GetComponentInChildren<Interactable>();
            if (use) use.kind = -1;
        }
        t = Mathf.MoveTowards(t, opened ? 1f : 0f, Time.deltaTime * 4f);
        lid.localRotation = body ? Quaternion.Euler(0, 0, 75f * t) : Quaternion.Euler(-105f * t, 0, 0);   // 배낭은 옆으로 쏟아진다
    }
}

/// 발판 함정. 겉모습은 모두 같은 돌 발판이라 밟기 전에는 무엇이 나올지 모른다. 적도 밟는다.
/// 낙석: 천장에서 돌무더기가 쏟아진다. 통나무: 옆에서 통나무가 휘둘러져 멀리 날아간다. 종: 큰 종이 울려 굴 안의 적이 몰려온다.
public sealed class Mine : MonoBehaviour
{
    public static readonly float Trigger = Data.F("trap.trigger_m"), Fuse = Data.F("trap.fuse_sec"), Radius = Data.F("trap.radius_m");
    public const int Rock = 0, Log = 1, Bell = 2;
    public int id, type; public byte state;   // 0 대기, 1 눌림, 2 작동함
    private float fuse, rearm, swing = -1f; private byte shown; private Transform plate, log; private Vector3 rest, dir;

    public static Mine Create(Transform parent, int id, Vector3 pos)
    {
        var go = new GameObject("낙석 함정 " + id);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        var m = go.AddComponent<Mine>();
        m.id = id; m.type = id % 3;
        m.dir = Quaternion.Euler(0, id * 97f + 30f, 0) * Vector3.forward;   // 통나무가 날아오는 방향
        // 둘레보다 살짝 솟은 발판. 횃불을 비춰야 겨우 눈에 띈다.
        var slab = World.Box(go.transform, "발판", pos + Vector3.up * 0.02f, new Vector3(0.95f, 0.05f, 0.95f), Color.gray, false);
        World.Skin(slab, World.TBlock, new Color(0.62f, 0.58f, 0.55f));
        m.plate = slab.transform; m.rest = slab.transform.localPosition;
        return m;
    }

    private void Update()
    {
        var g = Game.I; var pos = transform.position;
        if (Net.IsHost && g.phase == Phase.Dungeon)
        {
            if (state == 0)
            {
                bool stepped = false;
                foreach (var m in g.mercs.Values) stepped |= m.alive && Flat(m.transform.position, pos) < Trigger && Mathf.Abs(m.transform.position.y - pos.y) < 1f;
                foreach (var f in g.monsters.Values) stepped |= f.IsAwake && Flat(f.transform.position, pos) < Trigger;
                if (stepped) { state = 1; fuse = type == Rock ? Fuse : type == Log ? 0.25f : 0.05f; }
            }
            else if (state == 1)
            {
                fuse -= Time.deltaTime;
                if (fuse <= 0f)
                {
                    state = 2; rearm = 5f;
                    if (type == Rock) g.Rockfall(pos); else if (type == Log) g.LogSwing(pos, dir); else g.Bell(pos);
                }
            }
            else if (type != Rock)
            {
                // 통나무와 종은 잠시 뒤 다시 걸린다. 같은 데서 또 당할 수 있다.
                rearm -= Time.deltaTime;
                if (rearm <= 0f) state = 0;
            }
        }
        if (shown != state)
        {
            if (state == 1) Sfx.Play(Sfx.Click, pos, 1f);
            if (state == 2 && type == Rock)
            {
                Sfx.Play(Sfx.Boom, pos, 1f, 0.75f, 40f);
                Rubble(pos);
                if (g.local) g.local.Shake(Mathf.Clamp01(1.1f - Vector3.Distance(g.local.transform.position, pos) / 10f));
            }
            if (state == 2 && type == Log)
            {
                Sfx.Play(Sfx.Whoosh, pos, 1f, 0.6f, 20f); Sfx.Play(Sfx.Thud, pos, 1f, 0.7f, 24f);
                if (!log)
                {
                    var wood = new Color(0.8f, 0.66f, 0.5f);
                    log = World.Skin(World.Box(transform, "통나무", pos, new Vector3(0.42f, 0.42f, 2.4f), wood, false), World.TWood, wood).transform;
                    log.rotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, dir));
                }
                swing = 0f;
            }
            if (state == 2 && type == Bell)
            {
                Sfx.Play(Sfx.Bell, pos + Vector3.up * 2f, 1f, 1f, 70f);
                if (g.local) g.local.Shake(Mathf.Clamp01(0.5f - Vector3.Distance(g.local.transform.position, pos) / 16f));
            }
            shown = state;
        }
        plate.localPosition = Vector3.MoveTowards(plate.localPosition, rest + (state == 0 ? Vector3.zero : Vector3.down * 0.045f), Time.deltaTime * 0.6f);
        if (log)
        {
            if (swing >= 0f) swing += Time.deltaTime;
            log.gameObject.SetActive(swing >= 0f && swing < 1.2f);
            log.position = pos + Vector3.up * 0.95f + dir * Mathf.Lerp(-2.4f, 2.4f, Mathf.Clamp01(swing / 0.28f));
        }
    }

    /// 눈에 보이는 돌덩이. 피해는 호스트가 따로 계산한다.
    private void Rubble(Vector3 pos)
    {
        float top = 2.3f;
        if (Physics.Raycast(pos + Vector3.up * 0.5f, Vector3.up, out var hit, 6f, World.SolidMask, QueryTriggerInteraction.Ignore)) top = hit.distance + 0.2f;
        for (int i = 0; i < 14; i++)
        {
            var spread = Random.insideUnitCircle * (Radius * 0.6f);
            float size = Random.Range(0.22f, 0.5f);
            var rock = World.Box(transform, "돌덩이", pos + new Vector3(spread.x, top - Random.Range(0f, 0.5f), spread.y), new Vector3(size, size * Random.Range(0.6f, 1f), size * Random.Range(0.7f, 1.2f)), Color.gray);
            rock.transform.rotation = Random.rotation;
            World.Skin(rock, World.TRock, new Color(0.7f, 0.68f, 0.66f));
            rock.layer = 12;   // 시야와 조준은 막지 않는다
            var body = rock.AddComponent<Rigidbody>();
            body.mass = 30f; body.linearVelocity = Vector3.down * Random.Range(2f, 6f); body.angularVelocity = Random.insideUnitSphere * 4f;
        }
    }

    private static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
}
