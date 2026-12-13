using Unity.Netcode;
using UnityEngine;

/// 플레이어가 조종하는 몸. 마을에서는 상인, 던전에서는 고용한 용병이다.
/// 자기 몸의 이동은 각자 계산하고, 체력·소지품·밀려남은 호스트가 정한다.
public sealed class Merc : MonoBehaviour
{
    public const int Layer = 8, CorpseLayer = 12, Slots = 5, RodSlot = 5;
    /// 숫자 키 1~6이 고르는 것: 횃불, 다우징 로드, 장물 칸 넷. selected에는 이 값이 들어간다.
    public static readonly int[] BeltOrder = { 0, RodSlot, 1, 2, 3, 4 };
    public static readonly float RodTremble = Data.F("rod.tremble_m");
    // 몸과 빛의 수치는 모두 Resources/Data/config.csv의 player.* 와 light.* 값이다. 인간 기준이고, 던전에서는 종족·성급 배율이 곱해진다.
    public static readonly float WalkSpeed = Data.F("player.walk_speed_mps"), SprintSpeed = Data.F("player.sprint_speed_mps"), CrouchSpeed = Data.F("player.crouch_speed_mps"), ProneSpeed = Data.F("player.prone_speed_mps");
    public static readonly float StandHeight = Data.F("player.stand_height_m"), CrouchHeight = Data.F("player.crouch_height_m"), ProneHeight = Data.F("player.prone_height_m"), ProneMin = Data.F("player.prone_min_height_m"), SlideSeconds = Data.F("player.slide_sec"), SlideBoost = Data.F("player.slide_speed_mult");
    private float slide; private Vector3 slideDir; private bool wasSprint;   // 달리다 앉으면 배를 깔고 미끄러진 뒤 엎드린 자세가 된다
    /// 엎드린 키. 키 작은 종족은 더 납작해져서 더 낮은 틈에 들어간다.
    public static float ProneFor(float tall) { return Mathf.Clamp(ProneHeight * tall, ProneMin, ProneHeight); }
    public static readonly float JumpSpeed = Data.F("player.jump_speed_mps"), Gravity = Data.F("player.gravity_mps2"), BobScale = Data.F("player.bob_mult"), JoltDeg = Data.F("player.jolt_deg");
    public static readonly float Reach = Data.F("player.reach_m"), ShoveCooldown = Data.F("player.shove_cooldown_sec"), CarrySlow = Data.F("player.carry_slow_kg"), TwoHandSpeed = Data.F("player.two_hand_speed_mult");
    public static readonly float StaminaRecover = Data.F("player.stamina_recover_per_sec"), StaminaDelay = Data.F("player.stamina_recover_delay_sec");
    public static readonly int TownHp = Data.I("player.town_hp");
    // 밝기. 횃불을 넣으면 눈이 어둠에 익어 던전 전체가 어슴푸레하게 보인다. 거리 제한은 없다.
    public static readonly float TorchRange = Data.F("light.torch_range_m"), TorchPower = Data.F("light.torch_power"), TorchFog = Data.F("light.torch_fog");
    public static readonly float DarkPower = Data.F("light.dark_power"), AdaptSeconds = Data.F("light.adapt_sec");
    public static readonly Color[] SeatColors = { Data.C("player.color_p1_hex"), Data.C("player.color_p2_hex"), Data.C("player.color_p3_hex"), Data.C("player.color_p4_hex") };
    private float fogNow = 0.095f;
    private float airborne; private bool lay;   // 바로 전까지 엎드려 있었는지

    // 고른 용병. 호스트가 정한다. race가 -1이면 아직 안 골랐다.
    public int race = -1, star; public bool female;
    private int look = -1;   // 지금 입고 있는 겉모습 (종족과 자리 번호)
    /// 몇 번째 플레이어인가 (0이 1P). 옷 색이 이 번호로 정해진다.
    public int Seat { get { int i = 0; foreach (var key in Game.I.mercs.Keys) { if (key == id) break; i++; } return Mathf.Min(i, SeatColors.Length - 1); } }
    /// 던전 안에서는 고른 종족의 몸이고, 마을에서는 상인(인간)이다.
    public Ledger.Race Body => Ledger.Races[Game.I.InDungeon && race >= 0 ? race : Ledger.HumanRace];
    public Ledger.Star Rank => Ledger.Stars[Game.I.InDungeon && race >= 0 ? Mathf.Clamp(star, 0, Ledger.Stars.Length - 1) : Mathf.Min(1, Ledger.Stars.Length - 1)];
    public float Tall => Body.height;
    /// 지금 자세의 키. 은신처 틈에 몸이 들어가는지 볼 때 쓴다.
    public float PoseHeight => prone ? ProneFor(Tall) : (crouch ? CrouchHeight : StandHeight) * Tall;

