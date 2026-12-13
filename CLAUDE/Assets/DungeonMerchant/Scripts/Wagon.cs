using UnityEngine;

/// 짐마차. 뒤쪽 경사로로 올라가 물건을 쌓고, 레버를 당기면 경사로가 접혀 뒷벽이 된다.
/// 귀환할 때 짐칸 안에 남아 있는 물건만 상점 재고가 된다.
public sealed class Wagon : MonoBehaviour
{
    public const float BedTop = 0.6f, RampLength = 2.2f, FoldSeconds = 1.2f;
    public static readonly float Capacity = Data.F("wagon.capacity_kg");
    public static readonly float Scale = Data.F("wagon.size_mult"), HalfWidth = 1.2f * Scale, HalfLength = 1.8f * Scale;
    public bool closed;
    private float fold;            // 0 = 내려온 경사로, 1 = 접힌 뒷벽
    private Rigidbody rampBody;
    private float openAngle;

    public static Wagon Create(Transform parent, Vector3 pos)
    {
        var root = new GameObject("짐마차");
        root.transform.SetParent(parent, false);
        root.transform.position = pos;
        var w = root.AddComponent<Wagon>();
        var wood = new Color(0.42f, 0.30f, 0.18f); var dark = new Color(0.25f, 0.18f, 0.12f);
        var t = root.transform;
        World.Box(t, "짐칸 바닥", pos + new Vector3(0, BedTop - 0.1f, 0), new Vector3(HalfWidth * 2, 0.2f, HalfLength * 2), wood);
        World.Box(t, "왼쪽 난간", pos + new Vector3(-HalfWidth - 0.05f, BedTop + 0.35f, 0), new Vector3(0.1f, 0.7f, HalfLength * 2), dark);
        World.Box(t, "오른쪽 난간", pos + new Vector3(HalfWidth + 0.05f, BedTop + 0.35f, 0), new Vector3(0.1f, 0.7f, HalfLength * 2), dark);
        World.Box(t, "앞 난간", pos + new Vector3(0, BedTop + 0.35f, -HalfLength - 0.05f), new Vector3(HalfWidth * 2 + 0.2f, 0.7f, 0.1f), dark);
        for (int i = 0; i < 4; i++)
            World.Box(t, "바퀴", pos + new Vector3((i % 2 == 0 ? -1 : 1) * (HalfWidth + 0.2f), 0.4f, (i < 2 ? -1 : 1) * 1.1f * Scale), new Vector3(0.15f, 0.8f, 0.8f), dark, false);
        World.Box(t, "끌채", pos + new Vector3(0, 0.45f, -HalfLength - 1.2f), new Vector3(0.15f, 0.12f, 2.2f), dark, false);

        var lever = World.Box(t, "출발 레버", pos + new Vector3(-HalfWidth - 0.6f, 0.65f, -HalfLength + 0.2f), new Vector3(0.22f, 1.3f, 0.22f), new Color(0.75f, 0.15f, 0.12f));
        var use = lever.AddComponent<Interactable>();
        use.kind = Interactable.Lever; use.label = "출발 레버"; use.prompt = "E  레버를 당겨 마을로 귀환";

        var pivot = new GameObject("경사로");
        pivot.transform.SetParent(t, false);
        pivot.transform.position = pos + new Vector3(0, BedTop, HalfLength);
        World.Box(pivot.transform, "경사로 판", pivot.transform.position + new Vector3(0, -0.05f, RampLength / 2), new Vector3(HalfWidth * 2, 0.1f, RampLength), wood);
        w.rampBody = pivot.AddComponent<Rigidbody>();
        w.rampBody.isKinematic = true;
        w.openAngle = Mathf.Asin(BedTop / RampLength) * Mathf.Rad2Deg;
        pivot.transform.localRotation = Quaternion.Euler(w.openAngle, 0, 0);
        return w;
    }

    public void ResetOpen()
    {
        closed = false; fold = 0f;
        rampBody.transform.localRotation = Quaternion.Euler(openAngle, 0, 0);
    }

    private void FixedUpdate()
    {
        float target = closed ? 1f : 0f;
        if (Mathf.Approximately(fold, target)) return;
        fold = Mathf.MoveTowards(fold, target, Time.fixedDeltaTime / FoldSeconds);
        // 물리로 밀어 올려야 경사로에 걸친 물건이 짐칸 안으로 밀리거나 튕겨 나간다.
        rampBody.MoveRotation(transform.rotation * Quaternion.Euler(Mathf.Lerp(openAngle, -90f, fold), 0, 0));
    }

    /// 짐칸에 실린 장물의 무게 합.
    public float Load()
    {
        float kg = 0f;
        foreach (var l in Game.I.loot.Values) if (l.state == Loot.St.World && Contains(l.transform.position)) kg += l.Info.weight;
        return kg;
    }

    /// 짐칸 난간 안쪽에 놓여 있는가.
    public bool Contains(Vector3 worldPos)
    {
        var p = transform.InverseTransformPoint(worldPos);
        return Mathf.Abs(p.x) < HalfWidth + 0.05f && Mathf.Abs(p.z) < HalfLength + 0.05f && p.y > BedTop - 0.1f && p.y < BedTop + 3f;
    }
}

/// E로 쓰는 시설과 장치.
public sealed class Interactable : MonoBehaviour
{
    public const int Tavern = 0, Board = 1, Shop = 2, Guild = 3, Recruit = 4, Lever = 10, DoorKind = 11, ChestKind = 12;   // Recruit: 마차 옆에 선 용병. id는 종족*2 + 여성(1)
    public int kind, id;   // kind가 음수면 더는 쓸 수 없는 것
    public string label, prompt;
}
