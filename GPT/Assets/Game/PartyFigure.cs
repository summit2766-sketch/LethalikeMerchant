using UnityEngine;

internal sealed class PartyFigure
{
    static readonly Color Iron = new Color(.22f, .23f, .22f);
    static readonly Color Hide = new Color(.23f, .12f, .065f);
    static readonly Color Brass = new Color(.77f, .53f, .22f);
    static readonly Color[] Wool = {
        new Color(.52f,.24f,.16f), new Color(.20f,.38f,.32f),
        new Color(.26f,.34f,.51f), new Color(.51f,.35f,.18f)
    };
    readonly GameObject root, lamp;
    readonly Transform leftLeg, rightLeg;
    Vector3 previous;
    float step;

    public PartyFigure(int id, Transform parent)
    {
        root = new GameObject("인간 용병 " + (id + 1));
        var t = root.transform;
        t.SetParent(parent, false);
        Color cloth = Wool[id];
        Color skin = Color.Lerp(new Color(.78f,.55f,.38f), new Color(.48f,.29f,.18f), id / 3f);
        leftLeg = Limb(t, -.13f);
        rightLeg = Limb(t, .13f);
        Part(t, PrimitiveType.Capsule, "누비옷", new Vector3(0,1.07f,0), new Vector3(.51f,.35f,.35f), cloth);
        Part(t, PrimitiveType.Cylinder, "가죽띠", new Vector3(0,.89f,0), new Vector3(.51f,.037f,.35f), Hide);
        Part(t, PrimitiveType.Cube, "띠쇠", new Vector3(0,.89f,.18f), new Vector3(.09f,.065f,.024f), Brass);
        Part(t, PrimitiveType.Sphere, "모직 어깨망토", new Vector3(0,1.31f,-.01f), new Vector3(.63f,.24f,.40f), Color.Lerp(cloth,Iron,.43f));
        Part(t, PrimitiveType.Sphere, "얼굴", new Vector3(0,1.57f,.015f), new Vector3(.295f,.365f,.29f), skin);
        Part(t, PrimitiveType.Sphere, "모자", new Vector3(0,1.707f,-.012f), new Vector3(.34f,.22f,.33f), cloth);
        Part(t, PrimitiveType.Cylinder, "모자 테", new Vector3(0,1.663f,0), new Vector3(.36f,.023f,.33f), Hide);
        Part(t, PrimitiveType.Sphere, "코", new Vector3(0,1.567f,.156f), new Vector3(.069f,.065f,.068f), skin);
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Part(t, PrimitiveType.Sphere, "눈", new Vector3(sign*.064f,1.595f,.14f), new Vector3(.026f,.022f,.019f), Iron);
            var arm = Part(t, PrimitiveType.Capsule, "소매", new Vector3(sign*.275f,1.12f,.045f),
                new Vector3(.16f,.18f,.175f), cloth);
            arm.localRotation = Quaternion.Euler(-12,0,sign*7);
            Part(t, PrimitiveType.Sphere, "장갑", new Vector3(sign*.30f,.91f,.116f), new Vector3(.13f,.17f,.13f), Hide);
        }
        Part(t, PrimitiveType.Cube, "배낭", new Vector3(0,1.15f,-.222f), new Vector3(.35f,.41f,.16f), Hide);
        lamp = Lantern(t, new Vector3(.30f,.80f,.18f), false);
        root.SetActive(false);
    }

    static Transform Limb(Transform parent, float side)
    {
        var leg = new GameObject("다리").transform;
        leg.SetParent(parent, false);
        leg.localPosition = new Vector3(side,.78f,0);
        Part(leg, PrimitiveType.Capsule, "바지", new Vector3(0,-.27f,0), new Vector3(.194f,.23f,.205f), Iron);
        Part(leg, PrimitiveType.Capsule, "장화", new Vector3(0,-.553f,-.008f), new Vector3(.186f,.15f,.203f), Hide);
        Part(leg, PrimitiveType.Sphere, "신발", new Vector3(0,-.70f,.054f), new Vector3(.21f,.14f,.30f), Hide);
        return leg;
    }

    public static GameObject Lantern(Transform parent, Vector3 pos, bool firstPerson)
    {
        var lantern = new GameObject("기름 등불");
        var t = lantern.transform;
        t.SetParent(parent, false);
        t.localPosition = pos;
        if (firstPerson) t.localScale = Vector3.one * .72f;
        Part(t, PrimitiveType.Cylinder, "윗뚜껑", new Vector3(0,.08f,0), new Vector3(.163f,.022f,.163f), Brass);
        Part(t, PrimitiveType.Cylinder, "받침", new Vector3(0,-.09f,0), new Vector3(.167f,.028f,.167f), Iron);
        Part(t, PrimitiveType.Sphere, "등심", Vector3.zero, new Vector3(.098f,.143f,.098f), new Color(1,.79f,.34f));
        for (int n = 0; n < 4; n++)
        {
            float a = n * Mathf.PI * .5f;
            Part(t, PrimitiveType.Cube, "살대", new Vector3(.06f*Mathf.Cos(a),-.004f,.06f*Mathf.Sin(a)),
                new Vector3(.012f,.17f,.012f), Brass);
        }
        var light = lantern.AddComponent<Light>();
        light.color = new Color(1f,.74f,.45f);
        light.intensity = 2f;
        light.range = 9f;
        return lantern;
    }

    static Transform Part(Transform parent, PrimitiveType primitive, string name, Vector3 position, Vector3 size, Color color)
    {
        var o = GameObject.CreatePrimitive(primitive);
        o.name = name;
        o.transform.SetParent(parent, false);
        o.transform.localPosition = position;
        o.transform.localScale = size;
        var collider = o.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);
        var block = new MaterialPropertyBlock();
        block.SetColor("_Color",color);
        o.GetComponent<Renderer>().SetPropertyBlock(block);
        return o.transform;
    }

    public void Show(bool show)
    {
        if (root == null || root.activeSelf == show) return;
        root.SetActive(show);
        if (show) previous = new Vector3(0,-100,0);
    }

    public void Pose(Vector3 pos, Quaternion aim, float eyeHeight, bool lit)
    {
        var t = root.transform;
        float travel = Vector3.Distance(previous, pos);
        bool teleport = travel > 3;
        t.position = teleport ? pos : Vector3.Lerp(t.position, pos, 1f - Mathf.Exp(-18f * Time.deltaTime));
        t.rotation = Quaternion.Euler(0,aim.eulerAngles.y,0);
        t.localScale = new Vector3(1,Mathf.Lerp(.665f,1,Mathf.InverseLerp(.91f,1.57f,eyeHeight)),1);
        if (!teleport) step += travel * 6f;
        float swing = Mathf.Sin(step) * 15f;
        leftLeg.localRotation = Quaternion.Euler(swing,0,0);
        rightLeg.localRotation = Quaternion.Euler(-swing,0,0);
        lamp.SetActive(lit);
        previous = pos;
    }
}
