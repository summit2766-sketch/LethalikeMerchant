using System.Collections.Generic;
using UnityEngine;

/// 상자로 조립한 인형 몸. 적과 동료가 함께 쓴다.
/// 얼굴과 코가 앞(+Z)에 있어 어디를 보는지 알 수 있고, 속도에 맞춰 팔다리를 허우적거린다.
public sealed class Puppet
{
    public struct Style
    {
        public float height, bulk;          // 키와 어깨 너비
        public Color skin, cloth, accent;
        public bool ears, tusks, hat, pack; // 큰 귀, 엄니, 모자, 등짐
        public int weapon;                  // 0 없음, 1 단검, 2 몽둥이
        public float nose;                  // 코 길이
        public string model, blade;         // 모형 이름(Resources/Kit/Chars), 손에 든 무기 조각 이름
        public string rig;                  // 뼈대 모형 이름(Resources/Rigs). 있으면 이것을 먼저 쓴다
        public Color tint;                  // 모형 전체에 입히는 색조. 안 정하면 원래 색
        public bool team;                   // 망토를 옷 색(cloth)으로 칠한다. 용병의 자리 색을 보이는 데 쓴다
    }

    public static readonly Style Goblin = new Style { height = 1.25f, bulk = 0.50f, skin = new Color(0.40f, 0.62f, 0.25f), cloth = new Color(0.42f, 0.30f, 0.18f), accent = new Color(0.75f, 0.75f, 0.80f), ears = true, weapon = 1, nose = 0.16f, model = "Rogue", blade = "Knife", tint = new Color(0.50f, 0.85f, 0.42f) };
    public static readonly Style Orc = new Style { height = 2.30f, bulk = 0.95f, skin = new Color(0.45f, 0.50f, 0.35f), cloth = new Color(0.35f, 0.16f, 0.14f), accent = new Color(0.33f, 0.24f, 0.15f), tusks = true, weapon = 2, nose = 0.08f, model = "Barbarian", blade = "1H_Axe", tint = new Color(0.72f, 0.92f, 0.62f) };
    public static readonly Style Human = new Style { height = 1.78f, bulk = 0.55f, skin = new Color(0.90f, 0.72f, 0.58f), cloth = new Color(0.25f, 0.40f, 0.62f), accent = new Color(0.45f, 0.30f, 0.15f), hat = true, pack = true, nose = 0.07f, model = "Knight" };

    public readonly Transform root;
    public GameObject torchProp;
    public bool Stepped;   // 이번 프레임에 발을 디뎠는가. 발소리를 낼 때 쓴다
    private readonly Transform hips, head, armL, armR, legL, legR;
    private readonly Style s;
    private float phase, lie, raise; private int lastBeat;
    private Animation anim; private string playing;
    private static readonly Dictionary<string, float> tall = new Dictionary<string, float>();   // 모형의 원래 키
    private Transform rig;   // 뼈대 모형의 뿌리. 동작은 뼈를 직접 돌려 만든다
    private readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
    private readonly Dictionary<string, Quaternion> rest = new Dictionary<string, Quaternion>();   // 팔 벌린 기준 자세에서 뼈가 향한 방향

