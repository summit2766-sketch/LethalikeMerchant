using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class Cart : MonoBehaviour
{
    // Local +Z is the front. Both the bed's top and the gate hinge are 0.70 m above ground.
    const float Deck = .70f, Side = 1.04f, End = 1.41f, GateLength = 1.30f;
    const float OpenAngle = -122f, Reach = 2.85f;
    const int Oak = 0x795038, Dark = 0x43302A, Pale = 0xAE7B48, Iron = 0x515866,
        Gold = 0xD9AF59, Steel = 0xB8C4C5, Red = 0x833A40, Teal = 0x346D71,
        Paper = 0xDEC995, Jewel = 0x4CC0A2;

    static readonly string[] Names = { "봉인된 공물궤", "순례자의 성배", "부장용 장검", "가죽 장정 성서", "의식용 왕관", "봉헌 항아리", "문장 방패" };
    readonly Dictionary<int, Material> palette = new Dictionary<int, Material>();
    readonly List<Mesh> meshes = new List<Mesh>();
    readonly int[] held = { -1, -1, -1, -1 };
    readonly Vector3[] destinations = new Vector3[4];
    readonly Quaternion[] handOffsets = new Quaternion[4], orientations = new Quaternion[4];
    readonly float[] userTurns = new float[4];
    readonly RaycastHit[] hits = new RaycastHit[48];
    readonly Dictionary<Rigidbody,int> itemLookup = new Dictionary<Rigidbody,int>();
    Rigidbody[] bodies = Array.Empty<Rigidbody>();
    int[] kinds = Array.Empty<int>();
    Transform root, wagon;
    Rigidbody gate;
    bool authority;
    float settledFor;

    public Transform[] Items { get; private set; } = Array.Empty<Transform>();
    public bool Closing { get; private set; }
    public bool ReadyToLeave
    {
        get
        {
            if (!Closing || RampAngle < 0 || settledFor < 1.15f) return false;
            // A piece lifted by the gate may still be falling across the rim.
            // Stop waiting if a wedged pile continues to jitter.
            if (settledFor < 3f)
                foreach (var rb in bodies)
                    if (OverBed(rb) && rb.linearVelocity.sqrMagnitude > .36f) return false;
            return true;
        }
    }
    public float RampAngle { get; private set; } = OpenAngle;

    public void Setup(Vector3 origin, Vector3[] lootSpawns, int seed, bool authority)
    {
        Clear();
        this.authority = authority;
        root = new GameObject("원정 화물").transform;
        root.SetParent(transform, false);
        wagon = new GameObject("길드 짐마차").transform;
        wagon.SetParent(root, false);
        wagon.position = origin;
        BuildWagon();

        var rng = new System.Random(seed);
        int first = rng.Next(Names.Length);
        Items = new Transform[lootSpawns.Length];
        bodies = new Rigidbody[Items.Length];
        kinds = new int[Items.Length];
        for (int i = 0; i < Items.Length; ++i)
        {
            int kind = (first + i) % Names.Length;
            kinds[i] = kind;
            var obj = new GameObject(Names[kind]);
            Transform t = obj.transform;
            t.SetParent(root, false);
            float groundOffset = BuildLoot(t, kind);
            t.SetPositionAndRotation(lootSpawns[i] + Vector3.up * (groundOffset + .025f),
                Quaternion.Euler(0, rng.Next(360), 0));
            var rb = obj.AddComponent<Rigidbody>();
            rb.mass = kind == 0 ? 5f : (kind == 5 ? 2.5f : 1.2f);
            rb.angularDamping = .55f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.isKinematic = !authority;
            rb.collisionDetectionMode = authority ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.ContinuousSpeculative;
            Items[i] = t;
            bodies[i] = rb;
            itemLookup.Add(rb,i);
        }
        Physics.SyncTransforms();
    }

    public void Clear()
    {
        if (root)
        {
            root.gameObject.SetActive(false);
            Destroy(root.gameObject);
        }
        foreach (var mesh in meshes) if (mesh) Destroy(mesh);
        meshes.Clear();
        itemLookup.Clear();
        Items = Array.Empty<Transform>();
        bodies = Array.Empty<Rigidbody>();
        kinds = Array.Empty<int>();
        for (int i = 0; i < held.Length; ++i) held[i] = -1;
        root = wagon = null;
        gate = null;
        Closing = false;
        RampAngle = OpenAngle;
        settledFor = 0;
    }

    void OnDestroy()
    {
        Clear();
        foreach (var m in palette.Values) if (m) Destroy(m);
    }

    Material Finish(int color)
    {
        if (palette.TryGetValue(color, out var existing)) return existing;
        var m = new Material(Resources.Load<Material>("GuildSurface"));
        m.name = "마차 재료 " + color.ToString("X6");
        m.color = new Color32((byte)(color >> 16), (byte)(color >> 8), (byte)color, 255);
        bool metal = color == Iron || color == Gold || color == Steel;
        m.SetFloat("_Metallic", metal ? .28f : .02f);
        m.SetFloat("_Glossiness", metal ? .56f : .20f);
        palette.Add(color, m);
        return m;
    }

    Transform Piece(Transform parent, string name, Vector3 at, Vector3 size, int color,
        PrimitiveType shape = PrimitiveType.Cube)
    {
        var obj = GameObject.CreatePrimitive(shape);
        obj.name = name;
        var collider = obj.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        var t = obj.transform;
        t.SetParent(parent, false);
        t.localPosition = at;
        t.localScale = size;
        obj.GetComponent<Renderer>().sharedMaterial = Finish(color);
        return t;
    }

    static Vector3 V(float x,float y,float z) => new Vector3(x,y,z);
    static void Box(Transform t, Vector3 center, Vector3 size)
    {
        var c = t.gameObject.AddComponent<BoxCollider>();
        c.center = center;
        c.size = size;
    }

    void BuildWagon()
    {
        Box(wagon, V(0,Deck-.095f,0), V(2*Side,.19f,2*End));
        for (int i = 0; i < 8; ++i)
            Piece(wagon,"짐칸 바닥 널",V((i-3.5f)*.26f,Deck-.055f,0),V(.254f,.11f,End*2),i%3==0 ? Pale : Oak);
        for (int k = 0; k < 2; ++k)
        {
            float sign = k*2-1;
            Box(wagon,V(sign*Side,Deck+.52f,0),V(.12f,1.04f,End*2));
            for (int j = 0; j < 4; ++j)
                Piece(wagon,"옆판",V(sign*Side,Deck+.13f+j*.26f,0),V(.12f,.252f,End*2),j%2==0 ? Oak : Pale);
            for (int j = -1; j <= 1; ++j)
            {
                Piece(wagon,"모서리 쇠띠",V(sign*(Side+.072f),Deck+.5f,j*(End-.09f)),V(.055f,1.11f,.105f),Iron);
                for (int rivet = 0; rivet < 2; ++rivet)
                    Piece(wagon,"황동 징",V(sign*(Side+.107f),Deck+.12f+rivet*.77f,j*(End-.09f)),V(.04f,.06f,.06f),Gold);
            }
            for (int j = -1; j <= 1; j+=2) Wheel(sign*(Side+.19f),j*.90f);
            var shaft = Piece(wagon,"견인채",V(sign*.64f,.53f,End+.61f),V(.12f,.12f,1.46f),Dark);
            shaft.localRotation = Quaternion.Euler(-6,0,0);
            Box(wagon,shaft.localPosition,V(.14f,.18f,1.46f));
        }
        Box(wagon,V(0,Deck+.52f,End),V(Side*2,1.04f,.12f));
        for (int j = 0; j < 4; ++j)
            Piece(wagon,"앞판",V(0,Deck+.13f+j*.26f,End),V(Side*2,.252f,.12f),j%2==0 ? Oak : Pale);
        Piece(wagon,"길드 깃천",V(0,Deck+.61f,End+.075f),V(.42f,.70f,.025f),Teal);
        var badge = Piece(wagon,"황동 문장",V(0,Deck+.63f,End+.096f),V(.16f,.16f,.018f),Gold);
        badge.localRotation = Quaternion.Euler(0,0,45);

        var hinge = new GameObject("접이식 후면 경사로").transform;
        hinge.SetParent(wagon,false);
        hinge.localPosition = V(0,Deck,-End);
        hinge.localRotation = Quaternion.Euler(OpenAngle,0,0);
        Box(hinge,V(0,GateLength/2,0),V(2*Side-.065f,GateLength,.09f));
        for (int i=0;i<8;++i)
            Piece(hinge,"뒷문 널",V((i-3.5f)*.25f,GateLength/2,0),V(.245f,GateLength,.088f),i%3==0 ? Pale : Oak);
        for(int j=0;j<2;++j)
            Piece(hinge,"경첩",V((j*2-1)*.68f,GateLength*.44f,-.054f),V(.10f,GateLength*.85f,.028f),Iron);
        gate = hinge.gameObject.AddComponent<Rigidbody>();
        gate.isKinematic = true;
        gate.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
    }

    void Wheel(float x, float z)
    {
        const int segments = 12;
        const float radius = .45f;
        var hub = new GameObject("쇠테 바퀴").transform;
        hub.SetParent(wagon,false);
        hub.localPosition = V(x,radius,z);
        for(int j=0;j<segments;++j)
        {
            float theta=j*360f/segments;
            var rotation=Quaternion.Euler(theta,0,0);
            var rim=Piece(hub,"쇠테",rotation*Vector3.up*(radius-.035f),V(.165f,.082f,.230f),Iron);
            rim.localRotation=rotation;
        }
        for(int j=0;j<4;++j)
            Piece(hub,"바퀴살",Vector3.zero,V(.095f,.81f,.070f),Pale).localRotation=Quaternion.Euler(22.5f+j*45f,0,0);
        Piece(hub,"차축 마개",Vector3.zero,V(.21f,.115f,.21f),Gold,PrimitiveType.Cylinder).localRotation=Quaternion.Euler(0,0,90);
        // A narrow convex wheel keeps cargo from catching between decorative spokes.
        var drum=Piece(hub,"바퀴 몸체",Vector3.zero,V(.90f,.085f,.90f),Dark,PrimitiveType.Cylinder);
        drum.localRotation=Quaternion.Euler(0,0,90);
        var hull=drum.gameObject.AddComponent<MeshCollider>();
        hull.sharedMesh=drum.GetComponent<MeshFilter>().sharedMesh;
        hull.convex=true;
        drum.GetComponent<Renderer>().enabled=false;
    }

    // Revolve a cross-section, with the return path around the lip defining a visible hollow interior.
    Mesh Vessel(Transform parent,string name,int color,params Vector2[] profile)
    {
        const int sides=12;
        var vertices=new Vector3[profile.Length*sides];
        var triangles=new int[(profile.Length-1)*sides*6];
        int index=0;
        for(int row=0;row<profile.Length;++row)
        for(int i=0;i<sides;++i)
        {
            float a=2*Mathf.PI*i/sides;
            int p=row*sides+i, q=row*sides+(i+1)%sides;
            vertices[p]=V(Mathf.Cos(a)*profile[row].x, profile[row].y, Mathf.Sin(a)*profile[row].x);
            if(row==profile.Length-1) continue;
            triangles[index++]=p; triangles[index++]=p+sides; triangles[index++]=q;
            triangles[index++]=q; triangles[index++]=p+sides; triangles[index++]=q+sides;
        }
        var mesh=new Mesh { name=name,vertices=vertices,triangles=triangles };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        meshes.Add(mesh);
        var obj=new GameObject(name);
        obj.transform.SetParent(parent,false);
        obj.AddComponent<MeshFilter>().sharedMesh=mesh;
        obj.AddComponent<MeshRenderer>().sharedMaterial=Finish(color);
        return mesh;
    }

    static Vector2 P(float radius,float height) => new Vector2(radius,height);

    static void Hull(Transform t,Mesh mesh)
    {
        var hull=t.gameObject.AddComponent<MeshCollider>();
        hull.sharedMesh=mesh;
        hull.convex=true;
    }

    float BuildLoot(Transform t,int kind)
    {
        switch(kind)
        {
            case 0:
                Box(t,Vector3.zero,V(1.02f,.68f,1.28f));
                Piece(t,"널 상자",Vector3.zero,V(1.02f,.64f,1.28f),Oak);
                Piece(t,"뚜껑",V(0,.28f,0),V(1.06f,.115f,1.30f),Pale);
                for(int j=-1;j<=1;j+=2)
                {
                    Piece(t,"쇠띠",V(0,.012f,j*.40f),V(1.04f,.66f,.10f),Iron);
                    Piece(t,"금속 손잡이",V(j*.53f,.03f,0),V(.06f,.075f,.27f),Gold);
                }
                Piece(t,"왕실 봉인",V(0,.13f,-.652f),V(.21f,.24f,.048f),Gold);
                return .34f;
            case 1:
                Hull(t,Vessel(t,"성배",Gold,P(0,-.28f),P(.17f,-.28f),P(.18f,-.25f),P(.055f,-.19f),
                    P(.047f,-.035f),P(.10f,.005f),P(.22f,.17f),P(.23f,.28f),P(.195f,.28f),P(.16f,.16f),P(0,.06f)));
                Piece(t,"줄기 보석",V(0,-.06f,0),V(.15f,.085f,.15f),Jewel,PrimitiveType.Sphere);
                return .28f;
            case 2:
                Box(t,V(0,0,.19f),V(.145f,.045f,1.26f));
                Box(t,V(0,0,-.63f),V(.085f,.075f,.37f));
                Box(t,V(0,0,-.84f),V(.145f,.10f,.125f));
                Box(t,V(0,0,-.45f),V(.49f,.085f,.08f));
                Piece(t,"칼날",V(0,0,.19f),V(.145f,.045f,1.26f),Steel);
                Piece(t,"칼등",V(0,.024f,.11f),V(.045f,.022f,1.08f),Iron);
                Piece(t,"칼자루",V(0,0,-.63f),V(.085f,.075f,.37f),Dark);
                Piece(t,"가로막이",V(0,0,-.44f),V(.48f,.078f,.084f),Gold);
                Piece(t,"자루 끝",V(0,0,-.84f),V(.145f,.10f,.125f),Gold,PrimitiveType.Sphere);
                return .045f;
            case 3:
                Box(t,Vector3.zero,V(.55f,.18f,.76f));
                Piece(t,"양피지",Vector3.zero,V(.51f,.145f,.71f),Paper);
                for(int j=-1;j<=1;j+=2)
                    Piece(t,"가죽 표지",V(0,j*.079f,0),V(.55f,.024f,.76f),Red);
                Piece(t,"등가죽",V(-.259f,0,0),V(.035f,.17f,.76f),Dark);
                Piece(t,"책 잠금쇠",V(.22f,.013f,0),V(.12f,.172f,.088f),Gold);
                Piece(t,"금박 장식",V(0,.095f,0),V(.17f,.009f,.17f),Gold).localRotation=Quaternion.Euler(0,45,0);
                return .09f;
            case 4:
                Hull(t,Vessel(t,"관 테",Gold,P(.27f,-.17f),P(.32f,-.17f),P(.34f,-.12f),P(.32f,.045f),
                    P(.30f,.075f),P(.274f,.05f),P(.27f,-.17f)));
                for(int j=0;j<6;++j)
                {
                    var rot=Quaternion.Euler(0,j*60,0);
                    var point=Piece(t,"백합 장식",rot*V(0,.08f,.29f),V(.105f,.19f,.045f),Gold);
                    point.localRotation=rot*Quaternion.Euler(0,0,30);
                    Box(point,Vector3.zero,Vector3.one);
                    Piece(t,"유색 보석",rot*V(0,-.06f,.32f),V(.068f,.09f,.056f),j%2==0?Jewel:Red,PrimitiveType.Sphere);
                }
                return .17f;
            case 5:
                Hull(t,Vessel(t,"유약 항아리",Teal,P(0,-.48f),P(.20f,-.48f),P(.23f,-.44f),P(.385f,-.10f),
                    P(.37f,.14f),P(.21f,.33f),P(.16f,.37f),P(.19f,.46f),P(.155f,.47f),P(.13f,.39f),P(0,.32f)));
                Vessel(t,"금실 띠",Gold,P(.385f,-.09f),P(.388f,-.073f),P(.387f,-.045f),P(.383f,-.031f));
                return .48f;
            default:
                Box(t,V(0,0,-.13f),V(.88f,.13f,.75f));
                Box(t,V(0,-.094f,-.06f),V(.07f,.10f,.29f));
                Piece(t,"방패판",V(0,0,-.12f),V(.88f,.13f,.76f),Teal);
                var tip=Piece(t,"아래 방패판",V(0,0,.24f),V(.53f,.128f,.53f),Teal);
                tip.localRotation=Quaternion.Euler(0,45,0);
                Box(tip,Vector3.zero,Vector3.one);
                Piece(t,"테두리",V(0,0,-.50f),V(.90f,.14f,.065f),Gold);
                Piece(t,"문장",V(0,.076f,-.08f),V(.22f,.034f,.22f),Gold).localRotation=Quaternion.Euler(0,45,0);
                Piece(t,"손잡이",V(0,-.094f,-.06f),V(.07f,.10f,.29f),Dark);
                return .14f;
        }
    }

    int Pointed(Vector3 eye, Vector3 dir)
    {
        if (!root || dir.sqrMagnitude < .001f) return -1;
        int n=Physics.RaycastNonAlloc(eye,dir.normalized,hits,Reach,~0,QueryTriggerInteraction.Ignore);
        float nearest=float.PositiveInfinity;
        int item=-1;
        for(int i=0;i<n;++i)
        {
            if(hits[i].distance>=nearest) continue;
            nearest=hits[i].distance;
            var rb=hits[i].rigidbody;
            item=rb && itemLookup.TryGetValue(rb,out int found) ? found : -1;
        }
        return item;
    }

    public bool IsHolding(int player) => HeldItem(player)>=0;
    public int HeldItem(int player) => (uint)player<held.Length ? held[player] : -1;
    public void SyncHeld(int player,int item)
    {
        if(!authority && (uint)player<held.Length) held[player]=(uint)item<bodies.Length ? item : -1;
    }

    public string Prompt(int player,Vector3 eye,Vector3 dir)
    {
        if(IsHolding(player)) return Names[kinds[held[player]]];
        if(Closing) return "";
        int item=Pointed(eye,dir);
        return item<0 || Array.IndexOf(held,item)>=0 ? "" : Names[kinds[item]];
    }

    public bool TryGrab(int player,Vector3 eye,Vector3 direction)
    {
        if(!authority || Closing || (uint)player>=held.Length || IsHolding(player)) return false;
        int item=Pointed(eye,direction);
        if(item<0 || Array.IndexOf(held,item)>=0) return false;
        held[player]=item;
        var rb=bodies[item];
        rb.useGravity=false;
        rb.WakeUp();
        userTurns[player]=0;
        var look=Quaternion.LookRotation(direction);
        handOffsets[player]=Quaternion.Inverse(look)*rb.rotation;
        orientations[player]=rb.rotation;
        destinations[player]=rb.position;
        return true;
    }

    public void Release(int player)
    {
        if(!authority || !IsHolding(player)) return;
        var rb=bodies[held[player]];
        rb.useGravity=true;
        rb.WakeUp();
        held[player]=-1;
    }

    public void Hold(int player,Vector3 eye,Quaternion aim,float turn)
    {
        if(!authority || !IsHolding(player)) return;
        var rb=bodies[held[player]];
        if((rb.position-eye).sqrMagnitude>14f)
        {
            Release(player);
            return;
        }
        userTurns[player]=Mathf.Repeat(userTurns[player]+turn,360);
        orientations[player]=aim*Quaternion.AngleAxis(userTurns[player],Vector3.up)*handOffsets[player];
        destinations[player]=eye+aim*V(0,-.18f,1.75f);
    }

    public bool BeginClose()
    {
        if(!authority || !gate || Closing) return false;
        for(int i=0;i<held.Length;++i) Release(i);
        Closing=true;
        return true;
    }

    public bool Near(Vector3 pos)
    {
        if(!wagon) return false;
        Vector3 p=wagon.InverseTransformPoint(pos);
        return Mathf.Abs(p.y)<3f && p.x*p.x+p.z*p.z<=4.8f*4.8f;
    }

    void FixedUpdate()
    {
        if(!authority || !root) return;
        if(Closing)
        {
            if(RampAngle<0)
            {
                RampAngle=Mathf.MoveTowards(RampAngle,0,62f*Time.fixedDeltaTime);
                gate.MoveRotation(wagon.rotation*Quaternion.Euler(RampAngle,0,0));
            }
            else settledFor+=Time.fixedDeltaTime;
        }
        for(int player=0;player<held.Length;++player)
        {
            if(!IsHolding(player)) continue;
            var rb=bodies[held[player]];
            var desiredVelocity=Vector3.ClampMagnitude((destinations[player]-rb.position)*11f,7f);
            rb.AddForce(Vector3.ClampMagnitude((desiredVelocity-rb.linearVelocity)*17f,58f),ForceMode.Acceleration);
            var delta=orientations[player]*Quaternion.Inverse(rb.rotation);
            delta.ToAngleAxis(out float angle,out Vector3 axis);
            if(angle>180f) angle-=360f;
            var targetSpin=axis* Mathf.Clamp(angle*Mathf.Deg2Rad*9f,-7f,7f);
            rb.AddTorque(Vector3.ClampMagnitude((targetSpin-rb.angularVelocity)*13f,50f),ForceMode.Acceleration);
        }
    }

    public void SyncRamp(float angle)
    {
        if(authority || !gate) return;
        RampAngle=Mathf.Clamp(angle,OpenAngle,0);
        Closing=RampAngle>OpenAngle+.01f;
        gate.rotation=wagon.rotation*Quaternion.Euler(RampAngle,0,0);
    }

    public void ApplyItem(int index,Vector3 pos,Quaternion rotation)
    {
        if(authority || (uint)index>=bodies.Length) return;
        var rb=bodies[index];
        rb.position=pos;
        rb.rotation=rotation;
    }

    bool OverBed(Rigidbody rb)
    {
        var p = wagon.InverseTransformPoint(rb.worldCenterOfMass);
        return Mathf.Abs(p.x)<Side && Mathf.Abs(p.z)<End && p.y>=Deck-.045f;
    }

    public string[] Cargo()
    {
        if(!wagon) return Array.Empty<string>();
        var names=new List<string>();
        for(int i=0;i<bodies.Length;++i)
        {
            if(Array.IndexOf(held,i)<0 && OverBed(bodies[i]))
                names.Add(Names[kinds[i]]);
        }
        return names.ToArray();
    }
}
