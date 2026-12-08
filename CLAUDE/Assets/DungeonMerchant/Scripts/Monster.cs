using UnityEngine;
using UnityEngine.AI;

/// 임시 적. 순찰하다가 보거나 들으면 쫓아온다. 호스트만 판단하고 참가자는 위치를 따라 그린다.
public sealed class Monster : MonoBehaviour
{
    public const int Layer = 10;
    public enum S : byte { Patrol, Investigate, Chase, Windup, Recover, Dead }

    public struct Kind
    {
        public string name; public int hp, damage; public float patrolSpeed, chaseSpeed, windup, recover, height, width;
        public Color color;
    }

    public static readonly Kind[] Kinds =
    {
        new Kind { name = "고블린", hp = 3, damage = 2, patrolSpeed = 1.8f, chaseSpeed = 4.6f, windup = 0.45f, recover = 1.2f, height = 1.25f, width = 0.6f, color = new Color(0.35f, 0.55f, 0.25f) },
        new Kind { name = "오크",   hp = 8, damage = 5, patrolSpeed = 1.4f, chaseSpeed = 3.9f, windup = 0.90f, recover = 2.0f, height = 2.30f, width = 1.0f, color = new Color(0.50f, 0.25f, 0.22f) },
    };

    // 감지 거리. 횃불을 들면 멀리서 보이고, 불을 끄고 웅크리면 코앞까지 버틴다.
    public const float SeeTorch = 16f, SeeDark = 7f, SeeCrouched = 3.5f, SeeChasing = 22f, ViewHalfAngle = 55f;
    public const float HearWalk = 5f, HearSprint = 11f, GiveUpSeconds = 4f, AttackRange = 1.7f, HitRange = 2.3f;

    public int id, type, hp; public S state;
    public Vector3 netPos; public float netYaw;
    private NavMeshAgent agent; private Transform body; private Collider hit;
    private Merc target; private Vector3 clue; private float timer, lost, flinch;

    public Kind Info => Kinds[type];
    public Vector3 Head => transform.position + Vector3.up * (Info.height + 0.35f);

    public static Monster Create(int id, int type, Vector3 pos)
    {
        var k = Kinds[type];
        var go = new GameObject(k.name + " " + id);
        if (NavMesh.SamplePosition(pos, out var nav, 4f, NavMesh.AllAreas)) pos = nav.position;
        go.transform.position = pos;
        var m = go.AddComponent<Monster>();
        m.id = id; m.type = type; m.hp = k.hp; m.netPos = pos;
        var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        cap.layer = Layer;
        cap.transform.SetParent(go.transform, false);
        cap.transform.localPosition = Vector3.up * k.height / 2;
        cap.transform.localScale = new Vector3(k.width, k.height / 2, k.width);
        cap.GetComponent<Renderer>().sharedMaterial = World.Mat(k.color);
        m.body = cap.transform; m.hit = cap.GetComponent<Collider>();
        World.Box(cap.transform, "눈", pos + new Vector3(0, k.height * 0.85f, k.width * 0.45f), new Vector3(k.width * 0.6f, 0.1f, 0.12f), new Color(1f, 0.85f, 0.3f), false);
        if (Net.IsHost)
        {
            m.agent = go.AddComponent<NavMeshAgent>();
            m.agent.radius = k.width * 0.45f; m.agent.height = k.height; m.agent.angularSpeed = 540f; m.agent.acceleration = 30f;
            m.agent.stoppingDistance = 0.3f;
            m.NextPatrol();
        }
        return m;
    }

    private void NextPatrol()
    {
        if (World.PatrolPoints.Count == 0 || !agent.isOnNavMesh) return;
        agent.SetDestination(World.PatrolPoints[Random.Range(0, World.PatrolPoints.Count)]);
    }

    private bool CanSee(Merc m, out float dist)
    {
        var eye = transform.position + Vector3.up * Info.height * 0.9f;
        var to = m.Chest - eye; dist = to.magnitude;
        bool hunting = state >= S.Chase;
        float range = hunting ? SeeChasing : m.torchLit ? SeeTorch : m.crouch ? SeeCrouched : SeeDark;
        if (dist > range) return false;
        to.y = 0f;
        if (!hunting && Vector3.Angle(transform.forward, to) > ViewHalfAngle) return false;
        return !Physics.Linecast(eye, m.Chest, 1 << 0, QueryTriggerInteraction.Ignore);
    }

