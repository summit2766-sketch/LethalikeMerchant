using Unity.Netcode;
using UnityEngine;

/// 플레이어가 조종하는 몸. 마을에서는 상인, 던전에서는 고용한 용병이다.
/// 자기 몸의 이동은 각자 계산하고, 체력과 소지품은 호스트가 정한다.
public sealed class Merc : MonoBehaviour
{
    public const int Layer = 8, Slots = 4;
    public const float WalkSpeed = 3.2f, SprintSpeed = 5.2f, CrouchSpeed = 1.6f, StandHeight = 1.8f, CrouchHeight = 1.1f;
    public const float Reach = 2.6f, AdaptSeconds = 2.7f;

    public ulong id; public bool isLocal;
    // 호스트가 정하는 값
    public int hp = 10, maxHp = 10; public bool alive = true;
    public readonly int[] slots = { -1, -1, -1, -1 };   // 0번은 횃불 자리라 쓰지 않는다
    public int twoHanded = -1;
    // 각자 정하는 값
    public int selected; public bool crouch, torchLit; public byte noise;
    public float yaw, pitch, stamina = 1f, swing, hurtFlash;
    public Vector3 netPos;

    public Camera cam;
    public Loot aimLoot; public Interactable aimThing;
    private CharacterController cc; private Light torch, nightEye; private GameObject torchProp; private Puppet puppet;
    private float bobPhase, bobAmount, pace, landDip, torchSeed; private bool wasGrounded = true; private Vector3 handBob;
    private float fall, sinceSprint, adapt; private bool exhausted; private Vector3 lastPos;

    public Vector3 Chest => transform.position + Vector3.up * (crouch ? 0.7f : 1.3f);

    public static Merc Create(ulong id, bool local, Vector3 pos)
    {
        var go = new GameObject(local ? "나" : "동료 " + id);
        go.layer = Layer;
        go.transform.position = pos;
        var m = go.AddComponent<Merc>();
        m.id = id; m.isLocal = local; m.netPos = pos; m.lastPos = pos; m.torchSeed = Random.value * 100f;
        var flame = new Color(1f, 0.62f, 0.28f);
        if (local)
        {
            m.cc = go.AddComponent<CharacterController>();
            m.cc.height = StandHeight; m.cc.radius = 0.35f; m.cc.center = Vector3.up * StandHeight / 2; m.cc.stepOffset = 0.35f; m.cc.slopeLimit = 50f;
            var eye = new GameObject("눈");
            eye.transform.SetParent(go.transform, false);
            eye.transform.localPosition = Vector3.up * (StandHeight - 0.18f);
            m.cam = eye.AddComponent<Camera>();
            m.cam.nearClipPlane = 0.05f; m.cam.farClipPlane = 200f; m.cam.fieldOfView = 70f; m.cam.clearFlags = CameraClearFlags.SolidColor;
            eye.AddComponent<AudioListener>();
            m.torch = NewLight(eye.transform, new Vector3(-0.2f, 0f, 0.1f), flame, 15f, 1.7f, true);
            m.torchProp = World.Box(eye.transform, "횃불", eye.transform.TransformPoint(-0.32f, -0.22f, 0.5f), new Vector3(0.06f, 0.3f, 0.06f), flame, false);
            // 횃불을 넣었을 때 가까운 윤곽만 겨우 보이게 하는 약한 빛. 멀수록 어둡다.
            m.nightEye = NewLight(eye.transform, Vector3.zero, new Color(0.55f, 0.65f, 0.85f), 8f, 0f, false);
        }
        else
        {
            m.puppet = new Puppet(go.transform, Puppet.Human);
            m.torch = NewLight(go.transform, new Vector3(-0.4f, 1.5f, 0.5f), flame, 15f, 1.7f, true);
        }
        return m;
    }

    private static Light NewLight(Transform parent, Vector3 local, Color color, float range, float intensity, bool shadows)
    {
        var go = new GameObject("빛");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point; l.color = color; l.range = range; l.intensity = intensity;
        l.shadows = shadows ? LightShadows.Soft : LightShadows.None; l.shadowBias = 0.03f; l.shadowNearPlane = 0.1f;
        l.enabled = false;
        return l;
    }

    public void Teleport(Vector3 pos)
    {
        if (cc) cc.enabled = false;
        transform.position = pos; netPos = pos; lastPos = pos; fall = 0f;
        if (cc) cc.enabled = true;
        stamina = 1f; exhausted = false; selected = 0;
    }

