using System.Collections.Generic;
using UnityEngine;

/// 무료 3D 모형 묶음(KayKit Dungeon Remastered, CC0)을 불러다 놓는다. 모형은 Resources/Kit 에 있다.
/// 이름이 "Q/"로 시작하면 Quaternius Fantasy Props MegaKit(CC0)의 가구다. Resources/Kit/Q 에 있고 재질마다 색판이 따로다.
/// 겉모습만 맡는다. 부딪히는 범위, 길, 은신 판정은 원래 상자가 그대로 맡는다.
public static class Kit
{
    public enum Fit
    {
        Stretch,   // 자리 크기에 꼭 맞게 늘린다
        Stand,     // 비율을 지킨 채 자리 안에 넣고 바닥에 세운다
        Middle,    // 비율을 지킨 채 자리 한가운데에 넣는다
    }

    private static readonly Dictionary<string, GameObject> models = new Dictionary<string, GameObject>();
    private static readonly Dictionary<string, Material> paints = new Dictionary<string, Material>();
    // 던전 묶음이 아닌 모형이 쓰는 색판(그림 파일). 여기 없는 모형은 던전 묶음의 색판을 쓴다.
    private static readonly Dictionary<string, string> sheets = new Dictionary<string, string>
    {
        { "sword_1handed", "knight_texture" }, { "shield_badge_color", "knight_texture" }, { "spellbook_closed", "mage_texture" },
        { "shield_round", "knight_texture" }, { "shield_square_color", "knight_texture" }, { "shield_spikes_color", "knight_texture" }, { "sword_2handed_color", "knight_texture" },
        { "axe_2handed", "barbarian_texture" }, { "crossbow_2handed", "rogue_texture" }, { "staff", "mage_texture" },
        { "mug_full", "barbarian_texture" }, { "axe_1handed", "barbarian_texture" }, { "dagger", "rogue_texture" },
    };

    private static GameObject Model(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (models.TryGetValue(name, out var m)) return m;
        m = Resources.Load<GameObject>("Kit/" + name);
        models[name] = m;
        return m;
    }

    /// 색판 그림을 입힌 재질. tint로 전체 색조를 바꿀 수 있다.
    public static Material Paint(string sheet, Color tint)
    {
        string key = sheet + "#" + ColorUtility.ToHtmlStringRGB(tint);
        if (paints.TryGetValue(key, out var m) && m) return m;
        var basis = Resources.Load<Material>("Base");
        m = basis ? new Material(basis) : new Material(Shader.Find("Standard"));
        m.color = tint; m.mainTexture = Resources.Load<Texture2D>(sheet);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
        m.enableInstancing = true;
        paints[key] = m;
        return m;
    }

    public static bool Has(string name) { return !string.IsNullOrEmpty(name) && Model(name); }

    /// 자리(가운데, 크기, 방향)에 모형을 맞춰 놓는다. 모형이 없으면 null.
    /// quarter는 모형을 미리 90도씩 돌려 놓는 횟수, skip은 크기를 잴 때 빼는 조각 이름(뚜껑 같은 것),
    /// drop은 아예 떼어 버릴 조각 이름, only는 그것만 남길 조각 이름이다.
    public static GameObject Put(Transform parent, string name, Vector3 center, Vector3 size, Quaternion rot, Fit fit = Fit.Stand, int quarter = 0, string skip = null, string drop = null, string only = null)
    {
        var model = Model(name);
        if (!model) return null;
        var made = Object.Instantiate(model, Vector3.zero, Quaternion.Euler(0, 90 * quarter, 0) * model.transform.rotation);   // 모형 파일이 가진 세우는 회전은 그대로 둔다
        var paint = Paint("Kit/" + (sheets.TryGetValue(name, out var sheet) ? sheet : "dungeon_texture"), Color.white);
        made.name = name;
        bool any = false; var b = new Bounds();
        foreach (var r in made.GetComponentsInChildren<Renderer>())
        {
            if ((drop != null && r.name.Contains(drop)) || (only != null && !r.name.Contains(only)))
            {
                Object.DestroyImmediate(r.GetComponent<MeshFilter>()); Object.DestroyImmediate(r);
                continue;
            }
            if (name.StartsWith("Q/"))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    string mn = mats[i] ? mats[i].name : "";
                    mats[i] = Paint("Kit/Q/T_Trim_" + (mn.Contains("Metal") ? "Metal" : mn.Contains("Cloth") || mn.Contains("Banner") ? "Cloth" : "Furniture") + "_BaseColor", Color.white);
                }
                r.sharedMaterials = mats;
            }
            else r.sharedMaterial = paint;
            if (skip != null && r.name.Contains(skip)) continue;
            if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
        }
        foreach (var c in made.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        if (!any || b.size.x < 0.0001f || b.size.y < 0.0001f || b.size.z < 0.0001f) { Object.DestroyImmediate(made); return null; }

        var holder = new GameObject("모형 " + name);
        holder.transform.position = b.center;
        made.transform.SetParent(holder.transform, true);
        var ratio = new Vector3(size.x / b.size.x, size.y / b.size.y, size.z / b.size.z);
        float even = Mathf.Min(ratio.x, Mathf.Min(ratio.y, ratio.z));
        holder.transform.localScale = fit == Fit.Stretch ? ratio : Vector3.one * even;
        holder.transform.rotation = rot;
        holder.transform.position = fit == Fit.Stand ? center + rot * Vector3.up * (b.size.y * even - size.y) / 2 : center;
        holder.transform.SetParent(parent, true);
        return holder;
    }

    /// 상자의 겉모습을 모형으로 바꾼다. 상자는 안 보이게만 하고 남겨 둔다.
    public static GameObject Swap(GameObject box, string name, Fit fit = Fit.Stretch, int quarter = 0)
    {
        var t = box.transform;
        var put = Put(t.parent, name, t.position, t.lossyScale, t.rotation, fit, quarter);
        if (put) { var r = box.GetComponent<Renderer>(); if (r) r.enabled = false; }
        return put;
    }
}