    private Puppet.Style Style() { return StyleFor(Body, Seat, female); }

    /// 종족의 몸에 자리 번호의 옷 색을 입힌 겉모습.
    /// seat가 음수면 자리 색 표시 없이 종족 본래 모습이다(마차 옆에 세워 둔 용병).
    public static Puppet.Style StyleFor(Ledger.Race b, int seat, bool female = false)
    {
        var st = Puppet.Human;
        st.height *= b.height; st.bulk *= b.bulk; st.skin = b.skin; st.ears = b.ears; st.nose = b.nose; st.cloth = SeatColors[Mathf.Clamp(seat, 0, SeatColors.Length - 1)];
        st.model = b.model; st.tint = b.tint; st.team = seat >= 0; st.blade = null; st.rig = female ? b.rigF : b.rigM;
        return st;
    }

    public ulong id; public bool isLocal;
    // 호스트가 정하는 값
    public int hp = 10, maxHp = 10; public bool alive = true;
    public readonly int[] slots = { -1, -1, -1, -1, -1 };   // 0번은 횃불 자리라 쓰지 않는다
    public int twoHanded = -1;
    public byte pushSerial; public Vector3 push;
    // 각자 정하는 값
    public int selected; public bool crouch, torchLit; public byte noise;
    public float yaw, pitch, stamina = 1f, swing, hurtFlash;
    public Vector3 netPos;

    public Camera cam;
    public Loot aimLoot; public Interactable aimThing; public bool aimWagon;
    private CharacterController cc; private Light torch; private GameObject torchProp, torchFire, corpse, dust, rod; private Puppet puppet;
    private float fall, launch, sinceSprint, adapt, bobPhase, bobAmount, pace, landDip, torchSeed, shake, shoveWait, pushTime = -9f, deadTime;
    private bool exhausted, wasGrounded = true; private int lastBeat;
    private Vector3 lastPos, lastMove, handBob, knock;

    public Vector3 Chest => transform.position + Vector3.up * (prone ? 0.25f : (crouch ? 0.7f : 1.3f) * Tall);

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
            m.cc.height = StandHeight; m.cc.radius = 0.35f; m.cc.center = Vector3.up * StandHeight / 2; m.cc.stepOffset = 0.3f; m.cc.slopeLimit = 50f; m.cc.minMoveDistance = 0f;
            var eye = new GameObject("눈");
            eye.transform.SetParent(go.transform, false);
            eye.transform.localPosition = Vector3.up * (StandHeight - 0.18f);
            m.cam = eye.AddComponent<Camera>();
            m.cam.nearClipPlane = 0.05f; m.cam.farClipPlane = 200f; m.cam.fieldOfView = 72f; m.cam.clearFlags = CameraClearFlags.SolidColor;
            eye.AddComponent<AudioListener>();
            m.torch = NewLight(eye.transform, new Vector3(-0.2f, 0f, 0.1f), flame, TorchRange, TorchPower, true);
            m.torchProp = World.Box(eye.transform, "횃불", eye.transform.TransformPoint(-0.32f, -0.22f, 0.5f), new Vector3(0.06f, 0.3f, 0.06f), new Color(0.17f, 0.11f, 0.07f), false);
            m.torchProp.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // 제 그림자가 화면을 가리지 않게
            var stick = Kit.Put(eye.transform, "torch", m.torchProp.transform.position, new Vector3(0.13f, 0.3f, 0.13f), eye.transform.rotation, Kit.Fit.Middle);
            if (stick)
            {
                stick.transform.SetParent(m.torchProp.transform, true);
                m.torchProp.GetComponent<Renderer>().enabled = false;
                foreach (var part in stick.GetComponentsInChildren<Renderer>()) part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            var tip = World.Box(m.torchProp.transform, "횃불 불씨", m.torchProp.transform.TransformPoint(0f, 0.5f, 0f), new Vector3(0.075f, 0.09f, 0.075f), flame, false);
            tip.GetComponent<Renderer>().sharedMaterial = Flame.Ember; tip.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m.torchFire = Flame.Sparks(eye.transform, m.torchProp.transform.TransformPoint(0f, 0.62f, 0f), 0.07f).gameObject;   // 막대가 길쭉하게 늘려져 있어 막대 밑에 달면 불꽃도 늘어난다
            eye.AddComponent<Fx>();
            // 다우징 로드: Y자 나뭇가지. 가장 가까운 장물 쪽으로 끝이 돌아간다.
            m.rod = new GameObject("다우징 로드");
            m.rod.transform.SetParent(eye.transform, false);
            var wood = new Color(0.80f, 0.66f, 0.42f);   // 어둠 속에서도 보이게 밝은 나무색
            var parts = new[]
            {
                World.Box(m.rod.transform, "줄기", m.rod.transform.TransformPoint(0, 0, 0.17f), new Vector3(0.022f, 0.022f, 0.26f), wood, false),
                World.Box(m.rod.transform, "가지", m.rod.transform.TransformPoint(-0.07f, 0, -0.06f), new Vector3(0.02f, 0.02f, 0.24f), wood, false),
                World.Box(m.rod.transform, "가지", m.rod.transform.TransformPoint(0.07f, 0, -0.06f), new Vector3(0.02f, 0.02f, 0.24f), wood, false),
            };
            parts[1].transform.localRotation = Quaternion.Euler(0, -35f, 0); parts[2].transform.localRotation = Quaternion.Euler(0, 35f, 0);
            foreach (var part in parts) part.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m.rod.SetActive(false);
            m.dust = Flame.Dust(go.transform);
        }
        else
        {
            m.puppet = new Puppet(go.transform, Puppet.Human);   // 첫 프레임에 자리 번호에 맞는 옷으로 다시 입는다
            m.torch = NewLight(go.transform, new Vector3(-0.4f, 1.5f, 0.5f), flame, TorchRange, TorchPower, true);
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
        transform.position = pos; netPos = pos; lastPos = pos; fall = 0f; launch = 0f; knock = Vector3.zero;
        if (cc) cc.enabled = alive;
        stamina = 1f; exhausted = false; selected = 0;
    }