    public void Hurt(int damage, Merc by)
    {
        if (state == S.Dead) return;
        hp -= damage; flinch = 0.35f;
        if (hp <= 0)
        {
            state = S.Dead; hit.enabled = false;
            if (agent) agent.enabled = false;
            return;
        }
        if (by && state < S.Chase) { target = by; clue = by.transform.position; state = S.Chase; lost = 0f; }
    }

    private void Update()
    {
        if (Net.IsHost) { if (state != S.Dead) Think(); netPos = transform.position; netYaw = transform.eulerAngles.y; }
        else
        {
            float k = 1f - Mathf.Exp(-14f * Time.deltaTime);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, netPos, k), Quaternion.Euler(0, Mathf.LerpAngle(transform.eulerAngles.y, netYaw, k), 0));
            hit.enabled = state != S.Dead;
        }
        // 상태를 몸으로 보여 준다: 공격 직전에 몸을 세우고, 죽으면 눕는다.
        float stretch = state == S.Windup ? 1.18f : 1f;
        body.localScale = new Vector3(Info.width, Info.height / 2 * stretch, Info.width);
        body.localRotation = Quaternion.Slerp(body.localRotation, Quaternion.Euler(state == S.Dead ? 90f : 0f, 0, 0), 10f * Time.deltaTime);
        body.localPosition = Vector3.up * (state == S.Dead ? Info.width / 2 : Info.height / 2 * stretch);
    }

    private void Think()
    {
        if (!agent || !agent.isOnNavMesh) return;
        float dt = Time.deltaTime;
        if (flinch > 0f) { flinch -= dt; agent.isStopped = true; return; }

        Merc seen = null; float seenDist = float.MaxValue;
        foreach (var m in Game.I.mercs.Values)
        {
            if (!m.alive) continue;
            if (CanSee(m, out float d) && d < seenDist) { seen = m; seenDist = d; }
        }
        if (seen)
        {
            target = seen; clue = seen.transform.position; lost = 0f;
            if (state < S.Chase) state = S.Chase;
        }
        else if (state == S.Chase)
        {
            lost += dt;
            if (lost > GiveUpSeconds || !target || !target.alive) { state = S.Investigate; timer = 3f; }
        }
        if (state < S.Chase)
            foreach (var m in Game.I.mercs.Values)
            {
                float r = !m.alive ? 0f : m.noise == 2 ? HearSprint : m.noise == 1 ? HearWalk : 0f;
                if (r > 0f && Vector3.Distance(m.transform.position, transform.position) < r) { clue = m.transform.position; state = S.Investigate; timer = 3f; }
            }

        var k = Info;
        switch (state)
        {
            case S.Patrol:
                agent.isStopped = false; agent.speed = k.patrolSpeed;
                if (!agent.pathPending && agent.remainingDistance < 0.8f) NextPatrol();
                break;
            case S.Investigate:
                agent.isStopped = false; agent.speed = (k.patrolSpeed + k.chaseSpeed) / 2;
                agent.SetDestination(clue);
                if (!agent.pathPending && agent.remainingDistance < 1.2f)
                {
                    transform.Rotate(0, 90f * dt, 0);
                    timer -= dt;
                    if (timer <= 0f) { state = S.Patrol; NextPatrol(); }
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
                    !Physics.Linecast(transform.position + Vector3.up * k.height * 0.8f, target.Chest, 1 << 0))
                    Game.I.DamageMerc(target, k.damage);
                state = S.Recover; timer = k.recover;
                break;
            case S.Recover:
                agent.isStopped = true;
                timer -= dt;
                if (timer <= 0f) { state = S.Chase; lost = 0f; }
                break;
        }
    }

    private void Face(Vector3 point, float dt)
    {
        var to = point - transform.position; to.y = 0f;
        if (to.sqrMagnitude > 0.01f) transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), 540f * dt);
    }
}