    /// 뼈대 모형으로 몸을 만든다. 팔을 벌린 기준 자세로 들어 있어서, 뼈를 돌려 팔을 내리고 걷게 한다.
    private Transform BuildRig(Transform parent)
    {
        if (string.IsNullOrEmpty(s.rig)) return null;
        var prefab = Resources.Load<GameObject>("Rigs/" + s.rig);
        if (!prefab) return null;
        var made = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        var skin = made.GetComponentInChildren<SkinnedMeshRenderer>();
        float full = skin ? skin.bounds.max.y : 0f;
        if (full < 0.01f) { Kill(made); return null; }
        skin.sharedMaterial = Kit.Paint("Rigs/" + s.rig + "_Albedo", Color.white);
        skin.updateWhenOffscreen = true;   // 팔다리를 움직여도 화면 밖 판정이 어긋나지 않게
        foreach (var t in made.GetComponentsInChildren<Transform>()) { bones[t.name] = t; rest[t.name] = t.rotation; }
        if (s.team)
        {
            // 자리 색 완장: 누가 누구인지 알아보게 양 팔뚝에 두른다.
            foreach (var side in new[] { "Left", "Right" })
            {
                if (!bones.TryGetValue(side + "UpperArm", out var arm) || !bones.TryGetValue(side + "LowerArm", out var fore)) continue;
                var band = Part(null, Vector3.zero, new Vector3(0.05f, 0.085f, 0.085f) * full, s.cloth);
                band.transform.position = Vector3.Lerp(arm.position, fore.position, 0.55f);
                band.transform.SetParent(arm, true);
            }
        }
        var body0 = Pivot(parent, "몸", Vector3.zero);
        float k = s.height / full;
        float stocky = Mathf.Clamp(Mathf.Sqrt((s.bulk / 0.55f) / (s.height / 1.78f)), 0.8f, 1.5f);
        made.transform.SetParent(body0, false);
        made.transform.localScale = Vector3.Scale(made.transform.localScale, new Vector3(k * stocky, k, k * stocky));
        rig = made.transform;
        torchProp = Kit.Put(null, "torch", Vector3.zero, new Vector3(0.2f, 0.42f, 0.2f) * (s.height / 1.78f), Quaternion.identity, Kit.Fit.Middle);
        if (!torchProp) torchProp = new GameObject("횃불");
        if (bones.TryGetValue("LeftHand", out var hand)) { torchProp.transform.SetPositionAndRotation(hand.position, parent.rotation); torchProp.transform.SetParent(hand, true); }
        else torchProp.transform.SetParent(body0, false);
        torchProp.SetActive(false);
        return body0;
    }

    /// 뼈 하나를 몸 기준 방향으로 돌린다. turn은 몸의 오른쪽(X)·위(Y)·앞(Z) 축으로 잰 회전이다. 부모 뼈부터 차례로 불러야 한다.
    private void Turn(string name, Quaternion turn)
    {
        if (bones.TryGetValue(name, out var t)) t.rotation = rig.rotation * turn * rest[name];
    }

    private void AnimateRig(float move, float run, float sin, float stamp, float dt, bool crouch, bool windup, bool dead)
    {
        float h = s.height;
        lie = Mathf.MoveTowards(lie, dead ? 1f : 0f, dt * 3.5f);
        raise = Mathf.MoveTowards(raise, windup ? 1f : 0f, dt * (windup ? 5f : 9f));
        if (dead) move = 0f;
        root.localRotation = Quaternion.Euler(-88f * lie, 0, 0);
        root.localPosition = Vector3.up * (0.12f * lie);
        root.localScale = new Vector3(1, crouch ? 0.62f : 1f, 1);
        rig.localPosition = Vector3.up * (stamp * Mathf.Lerp(0.02f, 0.05f, run) * h * move);

        // X축으로 양수면 아래로 늘어진 팔다리가 뒤로 간다.
        float swing = sin * Mathf.Lerp(24f, 46f, run) * move, lean = Mathf.Lerp(2f, 12f, run) * move;
        Quaternion X(float deg) => Quaternion.AngleAxis(deg, Vector3.right);
        Turn("Spine", X(lean)); Turn("Chest", X(lean)); Turn("UpperChest", X(lean)); Turn("Neck", X(lean * 0.3f)); Turn("Head", Quaternion.identity);
        Turn("LeftUpperLeg", X(-swing)); Turn("LeftLowerLeg", X(-swing + Mathf.Max(0f, -swing) * 1.1f + 4f * move));
        Turn("RightUpperLeg", X(swing)); Turn("RightLowerLeg", X(swing + Mathf.Max(0f, swing) * 1.1f + 4f * move));
        Turn("LeftFoot", Quaternion.identity); Turn("RightFoot", Quaternion.identity);
        // 팔은 벌린 자세에서 옆구리로 내린 뒤, 다리와 엇갈리게 흔든다. 횃불을 든 왼팔은 앞으로 든다.
        const float hang = 76f;
        bool torch = torchProp && torchProp.activeSelf;
        float armL = torch ? -62f : swing * 0.8f, armR = Mathf.Lerp(-swing * 0.8f, -150f, raise), elbow = 10f + 22f * run * move;
        var downL = Quaternion.AngleAxis(hang, Vector3.forward); var downR = Quaternion.AngleAxis(-hang, Vector3.forward);
        Turn("LeftShoulder", Quaternion.identity); Turn("RightShoulder", Quaternion.identity);
        Turn("LeftUpperArm", X(armL) * downL); Turn("LeftLowerArm", X(armL - (torch ? 35f : elbow)) * downL); Turn("LeftHand", X(armL - (torch ? 35f : elbow)) * downL);
        Turn("RightUpperArm", X(armR) * downR); Turn("RightLowerArm", X(armR - elbow) * downR); Turn("RightHand", X(armR - elbow) * downR);
    }

