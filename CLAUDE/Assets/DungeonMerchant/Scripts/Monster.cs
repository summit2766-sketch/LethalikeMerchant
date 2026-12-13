using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// 임시 적 세 종류. 호스트만 판단하고 참가자는 위치와 상태를 받아 그린다.
/// 고블린: 순찰하거나 구석에서 자다가 빛·소리에 깨어 달려든다. 오크: 느리지만 한 방에 날려 보낸다.
/// 미믹: 보물상자인 척하다가 열려는 손을 문다.
public sealed class Monster : MonoBehaviour
{
    public const int Layer = 10, Goblin = 0, Orc = 1, Mimic = 2;
    public enum S : byte { Sleep, Patrol, Investigate, Chase, Windup, Recover, Dead, Fetch, Flee }   // Fetch: 떨어진 장물을 주우러 간다, Flee: 들고 달아난다

    public struct Kind
    {
        public string name; public int hp, damage;
        public float patrolSpeed, chaseSpeed, windup, recover, height, width;
        public float bash;    // 닫힌 문을 부수는 데 걸리는 시간
        public float shove;   // 밀치기에 밀려나는 거리. 0이면 버틴다
        public float punch;   // 때렸을 때 사람이 날아가는 세기
        public float voice;   // 목소리 높낮이
        public int power, maxCount;   // 배치할 때 드는 위험도와 한 던전에 나올 수 있는 최대 마릿수
    }

    /// 종류별 수치. Resources/Data/monster.csv에서 읽는다. 순서는 위의 Goblin, Orc, Mimic과 같다.
    public static readonly Kind[] Kinds = { Load("monster_goblin"), Load("monster_orc"), Load("monster_mimic") };

    private static Kind Load(string id)
    {
        var r = Data.Find("monster", id);
        return new Kind
        {
            name = r.S("name_ko"), hp = r.I("hp"), damage = r.I("damage"), patrolSpeed = r.F("patrol_speed_mps"), chaseSpeed = r.F("chase_speed_mps"),
            windup = r.F("windup_sec"), recover = r.F("recover_sec"), height = r.F("height_m"), width = r.F("width_m"),
            bash = r.F("door_bash_sec"), shove = r.F("shove_m"), punch = r.F("punch_mps"), voice = r.F("voice_pitch"), power = Mathf.Max(1, r.I("power_cost")), maxCount = r.I("max_count"),
        };
    }

    // 감지 거리. 횃불을 들면 멀리서 보이고, 불을 끄고 웅크리면 코앞까지 버틴다. config.csv의 monster.* 값이다.
    public static readonly float SeeTorch = Data.F("monster.see_torch_m"), SeeDark = Data.F("monster.see_dark_m"), SeeCrouched = Data.F("monster.see_crouched_m"),
        SeeChasing = Data.F("monster.see_chasing_m"), ViewHalfAngle = Data.F("monster.view_half_angle_deg");
    public static readonly float HearWalk = Data.F("monster.hear_walk_m"), HearSprint = Data.F("monster.hear_sprint_m"), GiveUpSeconds = Data.F("monster.give_up_sec"),
        AttackRange = Data.F("monster.attack_range_m"), HitRange = Data.F("monster.hit_range_m");
    // 잠든 고블린이 깨는 거리
    public static readonly float WakeTorch = Data.F("monster.wake_torch_m"), WakeWalk = Data.F("monster.wake_walk_m"), WakeSprint = Data.F("monster.wake_sprint_m");

    public static bool Frozen;   // 자동 점검용: 켜면 모든 적이 생각을 멈춘다
    public int id, type, hp; public S state; public bool bashing;
    public Vector3 netPos; public float netYaw;
    private NavMeshAgent agent; private Collider hit; private Puppet puppet; private Chest.Model box; private Interactable use;
    private Merc target; private Vector3 clue, lastPos;
    private float timer, lost, flinch, bash, bashBeat, pace, hop, voiceTimer = 3f; private S shown;

    public Kind Info => Kinds[type];
    public Vector3 Head => transform.position + Vector3.up * (Info.height + 0.35f);
    public bool IsAwake => state != S.Sleep && state != S.Dead;
    private bool Hunting => state == S.Chase || state == S.Windup || state == S.Recover;