    /// 호스트가 정한 값을 반영한다. 호스트 자신과 참가자 모두 같은 길로 들어온다.
    public void SetAuthoritative(int newHp, int newMax, bool newAlive, int s1, int s2, int s3, int s4, int two)
    {
        if (newHp < hp && newAlive && newMax == maxHp) { if (isLocal) hurtFlash = 0.6f; Sfx.Play(Sfx.Hurt, Chest, 0.9f); }
        bool died = alive && !newAlive, revived = !alive && newAlive;
        hp = newHp; maxHp = newMax; alive = newAlive;
        if (died) StartRagdoll();
        if (revived) EndRagdoll();
        int[] next = { -1, s1, s2, s3, s4 };
        for (int i = 1; i < Slots; i++)
        {
            if (isLocal && next[i] >= 0 && slots[i] != next[i]) selected = i;   // 방금 주운 것을 손에 든다
            slots[i] = next[i];
        }
        twoHanded = two;
    }

    /// 맞거나 밀려서 날아가는 힘. 번호가 바뀌었을 때 한 번만 적용한다.
    public void SetPush(byte serial, Vector3 v, bool apply = true)
    {
        if (serial == pushSerial) return;
        pushSerial = serial; push = v; pushTime = Time.time;
        if (!apply || !isLocal || !alive) return;
        knock += new Vector3(v.x, 0, v.z);
        launch = Mathf.Max(launch, v.y);
        Shake(Mathf.Clamp01(v.magnitude / 12f));
    }

    public void Shake(float amount) { shake = Mathf.Max(shake, amount); }

    // ───────── 바보 같은 죽음 ─────────

    private void StartRagdoll()
    {
        if (corpse) Destroy(corpse);
        corpse = new GameObject("쓰러진 몸");
        corpse.layer = CorpseLayer;
        corpse.transform.SetPositionAndRotation(transform.position, transform.rotation);
        var cap = corpse.AddComponent<CapsuleCollider>();
        cap.center = Vector3.up * 0.9f * Tall; cap.height = Mathf.Max(0.6f, 1.8f * Tall); cap.radius = 0.3f;
        var rb = corpse.AddComponent<Rigidbody>();
        rb.mass = 60f; rb.angularDamping = 0.4f;
        bool flung = Time.time - pushTime < 0.6f;
        rb.linearVelocity = (flung ? push : transform.forward * 1.5f) + Vector3.up * 2f;
        rb.angularVelocity = Random.insideUnitSphere * (flung ? 10f : 4f);
        if (puppet != null) puppet.root.SetParent(corpse.transform, false);
        else new Puppet(corpse.transform, Style()).Animate(0f, 0.02f);
        if (cc) cc.enabled = false;
        deadTime = 0f;
        Sfx.Play(Sfx.Thud, Chest, 1f, 0.8f);
    }

    private void EndRagdoll()
    {
        if (puppet != null) puppet.root.SetParent(transform, false);
        if (corpse) Destroy(corpse);
        corpse = null;
        if (cc) cc.enabled = true;
        if (isLocal && cam) { cam.transform.localPosition = Vector3.up * (StandHeight - 0.18f) * Tall; pitch = 0f; }
    }

    private void OnDestroy() { if (corpse) Destroy(corpse); }

    /// 장물을 하나라도 지니고 있는가. 고블린은 이런 사람만 노린다.
    public bool Carrying => twoHanded >= 0 || slots[1] >= 0 || slots[2] >= 0 || slots[3] >= 0 || slots[4] >= 0;

