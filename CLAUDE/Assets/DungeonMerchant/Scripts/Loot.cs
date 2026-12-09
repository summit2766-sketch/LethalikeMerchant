using UnityEngine;

/// 던전에 놓인 장물 하나. 호스트에서는 실제 물리로 움직이고, 참가자 화면에서는 받은 위치를 따라간다.
public sealed class Loot : MonoBehaviour
{
    public const int TwoHandSlot = 255;
    public const int Layer = 9;
    public enum St : byte { World, Held }

    public struct Def
    {
        public string name; public bool twoHanded, weapon, fragile; public float weight;
        public int maxDurability;   // 0이면 닳지 않는다. 검은 휘두른 횟수, 깨지는 물건은 상태(%)
        public int[] price;         // 하품 / 보통 / 상급 기준가
        public Vector3 size; public Color color; public string model;
    }

    /// 장물 종류. Resources/Data/item.csv에서 읽는다.
    public static readonly Def[] Defs = LoadDefs();
    public static readonly float[] FloorWeight, ChestWeight, BodyWeight;
    public static readonly int Ring = Data.IndexOf("item", "item_ring"), Plate = Data.IndexOf("item", "item_plate"), Jar = Data.IndexOf("item", "item_jar");

    static Loot()
    {
        var rows = Data.Table("item");
        FloorWeight = new float[rows.Count]; ChestWeight = new float[rows.Count]; BodyWeight = new float[rows.Count];
        for (int i = 0; i < rows.Count; i++) { FloorWeight[i] = rows[i].F("floor_weight"); ChestWeight[i] = rows[i].F("chest_weight"); BodyWeight[i] = rows[i].F("body_weight"); }
    }