    /// 모형으로 몸을 만든다. 모형이나 동작이 없으면 false를 돌려주고, 그때는 상자 몸으로 만든다.
    private Transform BuildModel(Transform parent)
    {
        if (string.IsNullOrEmpty(s.model)) return null;
        var prefab = Resources.Load<GameObject>("Kit/Chars/" + s.model);
        if (!prefab) return null;
        var made = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        var motion = made.GetComponent<Animation>();
        if (!motion || motion["Idle"] == null) { Kill(made); return null; }
        string[] bodyParts = { "_Body", "_Head", "_ArmLeft", "_ArmRight", "_LegLeft", "_LegRight", "_Cape", "_Hat", "_Helmet" };
        var paint = Kit.Paint("Kit/Chars/" + s.model.ToLower() + "_texture", s.tint.a > 0f ? s.tint : Color.white);
        float top = 0f;
        foreach (var r in made.GetComponentsInChildren<Renderer>())
        {
            bool body = false; foreach (var part in bodyParts) body |= r.name.EndsWith(part);
            if (!body && r.name != s.blade) { r.enabled = false; continue; }
            // 용병은 망토와 모자·투구를 자리 색으로 칠해 누가 누구인지 알아보게 한다.
            bool badge = s.team && (r.name.EndsWith("_Cape") || r.name.EndsWith("_Hat") || r.name.EndsWith("_Helmet"));
            r.sharedMaterial = badge ? World.Mat(s.cloth) : paint;
            if (body) top = Mathf.Max(top, r.bounds.max.y);
        }
        if (!tall.ContainsKey(s.model)) tall[s.model] = top;
        float full = tall[s.model];
        if (full < 0.01f) { Kill(made); return null; }
        var body0 = Pivot(parent, "몸", Vector3.zero);
        float k = s.height / full;
        // 키에 견주어 어깨가 넓은 종족은 옆으로 더 퍼진다.
        float stocky = Mathf.Clamp(Mathf.Sqrt((s.bulk / 0.55f) / (s.height / 1.78f)), 0.8f, 1.5f);
        made.transform.SetParent(body0, false);
        made.transform.localScale = Vector3.Scale(made.transform.localScale, new Vector3(k * stocky, k, k * stocky));
        anim = motion; anim.playAutomatically = false; anim.Stop();
        anim.Play("Idle"); anim.Sample();   // 처음부터 팔을 내린 자세로 선다
        Transform hand = null;
        foreach (var t in made.GetComponentsInChildren<Transform>()) if (t.name == "handslot.l") hand = t;
        // 횃불: 왼손에 쥔다.
        torchProp = Kit.Put(null, "torch", Vector3.zero, new Vector3(0.2f, 0.42f, 0.2f) * (s.height / 1.78f), Quaternion.identity, Kit.Fit.Middle);
        if (!torchProp) torchProp = new GameObject("횃불");
        if (hand) { torchProp.transform.SetPositionAndRotation(hand.position, hand.rotation); torchProp.transform.SetParent(hand, true); }
        else torchProp.transform.SetParent(body0, false);
        torchProp.SetActive(false);
        return body0;
    }

    private static void Kill(Object o) { if (Application.isPlaying) Object.Destroy(o); else Object.DestroyImmediate(o); }