    public float CarriedWeight()
    {
        float w = 0f;
        for (int i = 1; i < Slots; i++) if (Game.I.loot.TryGetValue(slots[i], out var l)) w += l.Info.weight;
        if (Game.I.loot.TryGetValue(twoHanded, out var big)) w += big.Info.weight;
        return w;
    }

    public Vector3 HandPos(bool both)
    {
        if (isLocal && alive) return cam.transform.TransformPoint((both ? new Vector3(0f, -0.62f, 1.05f) : new Vector3(0.36f, -0.34f, 0.7f)) + handBob * (both ? 1.6f : 1f));
        return transform.TransformPoint(both ? new Vector3(0f, 1.05f * Tall, 0.6f) : new Vector3(0.3f, 1.15f * Tall, 0.45f));
    }

    public Quaternion HandRot(bool weapon)
    {
        var basis = isLocal && alive ? cam.transform.rotation : transform.rotation;
        if (!weapon) return basis;
        float t = Mathf.Clamp01(swing / 0.45f);
        return basis * Quaternion.Euler(-20f + 70f * Mathf.Sin(t * Mathf.PI), -25f * t, 0f);
    }

    private float Flicker() { return TorchPower * (0.82f + 0.36f * Mathf.PerlinNoise(Time.time * 7f, torchSeed)); }

