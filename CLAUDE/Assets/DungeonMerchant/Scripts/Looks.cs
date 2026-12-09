using UnityEngine;

/// 화면 효과. 내 눈(카메라)에 붙는다. 수치는 Resources/Data/config.csv의 fx.* 값이다.
public class Fx : MonoBehaviour
{
    private static readonly float Threshold = Data.F("fx.bloom_threshold"), BloomPower = Data.F("fx.bloom_power");
    private static readonly float VignetteTown = Data.F("fx.vignette_town"), VignetteDungeon = Data.F("fx.vignette_dungeon");
    private static readonly float Grain = Data.F("fx.grain_power"), Saturation = Data.F("fx.saturation_mult");
    private static readonly float ExposureTown = Data.F("fx.exposure_town_mult"), ExposureDungeon = Data.F("fx.exposure_dungeon_mult");
    private static readonly Color TintTown = Data.C("fx.tint_town_hex"), TintDungeon = Data.C("fx.tint_dungeon_hex");

    private Material mat;
    private readonly RenderTexture[] levels = new RenderTexture[4];

    private void Awake()
    {
        var shader = Resources.Load<Shader>("Fx");
        if (shader && shader.isSupported) mat = new Material(shader);
        GetComponent<Camera>().allowHDR = false;  // 한도를 넘겨 계산하면 햇빛 받은 마을 전체가 번져서 하얗게 날아간다
    }

    private void OnRenderImage(RenderTexture src, RenderTexture dst)
    {
        if (!mat) { Graphics.Blit(src, dst); return; }
        bool dungeon = Game.I && Game.I.InDungeon;
        mat.SetFloat("_Threshold", Threshold); mat.SetFloat("_BloomPower", BloomPower);
        mat.SetFloat("_Vignette", dungeon ? VignetteDungeon : VignetteTown);
        mat.SetFloat("_Grain", Grain); mat.SetFloat("_Saturation", Saturation);
        mat.SetFloat("_Exposure", dungeon ? ExposureDungeon : ExposureTown);
        mat.SetColor("_Tint", dungeon ? TintDungeon : TintTown);
        mat.SetFloat("_Gamma", 1f / Options.Brightness);

        int w = src.width / 2, h = src.height / 2;
        for (int i = 0; i < levels.Length; i++)
        {
            levels[i] = RenderTexture.GetTemporary(Mathf.Max(w, 1), Mathf.Max(h, 1), 0, src.format);
            levels[i].filterMode = FilterMode.Bilinear;
            if (i == 0) Graphics.Blit(src, levels[0], mat, 0); else Graphics.Blit(levels[i - 1], levels[i], mat, 1);
            w /= 2; h /= 2;
        }
        for (int i = levels.Length - 1; i > 0; i--) Graphics.Blit(levels[i], levels[i - 1], mat, 2);
        mat.SetTexture("_Bloom", levels[0]);
        Graphics.Blit(src, dst, mat, 3);
        foreach (var t in levels) RenderTexture.ReleaseTemporary(t);
    }
}

/// 벽 횃불의 불. 일렁이고, 멀어지면 꺼서 부담을 줄인다. 수치는 config.csv의 light.wall_torch_* 값이다.
public class Flame : MonoBehaviour
{
    public static readonly float Range = Data.F("light.wall_torch_range_m"), Power = Data.F("light.wall_torch_power");
    public static readonly Color Fire = new Color(1f, 0.62f, 0.28f);

    private static Material bright, dim, ember;
    private static Material Make(Color color, float power, float round)
    {
        var shader = Resources.Load<Shader>("Glow");
        var m = new Material(shader ? shader : Shader.Find("Sprites/Default"));
        m.SetColor("_Color", color); m.SetFloat("_Power", power); m.SetFloat("_Round", round);
        return m;
    }
    private static Material Bright => bright ? bright : bright = Make(Color.white, 2.4f, 1f);
    private static Material Dim => dim ? dim : dim = Make(Color.white, 0.5f, 1f);
    public static Material Ember => ember ? ember : ember = Make(new Color(1f, 0.55f, 0.2f), 1.6f, 0f);

    private Light lamp; private float seed;

    /// 벽에 걸린 켜진 횃불의 불 부분.
    public static void Create(Transform parent, Vector3 pos)
    {
        var go = new GameObject("벽 횃불 불");
        go.transform.SetParent(parent, true); go.transform.position = pos;
        var core = World.Box(go.transform, "불씨", pos, new Vector3(0.1f, 0.14f, 0.1f), Fire, false);
        var rend = core.GetComponent<Renderer>(); rend.sharedMaterial = Ember; rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Sparks(go.transform, pos + Vector3.up * 0.06f, 0.2f);
        var f = go.AddComponent<Flame>();
        f.seed = Random.value * 100f;
        f.lamp = go.AddComponent<Light>();
        f.lamp.type = LightType.Point; f.lamp.color = Fire; f.lamp.range = Range; f.lamp.intensity = Power;
        f.lamp.shadows = LightShadows.None; f.lamp.shadowBias = 0.03f; f.lamp.shadowNearPlane = 0.15f;
    }

    private void Update()
    {
        var me = Game.I ? Game.I.local : null;
        float far = me ? Vector3.Distance(me.transform.position, transform.position) : 0f;
        lamp.enabled = far < 20f;
        // 가까운 불만 그림자를 만든다. 벽 너머로 빛이 새지 않게 하려는 것.
        lamp.shadows = far < 9f ? LightShadows.Hard : LightShadows.None;
        lamp.intensity = Power * (0.8f + 0.4f * Mathf.PerlinNoise(Time.time * 6f, seed));
    }

    /// 위로 피어오르는 불꽃 알갱이.
    public static ParticleSystem Sparks(Transform parent, Vector3 pos, float size)
    {
        var go = new GameObject("불꽃");
        go.transform.SetParent(parent, true); go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.45f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.1f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.6f, size);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.72f, 0.3f, 0.55f), new Color(1f, 0.38f, 0.1f, 0.55f));
        main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 60;
        var emission = ps.emission; emission.rateOverTime = 45f;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Sphere; shape.radius = size * 0.2f;
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f); vel.y = new ParticleSystem.MinMaxCurve(0.3f, 0.6f); vel.z = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
        var shrink = ps.sizeOverLifetime; shrink.enabled = true; shrink.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.1f));
        var rend = go.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = Bright; rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; rend.receiveShadows = false;
        return ps;
    }

    /// 횃불 빛에 떠다니는 먼지. 들고 있는 사람 둘레에만 있다.
    public static GameObject Dust(Transform parent)
    {
        var go = new GameObject("먼지");
        go.transform.SetParent(parent, false); go.transform.localPosition = Vector3.up * 1.5f;
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true; main.prewarm = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(5f, 8f); main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.03f);
        main.startColor = new Color(1f, 0.82f, 0.6f, 1f);
        main.simulationSpace = ParticleSystemSimulationSpace.World; main.maxParticles = 260;
        var emission = ps.emission; emission.rateOverTime = 36f;
        var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(9f, 2.6f, 9f);
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f); vel.y = new ParticleSystem.MinMaxCurve(-0.03f, 0.04f); vel.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);
        var fade = ps.colorOverLifetime; fade.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
        fade.color = g;
        var rend = go.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = Dim; rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; rend.receiveShadows = false;
        go.SetActive(false);
        return go;
    }
}