    private static GameObject Part(Transform parent, Vector3 local, Vector3 size, Color color)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var col = go.GetComponent<Collider>();
        if (Application.isPlaying) Object.Destroy(col); else Object.DestroyImmediate(col);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = World.Mat(color);
        return go;
    }

    private static Transform Pivot(Transform parent, string name, Vector3 local)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = local;
        return t;
    }

    public Puppet(Transform parent, Style style)
    {
        s = style;
        float h = s.height, w = s.bulk, leg = 0.42f * h, body = 0.34f * h, face = 0.24f * h;
        var dark = s.cloth * 0.6f; dark.a = 1f;
        root = BuildRig(parent);
        if (root) { AnimateRig(0f, 0f, 0f, 0f, 0f, false, false, false); return; }
        root = BuildModel(parent);
        if (root) return;
        root = Pivot(parent, "몸", Vector3.zero);
        hips = Pivot(root, "허리", Vector3.up * leg);

        legL = Pivot(hips, "왼다리", new Vector3(-0.24f * w, 0, 0));
        legR = Pivot(hips, "오른다리", new Vector3(0.24f * w, 0, 0));
        foreach (var l in new[] { legL, legR })
        {
            Part(l, new Vector3(0, -leg / 2, 0), new Vector3(0.30f * w, leg, 0.32f * w), dark);
            Part(l, new Vector3(0, -leg + 0.04f * h, 0.10f * w), new Vector3(0.34f * w, 0.08f * h, 0.55f * w), s.accent * 0.7f);   // 발
        }

        Part(hips, new Vector3(0, body / 2, 0), new Vector3(w, body, 0.55f * w), s.cloth);
        Part(hips, new Vector3(0, 0.06f * h, 0), new Vector3(w * 1.04f, 0.05f * h, 0.58f * w), s.accent);   // 허리띠
        if (s.pack) Part(hips, new Vector3(0, body * 0.55f, -0.42f * w), new Vector3(0.7f * w, body * 0.6f, 0.3f * w), s.accent);

        armL = Pivot(hips, "왼팔", new Vector3(-0.62f * w, body * 0.92f, 0));
        armR = Pivot(hips, "오른팔", new Vector3(0.62f * w, body * 0.92f, 0));
        float arm = 0.36f * h;
        foreach (var a in new[] { armL, armR })
        {
            Part(a, new Vector3(0, -arm / 2, 0), new Vector3(0.22f * w, arm, 0.24f * w), s.cloth);
            Part(a, new Vector3(0, -arm, 0), new Vector3(0.26f * w, 0.07f * h, 0.28f * w), s.skin);   // 손
        }
        if (s.weapon == 1) Part(armR, new Vector3(0, -arm, 0.22f), new Vector3(0.05f, 0.05f, 0.40f), s.accent);
        if (s.weapon == 2) Part(armR, new Vector3(0, -arm, 0.45f), new Vector3(0.16f, 0.16f, 1.0f), s.accent);
        torchProp = Part(armL, new Vector3(0, -arm, 0.12f), new Vector3(0.06f, 0.06f, 0.4f), new Color(1f, 0.62f, 0.28f));
        torchProp.SetActive(false);

        head = Pivot(hips, "머리", Vector3.up * body);
        float f = face;
        Part(head, new Vector3(0, f / 2, 0), new Vector3(f * 1.1f, f, f), s.skin);
        // 얼굴은 +Z 쪽에만 있다: 흰자, 눈동자, 코.
        foreach (float x in new[] { -0.26f, 0.26f })
        {
            Part(head, new Vector3(x * f, 0.62f * f, 0.5f * f), new Vector3(0.26f * f, 0.22f * f, 0.04f), Color.white);
            Part(head, new Vector3(x * f, 0.60f * f, 0.5f * f + 0.02f), new Vector3(0.11f * f, 0.12f * f, 0.04f), Color.black);
        }
        Part(head, new Vector3(0, 0.40f * f, 0.5f * f + s.nose / 2), new Vector3(0.16f * f, 0.16f * f, s.nose), s.skin * 0.85f);
        Part(head, new Vector3(0, 0.18f * f, 0.5f * f), new Vector3(0.5f * f, 0.05f * f, 0.04f), new Color(0.2f, 0.08f, 0.08f));   // 입
        if (s.ears)
            foreach (float x in new[] { -1f, 1f })
                Part(head, new Vector3(x * 0.85f * f, 0.62f * f, -0.05f * f), new Vector3(0.6f * f, 0.22f * f, 0.06f), s.skin).transform.localRotation = Quaternion.Euler(0, 0, x * -25f);
        if (s.tusks)
            foreach (float x in new[] { -0.2f, 0.2f })
                Part(head, new Vector3(x * f, 0.26f * f, 0.5f * f + 0.03f), new Vector3(0.08f * f, 0.22f * f, 0.06f), Color.white);
        if (s.hat)
        {
            Part(head, new Vector3(0, f * 1.02f, 0), new Vector3(f * 1.7f, 0.05f * f, f * 1.7f), s.accent);
            Part(head, new Vector3(0, f * 1.20f, 0), new Vector3(f * 0.9f, 0.35f * f, f * 0.9f), s.accent);
        }
    }

    /// 매 프레임 호출한다. speed는 실제 수평 이동 속도(m/s)다.
    public void Animate(float speed, float dt, bool crouch = false, bool windup = false, bool dead = false)
    {
        float h = s.height, leg = 0.42f * h;
        float move = Mathf.Clamp01(speed / 1.2f), run = Mathf.InverseLerp(3.0f, 5.0f, speed);
        // 다리가 짧을수록 종종걸음을 친다.
        phase += dt * Mathf.PI * 2f * Mathf.Lerp(1.7f, 3.6f, run) * (1.5f / Mathf.Max(0.9f, h)) * move;
        float sin = Mathf.Sin(phase), stamp = Mathf.Abs(sin);
        int beat = Mathf.FloorToInt(phase / Mathf.PI);
        Stepped = beat != lastBeat && move > 0.3f && !dead; lastBeat = beat;
        if (rig) { AnimateRig(move, run, sin, stamp, dt, crouch, windup, dead); return; }
        if (anim)
        {
            // 모형 몸: 준비된 동작을 골라 튼다.
            string clip = dead ? "Death_A" : windup ? "1H_Melee_Attack_Chop" : speed > 3.0f ? "Running_A" : speed > 0.25f ? "Walking_A" : "Idle";
            var state = anim[clip];
            if (state != null)
            {
                if (clip != playing)
                {
                    state.wrapMode = dead || windup ? WrapMode.ClampForever : WrapMode.Loop;
                    anim.CrossFade(clip, 0.15f); playing = clip;
                }
                if (clip == "Walking_A") state.speed = Mathf.Clamp(speed / 1.6f, 0.6f, 1.8f) * (1.5f / Mathf.Max(0.9f, h));
                else if (clip == "Running_A") state.speed = Mathf.Clamp(speed / 4.5f, 0.7f, 1.5f) * (1.5f / Mathf.Max(0.9f, h));
            }
            root.localRotation = Quaternion.identity; root.localPosition = Vector3.zero;
            root.localScale = new Vector3(1, crouch ? 0.62f : 1f, 1);
            return;
        }

        lie = Mathf.MoveTowards(lie, dead ? 1f : 0f, dt * 3.5f);
        raise = Mathf.MoveTowards(raise, windup ? 1f : 0f, dt * (windup ? 5f : 9f));
        root.localRotation = Quaternion.Euler(-88f * lie, 0, 0);
        root.localPosition = Vector3.up * (0.3f * s.bulk * lie);
        root.localScale = new Vector3(1, crouch ? 0.62f : 1f, 1);
        if (dead) move = 0f;

        float swing = sin * Mathf.Lerp(26f, 58f, run) * move;
        legL.localRotation = Quaternion.Euler(swing, 0, 0);
        legR.localRotation = Quaternion.Euler(-swing, 0, 0);
        // 달릴 때는 팔이 옆으로 벌어져 허우적거린다.
        float flail = Mathf.Lerp(6f, 38f, run) * move;
        armL.localRotation = Quaternion.Euler(-swing * 1.25f - (torchProp.activeSelf ? 70f : 0f), 0, -flail * (0.6f + 0.4f * stamp));
        armR.localRotation = Quaternion.Euler(Mathf.Lerp(swing * 1.25f, -165f, raise), 0, flail * (0.6f + 0.4f * stamp));

        float breathe = Mathf.Sin(Time.time * 2.2f) * 0.008f * h;
        hips.localPosition = Vector3.up * (leg + breathe + stamp * Mathf.Lerp(0.035f, 0.10f, run) * h * move);
        hips.localRotation = Quaternion.Euler(Mathf.Lerp(3f, 17f, run) * move - 14f * raise, sin * Mathf.Lerp(4f, 9f, run) * move, sin * Mathf.Lerp(4f, 11f, run) * move);
        head.localRotation = Quaternion.Euler(Mathf.Sin(phase * 2f + 1f) * Mathf.Lerp(2f, 10f, run) * move, 0, -sin * Mathf.Lerp(3f, 9f, run) * move);
    }
}