    // 은신: 은신처 안에서 횃불을 넣고 있어야 한다. 낮은 곳은 웅크려야 한다.
    private int hideIndex = -1; private float hideStart;
    public bool Hidden => hideIndex >= 0 && hideIndex < World.Hides.Count;
    public float HiddenFor => Time.time - hideStart;
    public Vector3 HideFront => World.Hides[hideIndex].front;
    public static bool ForceCrouch, TestJump, TestSlide; public static int ForceProne = -1; public static Vector3 TestMove;   // 자동 점검용
    public bool prone;   // 엎드림. Z로 눕고 일어난다
    public void ExposeHide(Vector3 from)
    {
        var door = Hidden ? World.Hides[hideIndex].door : null;
        if (door && !door.open) door.Set(true, from);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        int hide = alive && !torchLit && Game.I.InDungeon ? World.HideAt(transform.position, PoseHeight, Tall) : -1;
        if (hide >= 0 && hideIndex < 0) hideStart = Time.time;
        hideIndex = hide;
        if (swing > 0f) swing -= dt;
        if (hurtFlash > 0f) hurtFlash -= dt;
        if (shoveWait > 0f) shoveWait -= dt;
        if (!isLocal)
        {
            float k = 1f - Mathf.Exp(-14f * dt);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, netPos, k), Quaternion.Euler(0, yaw, 0));
            var step = transform.position - lastPos; step.y = 0f; lastPos = transform.position;
            if (dt > 0f) pace = Mathf.Lerp(pace, step.magnitude / dt, 1f - Mathf.Exp(-10f * dt));
            int nowLook = ((Game.I.InDungeon ? race + 1 : 0) * 10 + Seat) * 2 + (female ? 1 : 0);
            if (nowLook != look && alive)
            {
                look = nowLook;
                Destroy(puppet.root.gameObject);
                puppet = new Puppet(transform, Style());
            }
            puppet.torchProp.SetActive(alive && torchLit);
            puppet.Animate(alive ? pace : 0f, dt, alive && (crouch || prone));
            if (alive && prone) { puppet.root.localRotation = Quaternion.Euler(82f, 0, 0); puppet.root.localPosition = Vector3.up * 0.28f * Tall; }
            if (alive && puppet.Stepped && !crouch) Sfx.Play(Sfx.Step, transform.position, pace > 4f ? 0.8f : 0.45f, 1f, 16f);
            torch.enabled = alive && torchLit;
            torch.intensity = Flicker();
            return;
        }

        bool dungeon = Game.I.InDungeon;
        bool control = alive && Hud.Panel < 0 && Cursor.lockState == CursorLockMode.Locked;
        if (alive) { Look(control); Move(control, dungeon); }
        else Spectate(dt);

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

    private void Move(bool control, bool dungeon)
    {
        float dt = Time.deltaTime;
        var body = Body; var rank = Rank; float tall = body.height;
        float stand = StandHeight * tall, squat = CrouchHeight * tall, flat = ProneFor(tall);
        float h = control ? Input.GetAxisRaw("Horizontal") : 0f, v = control ? Input.GetAxisRaw("Vertical") : 0f;
        crouch = (control && Input.GetKey(KeyCode.C)) || ForceCrouch;
        bool wasProne = lay;
        if (control && Input.GetKeyDown(KeyCode.Z)) prone = !prone;
        if (control && prone && (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.C))) prone = false;
        if (ForceProne >= 0) prone = ForceProne == 1;
        if (!prone && cc.isGrounded && ((control && wasSprint && Input.GetKeyDown(KeyCode.C)) || TestSlide))
        {
            var go = lastMove; go.y = 0f;
            if (TestSlide && TestMove != Vector3.zero) go = TestMove;
            if (go.sqrMagnitude > 0.0001f) { slide = SlideSeconds; slideDir = go.normalized; prone = true; }
            TestSlide = false;
        }
        if (!prone) slide = 0f;
        // 머리 위가 막혀 있으면 일어나지 못한다.
        if (wasProne && !prone && Physics.CheckCapsule(transform.position + Vector3.up * 0.3f, transform.position + Vector3.up * (Mathf.Max(squat, Mathf.Min(stand, CrouchHeight)) - 0.25f), 0.22f, World.SolidMask, QueryTriggerInteraction.Ignore)) prone = true;
        lay = prone;
        if (TestMove != Vector3.zero) { h = 0f; v = 0f; }
        cc.height = Mathf.MoveTowards(cc.height, prone ? flat : crouch ? squat : stand, (slide > 0f ? 12f : 5f) * dt);
        cc.radius = Mathf.Min(0.35f, cc.height / 2f);
        cc.stepOffset = cc.isGrounded ? Mathf.Min(0.35f, cc.height * 0.6f) : 0.02f;   // 공중에서는 턱을 타고 넘지 못한다. 뛰어오르는 높이는 점프력만으로 정해진다
        cc.center = Vector3.up * cc.height / 2;
        cam.transform.localPosition = Vector3.up * (cc.height - 0.18f * Mathf.Min(1f, tall));

        var dir = TestMove != Vector3.zero ? TestMove.normalized : Vector3.ClampMagnitude(transform.right * h + transform.forward * v, 1f);
        bool moving = dir.sqrMagnitude > 0.01f;
        bool sprint = moving && v > 0.1f && !crouch && !prone && !exhausted && Input.GetKey(KeyCode.LeftShift);
        if (sprint)
        {
            stamina -= dt / Mathf.Max(0.5f, rank.sprintSeconds * body.stamina); sinceSprint = 0f;
            if (stamina <= 0f) { stamina = 0f; exhausted = true; }
        }
        else
        {
            sinceSprint += dt;
            if (sinceSprint > StaminaDelay) stamina = Mathf.Min(1f, stamina + dt * StaminaRecover);
            if (stamina > 0.35f) exhausted = false;
        }
        wasSprint = sprint;
        float speed = (prone ? ProneSpeed : crouch ? CrouchSpeed : sprint ? SprintSpeed : WalkSpeed) * rank.speed * body.speed / (1f + CarriedWeight() / CarrySlow) * (twoHanded >= 0 ? TwoHandSpeed : 1f);

        if (slide > 0f)
        {
            // 미끄러지는 동안에는 방향을 못 바꾼다. 달리던 속도에서 기는 속도까지 줄어든다.
            speed *= Mathf.Lerp(1f, SprintSpeed * SlideBoost / ProneSpeed, slide / SlideSeconds);
            dir = slideDir; slide -= dt;
        }
        if (airborne > 0f) airborne -= dt;
        bool grounded = cc.isGrounded && airborne <= 0f;   // 막 뛰어오른 직후에는 땅에 붙은 것으로 치지 않는다
        if (grounded)
        {
            fall = -2f;
            if (!crouch && !prone && !wasProne && ((control && Input.GetKeyDown(KeyCode.Space)) || TestJump)) { fall = JumpSpeed * body.jump; airborne = 0.12f; TestJump = false; }
        }
        if (launch > 0f) { fall = launch; launch = 0f; airborne = 0.12f; }
        fall -= Gravity * dt;
        cc.Move((dir * speed + knock + Vector3.up * fall) * dt);
        knock = Vector3.MoveTowards(knock, Vector3.zero, (grounded ? 16f : 3f) * dt);

        var moved = transform.position - lastPos; moved.y = 0f; lastPos = transform.position;
        lastMove = moved;
        if (slide > 0f && dt > 0f && moved.magnitude < ProneSpeed * 0.5f * dt) slide = 0f;   // 벽에 막히면 멈춘다
        Bob(dt > 0f ? moved.magnitude / dt : 0f, cc.isGrounded, sprint);
        bool stepping = cc.isGrounded && moved.magnitude > 0.5f * dt;
        noise = (byte)(!stepping ? 0 : slide > 0f ? 1 : crouch || prone ? 0 : sprint ? 2 : 1);   // 미끄러질 때는 걷는 만큼 소리가 난다
        if (!dungeon && transform.position.y < -20f) Teleport(Game.I.SpawnPoint(id));
    }

    /// 걸으면 화면이 위아래로 출렁이고, 뛰면 빠르고 크게 흔들리며 좌우로 기우뚱거린다. 손에 든 것도 따로 덜렁거린다.
    private void Bob(float speed, bool grounded, bool sprint)
    {
        float dt = Time.deltaTime;
        float run = Mathf.InverseLerp(WalkSpeed, SprintSpeed, speed);
        float target = grounded ? Mathf.Clamp01(speed / 1.5f) : 0f;
        bobAmount = Mathf.MoveTowards(bobAmount, target, dt * 6f);
        bobPhase += dt * Mathf.PI * 2f * Mathf.Lerp(1.8f, 3.5f, run) * Mathf.Clamp01(speed / 1.5f);
        if (grounded && !wasGrounded && fall < -3.5f) { landDip = Mathf.Clamp(-fall * 0.03f, 0.05f, 0.22f); Sfx.Play(Sfx.Thud, transform.position, 0.6f, 1.3f); }   // 착지할 때 푹 꺼진다
        wasGrounded = grounded;
        landDip = Mathf.MoveTowards(landDip, 0f, dt * 0.9f);
        int beat = Mathf.FloorToInt(bobPhase / Mathf.PI);
        if (beat != lastBeat && grounded && bobAmount > 0.3f && !crouch) Sfx.Play(Sfx.Step, transform.position, sprint ? 0.7f : 0.35f, 1f);
        lastBeat = beat;

        float sin = Mathf.Sin(bobPhase), stamp = Mathf.Abs(sin);
        float feel = Options.Shake;
        float keep = bobAmount; bobAmount *= BobScale * feel;
        float up = (stamp - 0.5f) * Mathf.Lerp(0.07f, 0.14f, run) * bobAmount;
        float side = sin * Mathf.Lerp(0.025f, 0.06f, run) * bobAmount;
        float roll = -sin * Mathf.Lerp(1.4f, 4.2f, run) * bobAmount;
        float nod = (stamp - 0.5f) * Mathf.Lerp(0.6f, 2.4f, run) * bobAmount;
        shake = Mathf.MoveTowards(shake, 0f, dt * 2.2f);
        var jolt = Random.insideUnitSphere * shake * JoltDeg * feel;
        cam.transform.localPosition += new Vector3(side, up - landDip * feel, 0f);
        cam.transform.localRotation = Quaternion.Euler(pitch + nod + landDip * 30f * feel + jolt.x, jolt.y, roll + jolt.z);
        // 손은 화면보다 반 박자 늦게, 반대로 흔들린다.
        float lag = Mathf.Sin(bobPhase - 0.9f);
        handBob = new Vector3(-lag * 0.03f, -Mathf.Abs(lag) * 0.045f - landDip * 0.5f, 0f) * Mathf.Lerp(1f, 2.2f, run) * bobAmount;
        bobAmount = keep;
    }

    /// 쓰러진 직후에는 굴러가는 자기 몸의 눈으로 보고, 그 뒤에는 살아 있는 동료를 따라간다.
    private void Spectate(float dt)
    {
        noise = 0; crouch = false; prone = false; deadTime += dt;
        Merc watch = null;
        foreach (var m in Game.I.mercs.Values) if (m != this && m.alive) { watch = m; break; }
        if (corpse && (deadTime < 3.5f || !watch))
        {
            cam.transform.SetPositionAndRotation(corpse.transform.TransformPoint(0, 1.5f, 0.1f), corpse.transform.rotation * Quaternion.Euler(pitch, 0, 0));
            return;
        }
        if (!watch) return;
        var back = watch.transform.position + Vector3.up * 2.2f - watch.transform.forward * 2.6f;
        cam.transform.SetPositionAndRotation(back, Quaternion.LookRotation(watch.Chest - back));
    }

    private void Aim(bool control)
    {
        aimLoot = null; aimThing = null; aimWagon = false;
        if (!control) return;
        const int mask = World.SolidMask | (1 << Loot.Layer) | (1 << Monster.Layer);
        var ray = new Ray(cam.transform.position, cam.transform.forward);
        if (!Physics.SphereCast(ray, 0.1f, out var hit, Reach, mask, QueryTriggerInteraction.Ignore) &&
            !Physics.Raycast(ray, out hit, Reach, mask, QueryTriggerInteraction.Ignore)) return;
        aimLoot = hit.collider.GetComponent<Loot>();
        aimWagon = hit.collider.GetComponentInParent<Wagon>();
        if (!aimLoot) aimThing = hit.collider.GetComponent<Interactable>();
        if (aimThing && aimThing.kind < 0) aimThing = null;
    }

    private void Act()
    {
        var g = Game.I;
        if (twoHanded < 0)
            for (int i = 0; i < BeltOrder.Length; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i)) selected = BeltOrder[i];

        if (Input.GetKeyDown(KeyCode.E))
        {
            if (aimLoot) g.Request(new Req(Req.Pickup, aimLoot.id));
            else if (!aimThing) { }
            else if (aimThing.kind == Interactable.Lever) g.Request(new Req(Req.Lever));
            else if (aimThing.kind == Interactable.DoorKind) g.Request(new Req(Req.Door, aimThing.id, transform.position));
            else if (aimThing.kind == Interactable.ChestKind) g.Request(new Req(Req.Chest, aimThing.id));
            else if (aimThing.kind == Interactable.Recruit) g.Request(new Req(Req.Hire, aimThing.id / 2 * 10 + (race >= 0 ? star : 0) + aimThing.id % 2 * 100));
            else Hud.Open(aimThing.kind);
        }

        var origin = cam.transform.position; var fwd = cam.transform.forward;
        int held = twoHanded >= 0 ? twoHanded : selected > 0 && selected < Slots ? slots[selected] : -1;
        bool drop = Input.GetKeyDown(KeyCode.Q), toss = Input.GetMouseButtonDown(1);
        if (held >= 0 && (drop || toss))
        {
            float reach = toss ? 0.7f : 0.95f;
            if (Physics.Raycast(origin, fwd, out var wall, 1.3f, World.SolidMask)) reach = Mathf.Max(0.15f, wall.distance - 0.4f);
            g.Request(new Req(Req.Drop, held, origin + fwd * reach, toss ? fwd * 9f + Vector3.up * 2.5f : fwd * 1.5f));
            if (toss) Sfx.Play(Sfx.Whoosh, origin, 0.7f);
        }
        if (held >= 0 && twoHanded < 0 && swing <= 0f && Input.GetMouseButtonDown(0) &&
            g.loot.TryGetValue(held, out var item) && item.Info.weapon)
        {
            swing = 0.6f;
            Sfx.Play(Sfx.Whoosh, origin, 0.7f, 1.3f);
            g.Request(new Req(Req.Swing, held, origin, fwd));
        }
        // 밀치기: 동료든 적이든 앞에 있는 것을 떠민다.
        if (g.InDungeon && shoveWait <= 0f && Input.GetKeyDown(KeyCode.F))
        {
            shoveWait = ShoveCooldown; Shake(0.25f);
            Sfx.Play(Sfx.Whoosh, origin, 0.8f, 0.8f);
            g.Request(new Req(Req.Shove, 0, transform.position, transform.forward));
        }
    }

    private static readonly float DarkWall = Data.F("light.dark_wall_mult"), DarkCeiling = Data.F("light.dark_ceiling_mult");
    private float rodTimer, rodDist; private Loot rodFound; private Vector3 rodTurn; private bool rodDirect;
    private static readonly UnityEngine.AI.NavMeshPath rodPath = new UnityEngine.AI.NavMeshPath();

    /// 다우징 로드가 가리킬 장물을 고른다. 직선으로 가까운 몇 개 가운데 걸어서 가장 가까운 것을 고르고, 벽 너머가 아니라 그리로 가는 길의 다음 모퉁이를 기억한다.
    private void Dowse()
    {
        rodFound = null; rodDist = float.MaxValue; rodDirect = true;
        var near = new System.Collections.Generic.List<Loot>();
        foreach (var l in Game.I.loot.Values)
            if (l.state == Loot.St.World && !World.Wagon.Contains(l.transform.position)) near.Add(l);
        Vector3 here = transform.position;
        near.Sort((a, b) => (a.transform.position - here).sqrMagnitude.CompareTo((b.transform.position - here).sqrMagnitude));
        if (!UnityEngine.AI.NavMesh.SamplePosition(here, out var from, 2f, UnityEngine.AI.NavMesh.AllAreas))
        {
            if (near.Count > 0) { rodFound = near[0]; rodDist = Vector3.Distance(near[0].transform.position, here); }
            return;
        }
        for (int i = 0; i < near.Count && i < 5; i++)
        {
            float straight = Vector3.Distance(near[i].transform.position, here);
            if (straight >= rodDist) break;   // 직선으로도 더 먼 것은 걸어서도 더 멀다
            float walk = straight; bool direct = true; Vector3 turn = near[i].transform.position;
            if (UnityEngine.AI.NavMesh.SamplePosition(near[i].transform.position, out var to, 2.5f, UnityEngine.AI.NavMesh.AllAreas) &&
                UnityEngine.AI.NavMesh.CalculatePath(from.position, to.position, UnityEngine.AI.NavMesh.AllAreas, rodPath) && rodPath.corners.Length >= 2)
            {
                var c = rodPath.corners; walk = 0f;
                for (int k = 1; k < c.Length; k++) walk += Vector3.Distance(c[k - 1], c[k]);
                int next = 1;
                while (next < c.Length - 1 && Vector3.Distance(c[next], from.position) < 0.8f) next++;
                direct = next >= c.Length - 1;
                if (!direct) turn = c[next];
            }
            if (walk < rodDist) { rodDist = walk; rodFound = near[i]; rodDirect = direct; rodTurn = turn; }
        }
    }

    private Vector3 RodTarget(Loot found) => rodDirect ? found.transform.position : rodTurn + Vector3.up * (rod.transform.position.y - transform.position.y - 0.25f);

    private void Lighting(bool dungeon)
    {
        Game.I.sun.enabled = !dungeon;
        // 마을 모형의 하늘과 산은 아주 커서 던전 앞마당에서도 보인다. 던전에 있는 동안은 마을을 꺼 둔다.
        if (World.Town && World.Town.gameObject.activeSelf == dungeon) World.Town.gameObject.SetActive(!dungeon);
        // 던전에서는 바닥·벽·천장의 밝기를 조금씩 달리해, 횃불 없이도 벽과 통로의 경계가 보이게 한다.
        var ambient = dungeon ? new Color(0.008f, 0.008f, 0.012f) + new Color(0.55f, 0.65f, 0.85f) * (DarkPower * adapt) : new Color(0.55f, 0.55f, 0.50f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = ambient;
        RenderSettings.ambientEquatorColor = dungeon ? ambient * DarkWall : ambient;
        RenderSettings.ambientGroundColor = dungeon ? ambient * DarkCeiling : ambient;
        cam.backgroundColor = dungeon ? new Color(0.004f, 0.005f, 0.008f) : new Color(0.55f, 0.70f, 0.85f);
        RenderSettings.fog = dungeon;
        fogNow = TorchFog;
        RenderSettings.fogMode = FogMode.Exponential; RenderSettings.fogDensity = fogNow; RenderSettings.fogColor = new Color(0.004f, 0.005f, 0.008f);
        torch.enabled = torchLit;
        torch.intensity = Flicker();
        torchProp.SetActive(torchLit);
        torchFire.SetActive(torchLit);
        if (dust && dust.activeSelf != (dungeon && torchLit)) dust.SetActive(dungeon && torchLit);
        torchProp.transform.localPosition = new Vector3(-0.32f, -0.22f, 0.5f) + handBob;
        torchFire.transform.position = torchProp.transform.TransformPoint(0f, 0.62f, 0f);
        // 다우징 로드를 들고 있으면 가장 가까운 장물 쪽을 가리킨다. 가까울수록 떤다. 짐마차에 실은 것은 치지 않는다.
        bool dowsing = dungeon && alive && selected == RodSlot && twoHanded < 0;
        if (rod.activeSelf != dowsing) rod.SetActive(dowsing);
        if (dowsing)
        {
            rod.transform.localPosition = new Vector3(0.27f, -0.2f, 0.55f) + handBob;
            rodTimer -= Time.deltaTime;
            if (rodTimer <= 0f) { rodTimer = 0.3f; Dowse(); }
            Loot near = rodFound; float best = rodDist;
            if (near && near.state != Loot.St.World) near = null;
            var aim = cam.transform.rotation * Quaternion.Euler(55f, 0, 0);   // 찾을 것이 없으면 힘없이 처진다
            if (near)
            {
                float shake = Mathf.Clamp01(1f - best / RodTremble) * 7f;
                aim = Quaternion.LookRotation(RodTarget(near) - rod.transform.position, Vector3.up) * Quaternion.Euler((Mathf.PerlinNoise(Time.time * 23f, 1f) - 0.5f) * shake, (Mathf.PerlinNoise(2f, Time.time * 23f) - 0.5f) * shake, 0);
            }
            rod.transform.rotation = Quaternion.Slerp(rod.transform.rotation, aim, 1f - Mathf.Exp(-7f * Time.deltaTime));
        }
        // 횃불을 넣으면 눈이 천천히 익숙해지고, 다시 켜면 바로 사라진다.
        bool dark = dungeon && !torchLit;
        adapt = Mathf.MoveTowards(adapt, dark ? 1f : 0f, Time.deltaTime / (dark ? AdaptSeconds : 0.3f));
    }

    public void WriteState(FastBufferWriter w)
    {
        w.WriteValueSafe(transform.position); w.WriteValueSafe(yaw); w.WriteValueSafe(pitch);
        w.WriteValueSafe((byte)((crouch ? 1 : 0) | (torchLit ? 2 : 0) | (prone ? 4 : 0)));
        w.WriteValueSafe((byte)selected); w.WriteValueSafe(noise);
    }

    public void ReadState(FastBufferReader r, bool apply)
    {
        r.ReadValueSafe(out Vector3 pos); r.ReadValueSafe(out float y); r.ReadValueSafe(out float p);
        r.ReadValueSafe(out byte flags); r.ReadValueSafe(out byte sel); r.ReadValueSafe(out byte n);
        if (!apply) return;
        netPos = pos; yaw = y; pitch = p; crouch = (flags & 1) != 0; torchLit = (flags & 2) != 0; prone = (flags & 4) != 0; selected = sel; noise = n;
    }
}