    private static Def[] LoadDefs()
    {
        var rows = Data.Table("item"); var list = new Def[rows.Count];
        float scale = Data.F("item.size_mult");
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            list[i] = new Def
            {
                name = r.S("name_ko"), weight = r.F("weight_kg"), twoHanded = r.B("is_two_handed"), weapon = r.B("is_weapon"), fragile = r.B("is_fragile"),
                maxDurability = r.I("max_durability"), price = new[] { r.I("price_low_g"), r.I("price_mid_g"), r.I("price_high_g") },
                size = new Vector3(r.F("size_x_m"), r.F("size_y_m"), r.F("size_z_m")) * scale, color = r.C("color_hex"), model = r.Has("model") ? r.S("model") : "",
            };
        }
        return list;
    }

    /// 가중치에 따라 종류 하나를 뽑는다. want가 있으면 두 손 장물 여부가 맞는 것 중에서만 뽑는다.
    public static int Roll(System.Random rng, float[] weight, bool? bigOnly = null)
    {
        float total = 0f;
        for (int i = 0; i < Defs.Length; i++) if (bigOnly == null || Defs[i].twoHanded == bigOnly) total += weight[i];
        if (total <= 0f) return bigOnly == null ? 0 : Roll(rng, weight);
        double roll = rng.NextDouble() * total;
        for (int i = 0; i < Defs.Length; i++)
        {
            if (bigOnly != null && Defs[i].twoHanded != bigOnly) continue;
            roll -= weight[i];
            if (roll < 0) return i;
        }
        return 0;
    }

    public int grade, swing = 100;   // 등급과 값 흔들림. 주울 때 이미 정해져 있고 감정해야 드러난다
    /// 사람마다 가장 최근에 만진 장물 하나. 고블린은 이 표시가 붙은 것만 주워 간다. (호스트만 안다)
    public static readonly System.Collections.Generic.Dictionary<ulong, int> Recent = new System.Collections.Generic.Dictionary<ulong, int>();
    public bool handled { get { return Recent.ContainsValue(id); } set { if (value) Recent[ulong.MaxValue] = id; } }
    public Monster thief;            // 지금 이걸 들고 달아나는 고블린 (호스트만 안다)
    public bool known;               // 값을 알아보는 용병이 한 번 쥐었다. 상점에 감정된 채로 들어온다
    public int id, kind, durability, slot;
    public St state;
    public ulong holder, lastHolder;
    public Rigidbody body;
    public Vector3 netPos; public Quaternion netRot = Quaternion.identity;
    private Collider hit; private Renderer skin; private GameObject look; private float armed;

    public Def Info => Defs[kind];

    public static Loot Create(int id, int kind, Vector3 pos, int durability, int grade = 0, int swing = 100)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "장물 " + id + " " + Defs[kind].name;
        go.layer = Layer;
        go.transform.position = pos;
        go.transform.localScale = Defs[kind].size;
        var l = go.AddComponent<Loot>();
        l.id = id; l.kind = kind; l.durability = durability; l.grade = grade; l.swing = swing; l.netPos = pos; l.armed = Time.time + 1.2f;
        l.hit = go.GetComponent<Collider>();
        l.skin = go.GetComponent<Renderer>();
        l.skin.sharedMaterial = World.Mat(Defs[kind].color);
        // item.csv의 model 열에 모형 이름이 있으면 상자 대신 그 모형으로 보인다.
        l.look = Kit.Put(go.transform, Defs[kind].model, pos, Defs[kind].size, Quaternion.identity, Kit.Fit.Middle);
        if (l.look) l.skin.enabled = false;
        l.body = go.AddComponent<Rigidbody>();
        l.body.mass = Mathf.Max(0.5f, Defs[kind].weight);
        l.body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        l.body.isKinematic = !Net.IsHost;
        return l;
    }

    public void Hold(ulong who, int toSlot)
    {
        state = St.Held; holder = lastHolder = who; slot = toSlot; Recent[who] = id; thief = null;
        body.isKinematic = true; hit.enabled = false;
        Sfx.Play(Sfx.Pick, transform.position, 0.6f);
    }

    /// 고블린이 집어 든다. 사람이 든 것과 달리 바닥에 있는 것으로 치고, 위치만 고블린을 따라간다.
    public void Seize(Monster by) { thief = by; body.isKinematic = true; hit.enabled = false; Sfx.Play(Sfx.Pick, transform.position, 0.8f, 1.4f); }

    /// 최근에 만진 장물 표시를 지운다. 고블린이 숨겨 두고 나면 다시 줍지 않게 한다.
    public void Untag()
    {
        var owners = new System.Collections.Generic.List<ulong>();
        foreach (var pair in Recent) if (pair.Value == id) owners.Add(pair.Key);
        foreach (var who in owners) Recent.Remove(who);
    }

    public void Release(Vector3 pos, Vector3 velocity)
    {
        state = St.World; thief = null;
        transform.position = pos; netPos = pos;
        hit.enabled = true;
        body.isKinematic = !Net.IsHost;
        armed = Time.time + 0.15f;
        if (Net.IsHost) { body.linearVelocity = velocity; body.angularVelocity = velocity.magnitude > 3f ? Random.insideUnitSphere * 6f : Vector3.zero; }
    }

    /// 참가자 쪽에서 스냅샷을 적용한다.
    public void ApplyNet(St s, ulong who, int toSlot, Vector3 pos, Quaternion rot)
    {
        if (s == St.Held && (state != St.Held || holder != who || slot != toSlot)) Hold(who, toSlot);
        else if (s == St.World && state != St.World) { Release(pos, Vector3.zero); transform.rotation = rot; }
        netPos = pos; netRot = rot;
    }

    /// 세게 부딪히면 소리가 나고, 깨지는 물건은 값이 깎이다 박살 난다. 던져서 적을 맞히면 움찔한다.
    private void OnCollisionEnter(Collision c)
    {
        if (!Net.IsHost || state != St.World || Time.time < armed) return;
        float speed = c.relativeVelocity.magnitude;
        if (speed < 2.5f) return;
        Sfx.Play(Sfx.Thud, transform.position, Mathf.Clamp01(speed / 10f), 1.4f);
        if (speed > 5f && c.collider.gameObject.layer == Monster.Layer)
        {
            var foe = c.collider.GetComponentInParent<Monster>();
            Game.I.mercs.TryGetValue(lastHolder, out var thrower);
            if (foe) foe.Hurt(Info.weight >= 8f ? 2 : 1, thrower);
        }
        if (Info.fragile && speed > 3.5f) Game.I.DamageLoot(this, Mathf.RoundToInt((speed - 3.5f) * 14f));
    }

    private void Show(bool on)
    {
        if (!look) { skin.enabled = on; return; }
        if (look.activeSelf != on) look.SetActive(on);
    }

    private void LateUpdate()
    {
        if (state == St.Held)
        {
            Merc m = null;
            bool show = Game.I.mercs.TryGetValue(holder, out m) && (slot == TwoHandSlot || m.selected == slot);
            Show(show);
            if (show) transform.SetPositionAndRotation(m.HandPos(slot == TwoHandSlot), m.HandRot(Info.weapon));
            return;
        }
        Show(true);
        if (thief) transform.SetPositionAndRotation(thief.transform.TransformPoint(0f, thief.Info.height * 0.6f, 0.35f + Info.size.z / 2f), thief.transform.rotation);
        if (Net.IsHost) return;
        float k = 1f - Mathf.Exp(-18f * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, netPos, k), Quaternion.Slerp(transform.rotation, netRot, k));
    }
}
