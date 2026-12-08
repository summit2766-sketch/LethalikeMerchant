using UnityEngine;

/// 던전에 놓인 장물 하나. 호스트에서는 실제 물리로 움직이고, 참가자 화면에서는 받은 위치를 따라간다.
public sealed class Loot : MonoBehaviour
{
    public const int TwoHandSlot = 255;
    public const int Layer = 9;
    public enum St : byte { World, Held }

    public struct Def
    {
        public string name; public bool twoHanded, weapon; public float weight;
        public int[] price;   // 하품 / 보통 / 상급 기준가
        public Vector3 size; public Color color;
    }

    public static readonly Def[] Defs =
    {
        new Def { name = "은반지",        weight = 0.5f, price = new[] { 18, 28, 42 },    size = new Vector3(0.20f, 0.10f, 0.20f), color = new Color(0.85f, 0.85f, 0.90f) },
        new Def { name = "은촛대",        weight = 2f,   price = new[] { 25, 40, 60 },    size = new Vector3(0.18f, 0.45f, 0.18f), color = new Color(0.70f, 0.72f, 0.60f) },
        new Def { name = "유품 검",       weight = 3f,   price = new[] { 24, 36, 54 },    size = new Vector3(0.09f, 0.09f, 1.00f), color = new Color(0.55f, 0.60f, 0.70f), weapon = true },
        new Def { name = "의식용 흉갑",   weight = 14f,  price = new[] { 70, 100, 150 },  size = new Vector3(0.70f, 0.80f, 0.45f), color = new Color(0.75f, 0.55f, 0.20f), twoHanded = true },
        new Def { name = "봉인된 공물궤", weight = 20f,  price = new[] { 85, 125, 190 },  size = new Vector3(0.90f, 0.60f, 0.60f), color = new Color(0.55f, 0.20f, 0.25f), twoHanded = true },
    };

    public int id, kind, durability, slot;
    public St state;
    public ulong holder;
    public Rigidbody body;
    public Vector3 netPos; public Quaternion netRot = Quaternion.identity;
    private Collider hit; private Renderer skin;

    public Def Info => Defs[kind];

    public static Loot Create(int id, int kind, Vector3 pos, int durability)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "장물 " + id + " " + Defs[kind].name;
        go.layer = Layer;
        go.transform.position = pos;
        go.transform.localScale = Defs[kind].size;
        var l = go.AddComponent<Loot>();
        l.id = id; l.kind = kind; l.durability = durability; l.netPos = pos;
        l.hit = go.GetComponent<Collider>();
        l.skin = go.GetComponent<Renderer>();
        l.skin.sharedMaterial = World.Mat(Defs[kind].color);
        l.body = go.AddComponent<Rigidbody>();
        l.body.mass = Mathf.Max(0.5f, Defs[kind].weight);
        l.body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        l.body.isKinematic = !Net.IsHost;
        return l;
    }

    public void Hold(ulong who, int toSlot)
    {
        state = St.Held; holder = who; slot = toSlot;
        body.isKinematic = true; hit.enabled = false;
    }

    public void Release(Vector3 pos, Vector3 velocity)
    {
        state = St.World;
        transform.position = pos; netPos = pos;
        hit.enabled = true;
        body.isKinematic = !Net.IsHost;
        if (Net.IsHost) { body.linearVelocity = velocity; body.angularVelocity = Vector3.zero; }
    }

    /// 참가자 쪽에서 스냅샷을 적용한다.
    public void ApplyNet(St s, ulong who, int toSlot, Vector3 pos, Quaternion rot)
    {
        if (s == St.Held && (state != St.Held || holder != who || slot != toSlot)) Hold(who, toSlot);
        else if (s == St.World && state != St.World) { Release(pos, Vector3.zero); transform.rotation = rot; }
        netPos = pos; netRot = rot;
    }

    private void LateUpdate()
    {
        if (state == St.Held)
        {
            Merc m = null;
            bool show = Game.I.mercs.TryGetValue(holder, out m) && (slot == TwoHandSlot || m.selected == slot);
            skin.enabled = show;
            if (show) transform.SetPositionAndRotation(m.HandPos(slot == TwoHandSlot), m.HandRot(Info.weapon));
            return;
        }
        skin.enabled = true;
        if (Net.IsHost) return;
        float k = 1f - Mathf.Exp(-18f * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, netPos, k), Quaternion.Slerp(transform.rotation, netRot, k));
    }
}