    /// 호스트가 정한 값을 반영한다. 호스트 자신과 참가자 모두 같은 길로 들어온다.
    public void SetAuthoritative(int newHp, int newMax, bool newAlive, int s1, int s2, int s3, int two)
    {
        if (isLocal && newHp < hp && newAlive) hurtFlash = 0.6f;
        if (isLocal && !alive && newAlive && cam) { cam.transform.localPosition = Vector3.up * (StandHeight - 0.18f); pitch = 0f; }
        hp = newHp; maxHp = newMax; alive = newAlive;
        int[] next = { -1, s1, s2, s3 };
        for (int i = 1; i < Slots; i++)
        {
            if (isLocal && next[i] >= 0 && slots[i] != next[i]) selected = i;   // 방금 주운 것을 손에 든다
            slots[i] = next[i];
        }
        twoHanded = two;
    }

    public float CarriedWeight()
    {
        float w = 0f;
        for (int i = 1; i < Slots; i++) if (Game.I.loot.TryGetValue(slots[i], out var l)) w += l.Info.weight;
        if (Game.I.loot.TryGetValue(twoHanded, out var big)) w += big.Info.weight;
        return w;
    }

    public Vector3 HandPos(bool both)
    {
        if (isLocal && alive) return cam.transform.TransformPoint((both ? new Vector3(0f, -0.45f, 0.8f) : new Vector3(0.32f, -0.28f, 0.6f)) + handBob * (both ? 1.6f : 1f));
        return transform.TransformPoint(both ? new Vector3(0f, 1.05f, 0.6f) : new Vector3(0.3f, 1.15f, 0.45f));
    }

    public Quaternion HandRot(bool weapon)
    {
        var basis = isLocal && alive ? cam.transform.rotation : transform.rotation;
        if (!weapon) return basis;
        float t = Mathf.Clamp01(swing / 0.45f);
        return basis * Quaternion.Euler(-20f + 70f * Mathf.Sin(t * Mathf.PI), -25f * t, 0f);
    }

    private void Update()
    {
        if (swing > 0f) swing -= Time.deltaTime;
        if (hurtFlash > 0f) hurtFlash -= Time.deltaTime;
        if (!isLocal)
        {
            float k = 1f - Mathf.Exp(-14f * Time.deltaTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, netPos, k), Quaternion.Euler(0, yaw, 0));
            var step = transform.position - lastPos; step.y = 0f; lastPos = transform.position;
            if (Time.deltaTime > 0f) pace = Mathf.Lerp(pace, step.magnitude / Time.deltaTime, 1f - Mathf.Exp(-10f * Time.deltaTime));
            puppet.torchProp.SetActive(alive && torchLit);
            puppet.Animate(pace, Time.deltaTime, crouch, false, !alive);
            torch.enabled = alive && torchLit;
            torch.intensity = Flicker();
            return;
        }

        bool dungeon = Game.I.InDungeon;
        bool control = alive && Hud.Panel < 0 && Cursor.lockState == CursorLockMode.Locked;
        if (alive) { Look(control); Move(control, dungeon); }
        else Spectate();