    public static Monster Create(int id, int type, Vector3 pos, float yaw, bool asleep)
    {
        var k = Kinds[type];
        var go = new GameObject(k.name + " " + id);
        if (Net.IsHost && NavMesh.SamplePosition(pos, out var nav, 2f, NavMesh.AllAreas)) pos = nav.position;
        go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, yaw, 0));
        var m = go.AddComponent<Monster>();
        m.id = id; m.type = type; m.hp = k.hp; m.netPos = pos; m.netYaw = yaw; m.lastPos = pos;
        m.state = m.shown = asleep ? S.Sleep : S.Patrol;
        if (type == Mimic)
        {
            m.box = Chest.Build(go.transform, pos, yaw, true);
            m.box.body.layer = Layer;
            m.hit = m.box.body.GetComponent<Collider>();
            m.use = m.box.body.AddComponent<Interactable>();
            m.use.kind = Interactable.ChestKind; m.use.id = 1000 + id; m.use.prompt = "E  상자 열기";
        }
        else
        {
            // 보이는 몸은 인형이고, 검에 맞는 판정만 보이지 않는 캡슐이 맡는다.
            var cap = new GameObject("판정");
            cap.layer = Layer;
            cap.transform.SetParent(go.transform, false);
            var shape = cap.AddComponent<CapsuleCollider>();
            shape.center = Vector3.up * k.height / 2; shape.height = k.height; shape.radius = k.width / 2;
            m.hit = shape;
            m.puppet = new Puppet(go.transform, type == Goblin ? Puppet.Goblin : Puppet.Orc);
        }
        if (Net.IsHost)
        {
            m.agent = go.AddComponent<NavMeshAgent>();
            m.agent.radius = 0.3f; m.agent.height = Mathf.Min(2f, k.height); m.agent.angularSpeed = 540f; m.agent.acceleration = 30f;
            m.agent.stoppingDistance = 0.3f;
            if (asleep) m.agent.isStopped = true; else m.NextPatrol();
        }
        return m;
    }

    private void NextPatrol()
    {
        if (World.PatrolPoints.Count == 0 || !agent.isOnNavMesh) return;
        agent.SetDestination(World.PatrolPoints[Random.Range(0, World.PatrolPoints.Count)]);
    }

    public static readonly float BumpRange = Data.F("monster.hide_bump_m");   // 숨는 걸 못 봤어도 입구에 이만큼 바짝 붙으면 알아챈다
    public bool thaw;   // 자동 점검용: Frozen이어도 이 적은 움직인다
    public static readonly float StallSeconds = Data.F("monster.stall_sec"), ShunSeconds = Data.F("monster.shun_sec");   // 이만큼 못 때리고 서 있으면 포기하고, 그 뒤 한동안은 그 사람을 못 본 척한다
    private float stall, shunUntil; private Merc shun;
    private Merc sawWho, caught; private float sawTime, caughtUntil;
    // 자세가 낮을수록 늦게 알아채고, 시야각이 좁아지고, 등 뒤에서 들키는 거리가 짧아진다.
    public static readonly float NoticeStand = Data.F("monster.notice_stand_sec"), NoticeCrouch = Data.F("monster.notice_crouch_sec"), NoticeProne = Data.F("monster.notice_prone_sec"),
        ViewCrouch = Data.F("monster.view_crouch_mult"), ViewProne = Data.F("monster.view_prone_mult"), NearStand = Data.F("monster.near_stand_m"), NearLow = Data.F("monster.near_low_m");
    private readonly Dictionary<Merc, float> notice = new Dictionary<Merc, float>();   // 눈에 띈 채로 지난 시간

    private bool Sees(Merc m, float range, bool anyAngle, out float dist)
    {
        var eye = transform.position + Vector3.up * Info.height * 0.9f;
        var to = m.Chest - eye; dist = to.magnitude;
        if (dist > range) return false;
        to.y = 0f;
        if (m.Hidden)
        {
            // 숨는 순간을 지켜봤으면 끌어내러 온다. 못 봤으면 입구에 바짝 붙어야만 알아챈다.
            // 마지막으로 본 자리까지만 쫓아오므로, 시야를 끊고 나서 숨으면 근처를 서성이다 돌아간다.
            if (m.HiddenFor < 0.5f && sawWho == m && Time.time - sawTime < 0.5f) { caught = m; caughtUntil = Time.time + 6f; }
            var front = m.HideFront; var flat = front - transform.position; flat.y = 0f;
            if (!(caught == m && Time.time < caughtUntil) && flat.magnitude > BumpRange) return false;
            if (Physics.Linecast(eye, front, World.SolidMask, QueryTriggerInteraction.Ignore)) return false;
            if (flat.magnitude < 2.2f) m.ExposeHide(transform.position);   // 옷장이면 문을 열어젖힌다
            return true;
        }
        bool low = m.crouch || m.prone;
        if (!anyAngle && dist > (low ? NearLow : NearStand) && Vector3.Angle(transform.forward, to) > ViewHalfAngle * (m.prone ? ViewProne : m.crouch ? ViewCrouch : 1f)) return false;
        if (Physics.Linecast(eye, m.Chest, World.SolidMask, QueryTriggerInteraction.Ignore)) return false;
        sawWho = m; sawTime = Time.time;
        return true;
    }

    // 고블린은 도둑이다. 빈손(횃불은 괜찮다)으로 웅크리거나 엎드린 사람만 봐준다. 사람이 가장 최근에 만진 장물이 눈에 띄면 주워서 던전 가장 깊은 방으로 가져간다.
    public static readonly float LootSight = Data.F("monster.goblin_loot_sight_m"), GrudgeSeconds = Data.F("monster.goblin_grudge_sec");
    private Loot want, prize; private Merc grudge; private float grudgeUntil;
    public bool HasPrize => prize;

    /// 이 사람을 쫓을 마음이 있는가.
    private bool Wants(Merc m) { return type != Goblin || m.Carrying || !(m.crouch || m.prone) || (m == grudge && Time.time < grudgeUntil); }
    /// 빈손이어도 한동안 덤비게 만든다. 맞았을 때, 그리고 자동 점검에서 쓴다.
    public void Hate(Merc m, float seconds) { grudge = m; grudgeUntil = Time.time + seconds; }

    private void DropPrize(Vector3 velocity)
    {
        if (!prize) return;
        prize.Release(transform.position + Vector3.up * Info.height * 0.6f + transform.forward * 0.4f, velocity);
        prize = null;
    }

    /// 눈에 띈, 사람이 가장 최근에 만진 장물. 짐마차에 실린 것은 건드리지 않는다.
    private Loot SpotDropped()
    {
        var eye = transform.position + Vector3.up * Info.height * 0.9f;
        Loot best = null; float bestDist = LootSight;
        foreach (var l in Game.I.loot.Values)
        {
            if (l.state != Loot.St.World || !l.handled || l.thief || World.Wagon.Contains(l.transform.position)) continue;
            float d = Vector3.Distance(l.transform.position, transform.position);
            if (d >= bestDist || Physics.Linecast(eye, l.transform.position + Vector3.up * 0.15f, World.SolidMask, QueryTriggerInteraction.Ignore)) continue;
            best = l; bestDist = d;
        }
        return best;
    }

    private void Wake(Merc by)
    {
        if (state != S.Sleep) return;
        if (by && !Wants(by)) { state = S.Patrol; if (agent && agent.isOnNavMesh) { agent.isStopped = false; NextPatrol(); } return; }   // 봐주는 사람이면 깨기만 하고 돌아다닌다
        state = S.Chase; target = by; lost = 0f;
        clue = by ? by.transform.position : transform.position;
    }

    /// 상자인 줄 알고 연 손을 문다.
    public void Poke(Merc by)
    {
        if (type != Mimic || state != S.Sleep) return;
        var away = by.transform.position - transform.position; away.y = 0f;
        Game.I.DamageMerc(by, 2, away.normalized * 6f + Vector3.up * 3f);
        Wake(by);
        state = S.Recover; timer = 0.7f;
    }

    public void Hurt(int damage, Merc by)
    {
        if (state == S.Dead) return;
        hp -= damage; flinch = 0.35f;
        if (by) Hate(by, GrudgeSeconds);
        DropPrize(Vector3.up * 2f);
        if (state == S.Fetch || state == S.Flee) { state = S.Investigate; timer = 1f; clue = transform.position; }
        if (hp <= 0)
        {
            state = S.Dead; hit.enabled = false; bashing = false;
            if (agent) agent.enabled = false;
            return;
        }
        if (state == S.Sleep) Wake(by);
        else if (by && !Hunting) { target = by; clue = by.transform.position; state = S.Chase; lost = 0f; }
    }

    /// 밀치기. 가벼운 놈은 밀려나 잠깐 허우적대고, 오크는 버틴다.
    /// 큰 소리가 난 곳으로 몰려간다. 자던 놈도 깬다. 상자인 척하는 놈은 꿈쩍도 안 한다.
    public void Alarm(Vector3 at)
    {
        if (type == Mimic || state == S.Dead || state == S.Chase || state == S.Windup || state == S.Recover || state == S.Fetch || state == S.Flee) return;
        if (agent && agent.isOnNavMesh) agent.isStopped = false;
        clue = at; state = S.Investigate; timer = 6f;
    }

    public void Knock(Vector3 dir, Merc by)
    {
        if (state == S.Dead) return;
        if (state == S.Sleep) Wake(by);
        if (prize) { DropPrize(dir.normalized * 3f + Vector3.up * 2f); state = S.Investigate; timer = 2f; clue = transform.position; }   // 밀치면 훔친 것을 떨어뜨린다
        if (Info.shove <= 0f) { flinch = 0.15f; return; }
        dir.y = 0f;
        if (agent && agent.isOnNavMesh) agent.Move(dir.normalized * Info.shove);
        flinch = 0.9f;
        if (state == S.Windup) state = S.Recover;
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (Net.IsHost) { if (state != S.Dead) Think(dt); netPos = transform.position; netYaw = transform.eulerAngles.y; }
        else
        {
            float k = 1f - Mathf.Exp(-14f * dt);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, netPos, k), Quaternion.Euler(0, Mathf.LerpAngle(transform.eulerAngles.y, netYaw, k), 0));
            hit.enabled = state != S.Dead;
        }
        var step = transform.position - lastPos; step.y = 0f; lastPos = transform.position;
        if (dt > 0f) pace = Mathf.Lerp(pace, step.magnitude / dt, 1f - Mathf.Exp(-10f * dt));
        var info = Info; var pos = transform.position;

        if (type == Mimic) AnimateMimic(dt);
        else
        {
            // 상태를 몸으로 보여 준다: 자는 동안 웅크리고, 공격 직전에 무기 든 팔을 치켜들고, 죽으면 눕는다.
            puppet.Animate(pace, dt, state == S.Sleep, state == S.Windup, state == S.Dead);
            if (puppet.Stepped) Sfx.Play(Sfx.Step, pos, type == Orc ? 1f : 0.55f, type == Orc ? 0.6f : 1.3f, type == Orc ? 26f : 18f);
        }

        if (shown != state)
        {
            if (shown == S.Sleep && state != S.Dead) Sfx.Play(type == Mimic ? Sfx.Chomp : Sfx.Screech, pos, 1f, info.voice, 32f);
            else if (state == S.Chase && (shown == S.Patrol || shown == S.Investigate)) Sfx.Play(Sfx.Growl, pos, 1f, info.voice, 28f);
            else if (state == S.Windup) Sfx.Play(type == Mimic ? Sfx.Chomp : Sfx.Whoosh, pos, 0.9f, info.voice);
            else if (state == S.Dead) Sfx.Play(Sfx.Thud, pos, 1f, info.voice);
            shown = state;
        }
        if (bashing)
        {
            bashBeat -= dt;
            if (bashBeat <= 0f) { bashBeat = 0.45f; Sfx.Play(Sfx.Bash, pos + transform.forward, 1f, info.voice + 0.3f, 28f); }
        }
        voiceTimer -= dt;
        if (voiceTimer <= 0f && type != Mimic && state != S.Dead)
        {
            // 자는 놈은 낮게 코를 골고, 도는 놈은 가끔 웅얼거린다. 귀 기울이면 미리 알 수 있다.
            if (state == S.Sleep) { voiceTimer = 3.2f; Sfx.Play(Sfx.Snore, pos, 0.35f, Sfx.Snore == Sfx.Mutter ? 0.55f : info.voice > 1f ? 1.25f : 0.8f, 9f); }
            else { voiceTimer = Random.Range(5f, 11f); if (!Hunting) Sfx.Play(Sfx.Mutter, pos, 0.6f, info.voice, 16f); }
        }
        if (use) use.kind = state == S.Sleep ? Interactable.ChestKind : -1;

        var me = Game.I.local;
        if (me && me.alive && Hunting)
        {
            float near = Vector3.Distance(me.transform.position, pos);
            if (near < 16f) Sfx.Danger = Mathf.Max(Sfx.Danger, 1f - near / 22f);
        }
    }

    private void AnimateMimic(float dt)
    {
        float lid;
        if (state == S.Dead) lid = 100f;
        else if (state == S.Sleep) lid = Mathf.Max(0f, Mathf.Sin(Time.time * 0.9f + id * 2.1f) - 0.93f) * 90f;   // 아주 가끔 숨을 쉰다
        else if (state == S.Windup) lid = 80f;
        else lid = Mathf.Abs(Mathf.Sin(Time.time * 13f)) * 45f;
        box.lid.localRotation = Quaternion.Slerp(box.lid.localRotation, Quaternion.Euler(-lid, 0, 0), 18f * dt);
        bool moving = pace > 0.4f && IsAwake;
        float before = Mathf.Sin(hop);
        if (moving) hop += dt * 10f; else hop = 0f;
        float height = moving ? Mathf.Abs(Mathf.Sin(hop)) * 0.3f : 0f;
        if (moving && before * Mathf.Sin(hop) < 0f) Sfx.Play(Sfx.Thud, transform.position, 0.7f, 1.6f, 18f);
        box.root.transform.localPosition = Vector3.up * height;
        box.root.transform.localRotation = Quaternion.Euler(state == S.Dead ? -25f : moving ? 12f : 0f, 0, state == S.Dead ? 20f : 0f);
    }

    private void Think(float dt)
    {
        if ((Frozen && !thaw) || !agent || !agent.isOnNavMesh) return;
        var k = Info;
        if (flinch > 0f) { flinch -= dt; agent.isStopped = true; bashing = false; return; }

        if (state == S.Sleep)
        {
            agent.isStopped = true;
            if (type == Mimic) return;
            foreach (var m in Game.I.mercs.Values)
            {
                if (!m.alive) continue;
                float d = Vector3.Distance(m.transform.position, transform.position);
                bool loud = (m.noise == 2 && d < WakeSprint) || (m.noise == 1 && d < WakeWalk);
                if (loud || (m.torchLit && Sees(m, WakeTorch, true, out _))) { Wake(m); break; }
            }
            return;
        }

        bool thief = state == S.Fetch || state == S.Flee;
        Merc seen = null; float seenDist = float.MaxValue;
        if (!thief) foreach (var m in Game.I.mercs.Values)
        {
            if (!m.alive || (m == shun && Time.time < shunUntil) || !Wants(m)) continue;
            float range = Hunting ? SeeChasing : m.torchLit ? SeeTorch : m.crouch || m.prone ? SeeCrouched : SeeDark;
            notice.TryGetValue(m, out float sure);
            if (!Sees(m, range, Hunting, out float d)) { if (sure > 0f) notice[m] = Mathf.Max(0f, sure - dt); continue; }
            // 쫓는 중이거나 숨은 곳을 들킨 것이면 바로, 아니면 자세에 따라 뜸을 들인 뒤에 알아챈다.
            if (!Hunting && !m.Hidden)
            {
                notice[m] = sure += dt;
                if (sure < (m.prone ? NoticeProne : m.crouch ? NoticeCrouch : NoticeStand)) continue;
            }
            notice[m] = 0f;
            if (d < seenDist) { seen = m; seenDist = d; }
        }
        if (seen)
        {
            target = seen; clue = seen.transform.position; lost = 0f;
            if (!Hunting) state = S.Chase;
        }
        else if (state == S.Chase)
        {
            lost += dt;
            if (lost > GiveUpSeconds || !target || !target.alive) { state = S.Investigate; timer = 3f; }
        }
        // 고블린: 돌아다니든 쫓든, 표시된 장물이 보이면 사람은 내버려 두고 그쪽으로 간다.
        if (type == Goblin && !prize && (state == S.Patrol || state == S.Chase || state == S.Investigate))
        {
            var dropped = SpotDropped();
            if (dropped) { want = dropped; state = S.Fetch; thief = true; target = null; }
        }
        if (!Hunting && !thief)
            foreach (var m in Game.I.mercs.Values)
            {
                float r = !m.alive ? 0f : m.noise == 2 ? HearSprint : m.noise == 1 ? HearWalk : 0f;
                if (r > 0f && Vector3.Distance(m.transform.position, transform.position) < r) { clue = m.transform.position; state = S.Investigate; timer = 3f; }
            }

        // 닫힌 문 앞에서는 멈춰서 두드린다. 쫓는 중이면 부수는 소리가 난다.
        bashing = false;
        var door = state == S.Windup || state == S.Recover ? null : Door.Blocking(transform.position, transform.forward);
        if (door)
        {
            agent.isStopped = true; bashing = Hunting; bash += dt;
            if (bash >= (Hunting ? k.bash : 1.0f)) { door.Set(true, transform.position); bash = 0f; }
            return;
        }
        bash = 0f;

        // 쫓고는 있는데 닿지 못해 제자리에서 못 때리는 시간이 길어지면 포기한다. (높은 데 올라갔거나 길이 없을 때)
        if (Hunting)
        {
            bool stuck = state != S.Chase || agent.velocity.sqrMagnitude < 0.2f;
            stall = stuck ? stall + dt : Mathf.Max(0f, stall - dt * 2f);
            if (stall > StallSeconds)
            {
                shun = target; shunUntil = Time.time + ShunSeconds; stall = 0f; target = null;
                state = S.Patrol; if (type != Mimic) NextPatrol();
            }
        }
        else stall = 0f;

        switch (state)
        {
            case S.Patrol:
                if (type == Mimic) { state = S.Sleep; agent.isStopped = true; break; }   // 그 자리에 다시 상자인 척 앉는다
                agent.isStopped = false; agent.speed = k.patrolSpeed;
                if (!agent.pathPending && agent.remainingDistance < 0.8f) NextPatrol();
                break;
            case S.Investigate:
                agent.isStopped = false; agent.speed = (k.patrolSpeed + k.chaseSpeed) / 2;
                agent.SetDestination(clue);
                // 다 왔거나, 더 갈 수 없는 곳이라 멈춰 섰으면 잠깐 두리번거리다 돌아간다.
                if (!agent.pathPending && (agent.remainingDistance < 1.2f || agent.velocity.sqrMagnitude < 0.05f))
                {
                    transform.Rotate(0, 90f * dt, 0);
                    timer -= dt;
                    if (timer <= 0f) { state = S.Patrol; if (type != Mimic) NextPatrol(); }
                }
                break;
            case S.Chase:
                agent.isStopped = false; agent.speed = k.chaseSpeed;
                agent.SetDestination(clue);
                if (seen && Vector3.Distance(transform.position, seen.transform.position) < AttackRange) { state = S.Windup; timer = k.windup; }
                break;
            case S.Windup:
                agent.isStopped = true;
                if (target) Face(target.transform.position, dt);
                timer -= dt;
                if (timer > 0f) break;
                // 예고 동작 동안 물러나거나 엄폐물 뒤로 가면 빗나간다.
                if (target && target.alive && Vector3.Distance(transform.position, target.transform.position) < HitRange &&
                    !Physics.Linecast(transform.position + Vector3.up * k.height * 0.8f, target.Chest, World.SolidMask))
                {
                    var away = target.transform.position - transform.position; away.y = 0f;
                    Game.I.DamageMerc(target, k.damage, away.normalized * k.punch + Vector3.up * (2f + k.punch * 0.35f));
                    stall = 0f;
                }
                state = S.Recover; timer = k.recover;
                break;
            case S.Recover:
                agent.isStopped = true;
                timer -= dt;
                if (timer <= 0f) { state = S.Chase; lost = 0f; }
                break;
            case S.Fetch:
                // 누가 먼저 집었거나 없어졌으면 그만둔다.
                if (!want || want.state != Loot.St.World || want.thief) { want = null; state = S.Investigate; timer = 2f; clue = transform.position; break; }
                agent.isStopped = false; agent.speed = k.chaseSpeed;
                agent.SetDestination(want.transform.position);
                var gap = want.transform.position - transform.position; gap.y = 0f;
                if (gap.magnitude < 1.1f)
                {
                    prize = want; want = null; prize.Seize(this);
                    // 던전 가장 깊은 방(입구에서 가장 먼 방)으로 가져간다.
                    Vector3 den = transform.position; float far = -1f;
                    foreach (var p in World.PatrolPoints) { float d = Vector3.Distance(p, World.Entrance); if (d > far) { far = d; den = p; } }
                    clue = den; state = S.Flee;
                    agent.SetDestination(den);
                }
                break;
            case S.Flee:
                if (!prize) { state = S.Patrol; NextPatrol(); break; }
                agent.isStopped = false; agent.speed = k.chaseSpeed;
                if (!agent.pathPending && agent.remainingDistance < 1f)
                {
                    // 다 왔다. 훔친 것을 내려놓고 그 옆에서 잔다.
                    prize.Untag();
                    DropPrize(Vector3.zero);
                    state = S.Sleep; agent.isStopped = true;
                }
                break;
        }
    }

    private void Face(Vector3 point, float dt)
    {
        var to = point - transform.position; to.y = 0f;
        if (to.sqrMagnitude > 0.01f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 540f * dt);
    }
}