        torchLit = alive && dungeon && selected == 0 && twoHanded < 0;
        Aim(control);
        if (control) Act();
        Lighting(dungeon);
    }

    private void Look(bool control)
    {
        if (control)
        {
            yaw += Input.GetAxisRaw("Mouse X") * 2.2f;
            pitch = Mathf.Clamp(pitch - Input.GetAxisRaw("Mouse Y") * 2.2f, -85f, 85f);
        }
        transform.rotation = Quaternion.Euler(0, yaw, 0);
        cam.transform.localRotation = Quaternion.Euler(pitch, 0, 0);
    }

    private float Flicker() { return 1.7f * (0.82f + 0.36f * Mathf.PerlinNoise(Time.time * 7f, torchSeed)); }

    /// 걸으면 화면이 위아래로 출렁이고, 뛰면 빠르고 크게 흔들리며 좌우로 기우뚱거린다. 손에 든 것도 따로 덜렁거린다.
    private void Bob(float speed, bool grounded)
    {
        float dt = Time.deltaTime;
        float run = Mathf.InverseLerp(WalkSpeed, SprintSpeed, speed);
        float target = grounded ? Mathf.Clamp01(speed / 1.5f) : 0f;
        bobAmount = Mathf.MoveTowards(bobAmount, target, dt * 6f);
        bobPhase += dt * Mathf.PI * 2f * Mathf.Lerp(1.8f, 3.5f, run) * Mathf.Clamp01(speed / 1.5f);
        if (grounded && !wasGrounded && fall < -3.5f) landDip = Mathf.Clamp(-fall * 0.03f, 0.05f, 0.22f);   // 착지할 때 푹 꺼진다
        wasGrounded = grounded;
        landDip = Mathf.MoveTowards(landDip, 0f, dt * 0.9f);

        float sin = Mathf.Sin(bobPhase), stamp = Mathf.Abs(sin);
        float up = (stamp - 0.5f) * Mathf.Lerp(0.07f, 0.14f, run) * bobAmount;
        float side = sin * Mathf.Lerp(0.025f, 0.06f, run) * bobAmount;
        float roll = -sin * Mathf.Lerp(1.4f, 4.2f, run) * bobAmount;
        float nod = (stamp - 0.5f) * Mathf.Lerp(0.6f, 2.4f, run) * bobAmount;
        cam.transform.localPosition += new Vector3(side, up - landDip, 0f);
        cam.transform.localRotation = Quaternion.Euler(pitch + nod + landDip * 30f, 0, roll);
        // 손은 화면보다 반 박자 늦게, 반대로 흔들린다.
        float lag = Mathf.Sin(bobPhase - 0.9f);
        handBob = new Vector3(-lag * 0.03f, -Mathf.Abs(lag) * 0.045f - landDip * 0.5f, 0f) * Mathf.Lerp(1f, 2.2f, run) * bobAmount;
    }

    private void Move(bool control, bool dungeon)
    {
        var tier = dungeon && Game.I.ledger.tier >= 0 ? Ledger.Tiers[Game.I.ledger.tier] : Ledger.Tiers[1];
        float h = control ? Input.GetAxisRaw("Horizontal") : 0f, v = control ? Input.GetAxisRaw("Vertical") : 0f;
        crouch = control && Input.GetKey(KeyCode.C);
        cc.height = Mathf.MoveTowards(cc.height, crouch ? CrouchHeight : StandHeight, 5f * Time.deltaTime);
        cc.center = Vector3.up * cc.height / 2;
        cam.transform.localPosition = Vector3.up * (cc.height - 0.18f);

        var dir = Vector3.ClampMagnitude(transform.right * h + transform.forward * v, 1f);
        bool moving = dir.sqrMagnitude > 0.01f;
        bool sprint = moving && v > 0.1f && !crouch && !exhausted && Input.GetKey(KeyCode.LeftShift);
        if (sprint)
        {
            stamina -= Time.deltaTime / tier.sprintSeconds; sinceSprint = 0f;
            if (stamina <= 0f) { stamina = 0f; exhausted = true; }
        }
        else
        {
            sinceSprint += Time.deltaTime;
            if (sinceSprint > 1f) stamina = Mathf.Min(1f, stamina + Time.deltaTime * 0.22f);
            if (stamina > 0.35f) exhausted = false;
        }
        float speed = (crouch ? CrouchSpeed : sprint ? SprintSpeed : WalkSpeed) * tier.speed / (1f + CarriedWeight() / 35f);

        if (cc.isGrounded)
        {
            fall = -2f;
            if (control && !crouch && Input.GetKeyDown(KeyCode.Space)) fall = 4.8f;
        }
        fall -= 14f * Time.deltaTime;
        cc.Move((dir * speed + Vector3.up * fall) * Time.deltaTime);

        var moved = transform.position - lastPos; moved.y = 0f; lastPos = transform.position;
        Bob(Time.deltaTime > 0f ? moved.magnitude / Time.deltaTime : 0f, cc.isGrounded);
        bool stepping = cc.isGrounded && moved.magnitude > 0.5f * Time.deltaTime;
        noise = (byte)(!stepping || crouch ? 0 : sprint ? 2 : 1);
        if (transform.position.y < -20f) Teleport(Game.I.SpawnPoint(id));
    }

    private void Spectate()
    {
        noise = 0; crouch = false;
        Merc watch = null;
        foreach (var m in Game.I.mercs.Values) if (m != this && m.alive) { watch = m; break; }
        if (!watch) { cam.transform.SetPositionAndRotation(transform.position + Vector3.up * 0.4f, Quaternion.Euler(-10f, yaw, 25f)); return; }
        var back = watch.transform.position + Vector3.up * 2.2f - watch.transform.forward * 2.6f;
        cam.transform.SetPositionAndRotation(back, Quaternion.LookRotation(watch.Chest - back));
    }

    private void Aim(bool control)
    {
        aimLoot = null; aimThing = null;
        if (!control) return;
        const int mask = (1 << 0) | (1 << Loot.Layer);
        var ray = new Ray(cam.transform.position, cam.transform.forward);
        if (!Physics.SphereCast(ray, 0.1f, out var hit, Reach, mask, QueryTriggerInteraction.Ignore) &&
            !Physics.Raycast(ray, out hit, Reach, mask, QueryTriggerInteraction.Ignore)) return;
        aimLoot = hit.collider.GetComponent<Loot>();
        if (!aimLoot) aimThing = hit.collider.GetComponent<Interactable>();
    }

    private void Act()
    {
        if (twoHanded < 0)
            for (int i = 0; i < Slots; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i)) selected = i;

        if (Input.GetKeyDown(KeyCode.E))
        {
            if (aimLoot) Game.I.Request(new Req(Req.Pickup, aimLoot.id));
            else if (aimThing && aimThing.kind == Interactable.Lever) Game.I.Request(new Req(Req.Lever));
            else if (aimThing) Hud.Open(aimThing.kind);
        }

        int held = twoHanded >= 0 ? twoHanded : selected > 0 ? slots[selected] : -1;
        if (held >= 0 && Input.GetKeyDown(KeyCode.Q))
        {
            var origin = cam.transform.position; var fwd = cam.transform.forward; float reach = 0.95f;
            if (Physics.Raycast(origin, fwd, out var wall, 1.3f, 1 << 0)) reach = Mathf.Max(0.15f, wall.distance - 0.4f);
            Game.I.Request(new Req(Req.Drop, held, origin + fwd * reach, fwd * 1.5f));
        }
        if (held >= 0 && twoHanded < 0 && swing <= 0f && Input.GetMouseButtonDown(0) &&
            Game.I.loot.TryGetValue(held, out var item) && item.Info.weapon)
        {
            swing = 0.6f;
            Game.I.Request(new Req(Req.Swing, held, cam.transform.position, cam.transform.forward));
        }
    }

    private void Lighting(bool dungeon)
    {
        Game.I.sun.enabled = !dungeon;
        RenderSettings.ambientLight = dungeon ? new Color(0.010f, 0.010f, 0.014f) : new Color(0.55f, 0.55f, 0.50f);
        cam.backgroundColor = dungeon ? new Color(0.005f, 0.006f, 0.010f) : new Color(0.55f, 0.70f, 0.85f);
        torch.enabled = torchLit;
        torch.intensity = Flicker();
        torchProp.SetActive(torchLit);
        torchProp.transform.localPosition = new Vector3(-0.32f, -0.22f, 0.5f) + handBob;
        // 횃불을 넣으면 눈이 천천히 익숙해지고, 다시 켜면 바로 사라진다.
        bool dark = dungeon && !torchLit;
        adapt = Mathf.MoveTowards(adapt, dark ? 1f : 0f, Time.deltaTime / (dark ? AdaptSeconds : 0.3f));
        nightEye.enabled = adapt > 0.01f;
        nightEye.intensity = 0.45f * adapt;
    }

    public void WriteState(FastBufferWriter w)
    {
        w.WriteValueSafe(transform.position); w.WriteValueSafe(yaw); w.WriteValueSafe(pitch);
        w.WriteValueSafe((byte)((crouch ? 1 : 0) | (torchLit ? 2 : 0)));
        w.WriteValueSafe((byte)selected); w.WriteValueSafe(noise);
    }

    public void ReadState(FastBufferReader r, bool apply)
    {
        r.ReadValueSafe(out Vector3 pos); r.ReadValueSafe(out float y); r.ReadValueSafe(out float p);
        r.ReadValueSafe(out byte flags); r.ReadValueSafe(out byte sel); r.ReadValueSafe(out byte n);
        if (!apply) return;
        netPos = pos; yaw = y; pitch = p; crouch = (flags & 1) != 0; torchLit = (flags & 2) != 0; selected = sel; noise = n;
    }
}
