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

    static readonly string[] Names = { "봉인된 공물궤", "순례자의 성배", "부장용 장검", "가죽 장정 성서", "의식용 왕관", "봉헌 항아리", "문장 방패", "치유 약병", "서약의 금가면" };
    readonly Dictionary<int, Material> palette = new Dictionary<int, Material>();
    readonly List<Mesh> meshes = new List<Mesh>();
    readonly int[] held = { -1, -1, -1, -1 };
    // The selected item still owns its belt slot while it is visible in the hand.
    readonly int[] belt = new int[16], selected = new int[4];
    readonly float[] useStarted = new float[4];
    readonly Collider[] clearance = new Collider[24];
    static readonly Vector3[] ItemHalfSize = {
        V(.54f,.35f,.66f), V(.235f,.28f,.235f), V(.25f,.055f,.91f),
        V(.28f,.10f,.39f), V(.35f,.18f,.35f), V(.39f,.48f,.39f), V(.45f,.15f,.53f), V(.17f,.26f,.17f), V(.27f,.11f,.32f)
    };
    readonly Vector3[] destinations = new Vector3[4];
    readonly Quaternion[] handOffsets = new Quaternion[4], orientations = new Quaternion[4];
    readonly float[] userTurns = new float[4];
    readonly RaycastHit[] hits = new RaycastHit[48];
    readonly Dictionary<Rigidbody,int> itemLookup = new Dictionary<Rigidbody,int>();
    Rigidbody[] bodies = Array.Empty<Rigidbody>();
    int[] kinds = Array.Empty<int>();
    bool[] consumed = Array.Empty<bool>();
    Transform root, wagon;
    Rigidbody gate;
    bool authority;
    float settledFor;
    sealed class Coffer
    {
        public Transform hinge;
        public Collider seal;
        public bool open;
        public float angle;
    }
    struct Flight
    {
        public int thrower;
        public bool active, clearedThrower, hitSomeone;
        public float until, speed, lastImpact;
        public Vector3 previous;
    }
    Coffer[] coffers=Array.Empty<Coffer>();
    Flight[] flights=Array.Empty<Flight>();
    readonly Dictionary<Collider,int> locks=new Dictionary<Collider,int>();
    readonly Queue<(Vector3 position,string cue)> noises=new Queue<(Vector3,string)>();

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
                    if (rb.gameObject.activeSelf && OverBed(rb) && rb.linearVelocity.sqrMagnitude > .36f) return false;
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
        Items = new Transform[lootSpawns.Length];
        bodies = new Rigidbody[Items.Length];
        kinds = new int[Items.Length];
        consumed = new bool[Items.Length];
        flights=new Flight[Items.Length];
        coffers=new Coffer[Items.Length];
        bool[] sealedItems=Distribute(lootSpawns,origin,rng);
        for (int i = 0; i < Items.Length; ++i)
        {
            int kind=kinds[i];
            var obj = new GameObject(Names[kind]);
            Transform t = obj.transform;
            t.SetParent(root, false);
            float groundOffset = BuildLoot(t, kind);
            bool inCoffer=sealedItems[i];
            float yaw=inCoffer ? (kind==2 ? 90 : 0) : rng.Next(360);
            t.SetPositionAndRotation(lootSpawns[i]+Vector3.up*(groundOffset+(inCoffer?.115f:.025f)),Quaternion.Euler(0,yaw,0));
            var rb = obj.AddComponent<Rigidbody>();
            rb.mass = kind == 0 ? 5f : (kind == 5 ? 2.5f : 1.2f);
            rb.angularDamping = .55f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.isKinematic = !authority;
            rb.collisionDetectionMode = authority ? CollisionDetectionMode.ContinuousDynamic : CollisionDetectionMode.ContinuousSpeculative;
            Items[i] = t;
            bodies[i] = rb;
            itemLookup.Add(rb,i);
            if(authority)
            {
                var contact=obj.AddComponent<LootImpact>();
                contact.cart=this;
                contact.index=i;
            }
            if(inCoffer)
            {
                coffers[i]=BuildCoffer(i,lootSpawns[i]);
                obj.SetActive(false);
            }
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
        consumed = Array.Empty<bool>();
        coffers=Array.Empty<Coffer>();
        flights=Array.Empty<Flight>();
        locks.Clear();
        noises.Clear();
        for (int i = 0; i < held.Length; ++i) held[i] = -1;
        Array.Fill(belt,-1);
        Array.Clear(selected,0,selected.Length);
        Array.Fill(useStarted,float.NegativeInfinity);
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

    bool[] Distribute(Vector3[] sites,Vector3 origin,System.Random rng)
    {
        // Every complete set contains all eight ordinary goods; the mask replaces a duplicate in a deep chamber.
        int[] set={0,1,2,3,4,5,6,7};
        for(int i=0;i<kinds.Length;i++)
        {
            int slot=i%set.Length;
            if(slot==0) for(int j=set.Length-1;j>0;j--)
            {
                int k=rng.Next(j+1);
                int swap=set[k]; set[k]=set[j]; set[j]=swap;
            }
            kinds[i]=set[slot];
        }
        bool[] sealedItems=new bool[sites.Length];
        var candidates=new List<int>();
        var deep=new List<int>();
        for(int i=1;i<sites.Length;i++)
        {
            float depth=sites[i].z-origin.z;
            if(depth<14) continue;
            // Early boxes, books and first-aid vials can still be collected directly.
            if(i<8 && (kinds[i]==0 || kinds[i]==3 || kinds[i]==7)) continue;
            candidates.Add(i);
            if(i>=8 && depth>=48) deep.Add(i);
        }
        int remaining=sites.Length/4;
        if(deep.Count>0)
        {
            int vault=deep[rng.Next(deep.Count)];
            kinds[vault]=8;
            sealedItems[vault]=true;
            remaining--;
            candidates.Remove(vault);
        }
        while(remaining-->0 && candidates.Count>0)
        {
            int n=rng.Next(candidates.Count);
            sealedItems[candidates[n]]=true;
            candidates.RemoveAt(n);
        }
        return sealedItems;
    }

    Coffer BuildCoffer(int index,Vector3 surface)
    {
        var chest=new GameObject("쇠테 유물함").transform;
        chest.SetParent(root,false);
        chest.position=surface;
        // A shallow front and hinged overhanging fascia leave a clear reach from the front after opening.
        Piece(chest,"떡갈나무 바닥",V(0,.045f,0),V(2.04f,.09f,1.54f),Dark);
        Box(chest,V(0,.045f,0),V(2.04f,.09f,1.54f));
        for(int s=-1;s<=1;s+=2)
        {
            Piece(chest,"쇠테 옆판",V(s*.985f,.57f,0),V(.07f,1.06f,1.53f),Oak);
            Box(chest,V(s*.985f,.57f,0),V(.07f,1.06f,1.53f));
        }
        Piece(chest,"뒤판",V(0,.58f,.735f),V(2.04f,1.10f,.07f),Dark);
        Box(chest,V(0,.58f,.735f),V(2.04f,1.10f,.07f));
        Piece(chest,"앞턱",V(0,.11f,-.735f),V(2.04f,.20f,.07f),Oak);
        Box(chest,V(0,.11f,-.735f),V(2.04f,.20f,.07f));
        var hinge=new GameObject("뚜껑 경첩").transform;
        hinge.SetParent(chest,false);
        hinge.localPosition=V(0,1.17f,.75f);
        Piece(hinge,"떡갈나무 덮개",V(0,0,-.75f),V(2.08f,.12f,1.56f),Pale);
        Piece(hinge,"물결 앞면",V(0,-.48f,-1.51f),V(2.06f,.92f,.065f),Oak);
        for(int s=-1;s<=1;s+=2)
        {
            Piece(hinge,"경첩 띠",V(s*.72f,.078f,-.75f),V(.10f,.035f,1.53f),Iron);
            Piece(hinge,"쇠 띠",V(s*.72f,-.48f,-1.56f),V(.10f,.90f,.03f),Iron);
        }
        Piece(hinge,"마름모 걸쇠",V(0,-.42f,-1.57f),V(.24f,.24f,.035f),Gold).localRotation=Quaternion.Euler(0,0,45);
        Piece(hinge,"납 인장",V(0,-.48f,-1.60f),V(.11f,.13f,.035f),Red);
        var lid=chest.gameObject.AddComponent<BoxCollider>();
        lid.center=V(0,.61f,0);
        lid.size=V(2.10f,1.23f,1.60f);
        // All solid sides are valid interaction targets when approaching around the plinth.
        foreach(var c in chest.GetComponents<BoxCollider>()) locks.Add(c,index);
        return new Coffer{hinge=hinge,seal=lid};
    }

    bool Sealed(int i) => coffers[i]!=null && !coffers[i].open;
    public bool CacheOpen(int index) => (uint)index<coffers.Length && coffers[index]!=null && coffers[index].open;

    public int ClosedCache(Vector3 eye,Vector3 dir)
    {
        if(Closing || !root || dir.sqrMagnitude<.01f) return -1;
        if(!Physics.Raycast(eye,dir,out var hit,Reach,~0,QueryTriggerInteraction.Ignore)) return -1;
        return locks.TryGetValue(hit.collider,out int i) && Sealed(i) ? i : -1;
    }

    public void OpenCache(int index)
    {
        if((uint)index>=coffers.Length || !Sealed(index)) return;
        var box=coffers[index];
        box.open=true;
        box.seal.enabled=false;
        var body=bodies[index];
        if(!consumed[index]) body.gameObject.SetActive(true);
        if(authority) noises.Enqueue((box.hinge.position,"chest"));
    }

    void LateUpdate()
    {
        foreach(var box in coffers)
        {
            if(box==null || !box.open || box.angle>=108) continue;
            box.angle=Mathf.MoveTowards(box.angle,108,190*Time.deltaTime);
            box.hinge.localRotation=Quaternion.Euler(box.angle,0,0);
        }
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

    void Mask(Transform t)
    {
        // Six tapered strips run down the hammered face. Two open panels make the eyes legible from either side.
        float[] across={-1f,-.79f,-.26f,0,.26f,.79f,1f};
        float[] z={-.29f,-.15f,-.06f,.085f,.24f,.30f};
        float[] width={.19f,.258f,.25f,.215f,.135f,.045f};
        var points=new Vector3[across.Length*z.Length];
        var triangles=new List<int>();
        for(int row=0;row<z.Length;row++) for(int col=0;col<across.Length;col++)
        {
            float x=across[col];
            float rise=(1-Mathf.Abs(x))*(row==2 || row==3 ? .13f : .065f);
            int a=row*across.Length+col;
            points[a]=V(x*width[row],rise,z[row]);
            if(row+1==z.Length || col+1==across.Length || (row==1&&(col==1||col==4))) continue;
            int b=a+across.Length;
            triangles.AddRange(new[]{a,b,a+1,a+1,b,b+1});
        }
        var mesh=new Mesh{name="서약 가면의 망치 자국",vertices=points,triangles=triangles.ToArray()};
        mesh.RecalculateNormals(); mesh.RecalculateBounds(); meshes.Add(mesh);
        t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
        t.gameObject.AddComponent<MeshRenderer>().sharedMaterial=Finish(Gold);
        Hull(t,mesh);
        for(int side=-1;side<=1;side+=2)
        {
            var brow=Piece(t,"상아 눈썹",V(side*.132f,.061f,-.154f),V(.16f,.028f,.026f),Paper);
            brow.localRotation=Quaternion.Euler(0,side*12,side*-10);
            Piece(t,"해진 끈",V(side*.243f,.012f,-.015f),V(.057f,.023f,.14f),Red);
        }
        Piece(t,"이마의 서약석",V(0,.086f,-.212f),V(.069f,.038f,.081f),Jewel).localRotation=Quaternion.Euler(0,45,0);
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
            case 7:
                Hull(t,Vessel(t,"붉은 약병",0xB72C41,P(0,-.24f),P(.11f,-.24f),P(.16f,-.17f),
                    P(.16f,-.025f),P(.08f,.07f),P(.065f,.14f),P(.081f,.155f),P(.080f,.18f),P(0,.18f)));
                Piece(t,"밀랍 마개",V(0,.192f,0),V(.125f,.035f,.125f),Pale,PrimitiveType.Cylinder);
                Vessel(t,"연금술사 금테",Gold,P(.163f,-.125f),P(.163f,-.108f));
                Piece(t,"약초 표식",V(0,-.058f,-.162f),V(.088f,.098f,.016f),Paper);
                return .24f;
            case 8:
                Mask(t);
                return .02f;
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
    public int ActiveSlot(int player) => (uint)player<4 ? selected[player] : -1;
    public int SlotItem(int player,int slot) => (uint)player<4 && slot>0 && slot<4 ? belt[player*4+slot] : -1;
    public string ItemName(int item) => (uint)item<kinds.Length ? Names[kinds[item]] : "";
    public bool CanBelt(int item) => (uint)item<kinds.Length && !Consumed(item) && kinds[item]!=0 && kinds[item]!=5;
    public bool IsBulky(int item) => (uint)item<kinds.Length && (kinds[item]==0 || kinds[item]==5);
    public string HeldUse(int player)
    {
        int item=HeldItem(player);
        if(item<0) return "";
        switch(kinds[item])
        {
            case 2: return "sword";
            case 6: return "shield";
            case 7: return "potion";
            default: return "";
        }
    }

    public bool Consumed(int item) => (uint)item<consumed.Length && consumed[item];

    public bool Drink(int player)
    {
        if(!authority || Closing || HeldUse(player)!="potion") return false;
        int item=held[player];
        Release(player);
        consumed[item]=true;
        bodies[item].gameObject.SetActive(false);
        return true;
    }

    public bool CanStow(int player) => IsHolding(player) && ActiveSlot(player)>0 && SlotItem(player,selected[player])==held[player];

    void HideHeld(int player)
    {
        int item=held[player];
        held[player]=-1;
        var rb=bodies[item];
        rb.linearVelocity=rb.angularVelocity=Vector3.zero;
        rb.gameObject.SetActive(false);
    }

    public bool Stow(int player)
    {
        if(!authority || Closing || !CanStow(player)) return false;
        HideHeld(player);
        selected[player]=0;
        return true;
    }

    static Quaternion HandOffset(int kind)
    {
        if (kind==2) return Quaternion.Euler(-36,-12,10);
        if (kind==6) return Quaternion.Euler(83,15,-10);
        return Quaternion.identity;
    }

    static Vector3 HandPoint(int kind)
    {
        if(kind==2) return V(.34f,-.12f,1.18f);
        if(kind==6) return V(.34f,-.27f,.97f);
        return V(0,-.18f,1.75f);
    }

    // Reject a draw that would materialize the object through a door, wall or wagon side.
    bool ClearForDraw(int player,int item,Vector3 eye,Vector3 pos,Quaternion rotation)
    {
        Vector3 reach=pos-eye;
        int crossed=Physics.RaycastNonAlloc(eye,reach.normalized,hits,reach.magnitude,~0,QueryTriggerInteraction.Ignore);
        if(crossed==hits.Length) return false;
        for(int i=0;i<crossed;i++) if(BlocksDraw(hits[i].collider,player)) return false;
        int overlaps=Physics.OverlapBoxNonAlloc(pos,ItemHalfSize[kinds[item]],clearance,rotation,~0,QueryTriggerInteraction.Ignore);
        if(overlaps==clearance.Length) return false;
        for(int i=0;i<overlaps;i++) if(BlocksDraw(clearance[i],player)) return false;
        return true;
    }

    bool BlocksDraw(Collider c,int player)
    {
        return c && !(c is CharacterController) && (held[player]<0 || c.attachedRigidbody!=bodies[held[player]]);
    }

    public bool SelectSlot(int player,int slot,Vector3 eye,Quaternion aim)
    {
        if(!authority || Closing || (uint)player>=4 || (uint)slot>=4) return false;
        int carried=held[player], target=SlotItem(player,slot);
        if(selected[player]==slot && target==carried) return true;
        if(carried>=0 && !CanStow(player)) return false;
        Quaternion rotation=Quaternion.identity;
        Vector3 point=eye;
        if(target>=0)
        {
            int kind=kinds[target];
            rotation=aim*HandOffset(kind);
            point=eye+aim*HandPoint(kind);
            if(!ClearForDraw(player,target,eye,point,rotation)) return false;
        }
        if(carried>=0) HideHeld(player);
        selected[player]=slot;
        if(target>=0)
        {
            WakeAt(target,point,rotation);
            TakeInHand(player,target,aim);
        }
        return true;
    }

    void WakeAt(int item,Vector3 pos,Quaternion rotation)
    {
        var rb=bodies[item];
        rb.transform.SetPositionAndRotation(pos,rotation);
        rb.gameObject.SetActive(true);
        rb.position=pos;
        rb.rotation=rotation;
        rb.linearVelocity=rb.angularVelocity=Vector3.zero;
        rb.useGravity=true;
        rb.WakeUp();
    }

    public void Spill(int player,Vector3 feet)
    {
        if(!authority || (uint)player>=4) return;
        Release(player);
        for(int slot=1;slot<=3;slot++)
        {
            int item=SlotItem(player,slot);
            if(item<0) continue;
            belt[player*4+slot]=-1;
            Vector3 position=feet+Vector3.up*(.24f+slot*.23f);
            // Scatter where there is room; in a tight recess the pieces fall in place.
            for(int attempt=0;attempt<8;attempt++)
            {
                Vector3 outward=Quaternion.Euler(0,slot*120+attempt*45,0)*Vector3.forward*.82f;
                Vector3 candidate=feet+outward+Vector3.up*(ItemHalfSize[kinds[item]].y+.14f);
                if(!ClearForDraw(player,item,feet+Vector3.up*.45f,candidate,Quaternion.identity)) continue;
                position=candidate;
                break;
            }
            WakeAt(item,position,Quaternion.identity);
        }
        selected[player]=0;
    }

    public void SyncHeld(int player,int item)
    {
        if(!authority && (uint)player<held.Length) held[player]=(uint)item<bodies.Length && !Consumed(item) ? item : -1;
    }

    public void SyncConsumed(int item,bool value)
    {
        if(authority || (uint)item>=consumed.Length || !value || consumed[item]) return;
        consumed[item]=true;
        for(int player=0;player<held.Length;player++)
            if(held[player]==item) held[player]=-1;
        for(int i=0;i<belt.Length;i++)
            if(belt[i]==item) belt[i]=-1;
        bodies[item].gameObject.SetActive(false);
    }

    public void SyncBelt(int player,int slot,int[] ids)
    {
        if(authority || (uint)player>=4 || ids==null || ids.Length!=4) return;
        selected[player]=Mathf.Clamp(slot,-1,3);
        for(int i=1;i<=3;i++) belt[player*4+i]=CanBelt(ids[i]) ? ids[i] : -1;
        // Clients also receive a complete belt on late join, before the next world transform update.
        for(int item=0;item<bodies.Length;item++)
        {
            bool visible=!Sealed(item) && !consumed[item] && (Array.IndexOf(belt,item)<0 || Array.IndexOf(held,item)>=0);
            if(Items[item].gameObject.activeSelf!=visible) Items[item].gameObject.SetActive(visible);
        }
    }

    int AvailableItem(Vector3 eye,Vector3 dir)
    {
        int item=Pointed(eye,dir);
        return item<0 || Sealed(item) || Consumed(item) || Array.IndexOf(held,item)>=0 || Array.IndexOf(belt,item)>=0 ? -1 : item;
    }

    bool PickupFits(int player,int item,out int slot)
    {
        slot=-1;
        int free=0;
        for(int i=1;i<=3;i++)
        {
            if(SlotItem(player,i)>=0) continue;
            free++;
            if(slot<0 || i==selected[player]) slot=i;
        }
        if(!IsBulky(item)) return free>0;
        // Bulky goods occupy both hands. They use the whole carrying allowance while physically held.
        slot=-1;
        return free==3;
    }

    public bool NoPickupSpace(int player,Vector3 eye,Vector3 dir)
    {
        if((uint)player>=4 || Closing || IsHolding(player)) return false;
        int item=AvailableItem(eye,dir);
        return item>=0 && !PickupFits(player,item,out _);
    }

    public string Prompt(int player,Vector3 eye,Vector3 dir)
    {
        if(IsHolding(player)) return Names[kinds[held[player]]];
        if(Closing) return "";
        return ItemName(AvailableItem(eye,dir));
    }

    public bool TryGrab(int player,Vector3 eye,Vector3 direction)
    {
        if(!authority || Closing || (uint)player>=held.Length || IsHolding(player)) return false;
        int item=AvailableItem(eye,direction);
        if(item<0 || !PickupFits(player,item,out int slot)) return false;
        selected[player]=slot;
        if(slot>0) belt[player*4+slot]=item;
        TakeInHand(player,item,Quaternion.LookRotation(direction));
        return true;
    }

    void TakeInHand(int player,int item,Quaternion look)
    {
        flights[item].active=false;
        held[player]=item;
        var rb=bodies[item];
        rb.useGravity=false;
        rb.WakeUp();
        userTurns[player]=0;
        useStarted[player]=float.NegativeInfinity;
        int kind=kinds[item];
        handOffsets[player]=kind==2 || kind==6 ? HandOffset(kind) : Quaternion.Inverse(look)*rb.rotation;
        orientations[player]=rb.rotation;
        destinations[player]=rb.position;
    }

    public void Release(int player)
    {
        if(!authority || !IsHolding(player)) return;
        var rb=bodies[held[player]];
        rb.useGravity=true;
        rb.WakeUp();
        if(selected[player]>0) belt[player*4+selected[player]]=-1;
        if(selected[player]<0) selected[player]=0;
        held[player]=-1;
    }

    public bool Toss(int player,Vector3 direction)
    {
        if(!authority || Closing || !IsHolding(player) || direction.sqrMagnitude<.01f) return false;
        int item=held[player];
        var rb=bodies[item];
        Release(player);
        rb.linearVelocity=direction.normalized*(IsBulky(item)?6.2f:9.2f)+Vector3.up*1.1f;
        rb.angularVelocity=Vector3.Cross(Vector3.up,direction.normalized)*3.4f;
        flights[item]=new Flight{active=true,thrower=player,previous=rb.worldCenterOfMass,
            speed=rb.linearVelocity.magnitude,until=Time.time+5f,lastImpact=float.NegativeInfinity};
        return true;
    }

    internal void Impact(int item,Vector3 point,float speed)
    {
        if(!authority || (uint)item>=flights.Length || !flights[item].active || speed<1.65f) return;
        if(Time.time-flights[item].lastImpact<.25f) return;
        flights[item].lastImpact=Time.time;
        noises.Enqueue((point,"slam"));
    }

    bool Unobstructed(Vector3 start,Vector3 point,Rigidbody projectile)
    {
        Vector3 delta=point-start;
        if(delta.sqrMagnitude<.0001f) return true;
        int n=Physics.RaycastNonAlloc(start,delta.normalized,hits,delta.magnitude,~0,QueryTriggerInteraction.Ignore);
        if(n==hits.Length) return false;
        for(int i=0;i<n;i++) if(hits[i].rigidbody!=projectile && !(hits[i].collider is CharacterController)) return false;
        return true;
    }

    int FirstBody(int item,Flight flight,Vector3 now,Vector3[] feet,bool[] active,float[] eyes)
    {
        Vector3 travel=now-flight.previous;
        Vector3 horizontal=V(travel.x,0,travel.z);
        float reach=IsBulky(item) && kinds[item]==0 ? .80f : .64f;
        float best=float.PositiveInfinity;
        int first=-1;
        for(int id=0;id<4;id++)
        {
            if(!active[id] || (id==flight.thrower && !flight.clearedThrower)) continue;
            float top=eyes!=null ? eyes[id] : 1.57f;
            float fraction;
            Vector3 toBody=feet[id]-flight.previous;
            if(horizontal.sqrMagnitude>.0001f) fraction=Mathf.Clamp01(Vector3.Dot(toBody,horizontal)/horizontal.sqrMagnitude);
            else fraction=Mathf.Abs(travel.y)>.01f ? Mathf.Clamp01((toBody.y+top*.65f)/travel.y) : 1;
            Vector3 closest=flight.previous+travel*fraction;
            Vector3 spine=feet[id]+Vector3.up*Mathf.Clamp(closest.y-feet[id].y,.32f,top-.08f);
            if((closest-spine).sqrMagnitude>reach*reach || fraction>=best) continue;
            if(!Unobstructed(flight.previous,spine,bodies[item]) || !Unobstructed(closest,spine,bodies[item])) continue;
            best=fraction; first=id;
        }
        return first;
    }

    public void TickThrown(Vector3[] feet,bool[] active,Action<int,string> hit,Action<Vector3,string> noise,float[] eyes=null)
    {
        if(!authority || !root) return;
        for(int item=0;item<flights.Length;item++)
        {
            Flight f=flights[item];
            if(!f.active) continue;
            var rb=bodies[item];
            Vector3 now=rb.worldCenterOfMass;
            float speed=rb.linearVelocity.magnitude;
            if(!f.hitSomeone && IsBulky(item) && Mathf.Max(f.speed,speed)>4.2f)
            {
                int id=FirstBody(item,f,now,feet,active,eyes);
                if(id>=0)
                {
                    f.hitSomeone=true;
                    rb.linearVelocity=rb.linearVelocity*.28f+Vector3.up*.7f;
                    if(Time.time-f.lastImpact>=.25f) { f.lastImpact=Time.time; noises.Enqueue((now,"slam")); }
                    hit?.Invoke(id,ItemName(item));
                    if(item>=flights.Length) break;
                }
            }
            if((now-(feet[f.thrower]+Vector3.up)).sqrMagnitude>2.4f) f.clearedThrower=true;
            f.previous=now; f.speed=speed;
            f.active=Time.time<f.until && rb.gameObject.activeSelf && !rb.IsSleeping();
            flights[item]=f;
        }
        while(noises.Count>0)
        {
            var next=noises.Dequeue();
            noise?.Invoke(next.position,next.cue);
        }
    }

    public void AnimateUse(int player,string kind)
    {
        if(authority && IsHolding(player) && kind==HeldUse(player) && kind!="")
            useStarted[player]=Time.time;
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
        int kind=kinds[held[player]];
        Quaternion offset=Quaternion.AngleAxis(userTurns[player],Vector3.up)*handOffsets[player];
        Vector3 point=HandPoint(kind);
        float elapsed=Time.time-useStarted[player];
        if(kind==2 && elapsed<.48f)
        {
            float swing=Mathf.Sin(Mathf.PI*elapsed/.48f);
            offset=Quaternion.Euler(28*swing,-72*swing,-22*swing)*offset;
            point+=V(-.55f,.05f,.32f)*swing;
        }
        if(kind==6 && elapsed<.8f)
        {
            float lift=Mathf.Clamp01(elapsed/.09f)*Mathf.Clamp01((.8f-elapsed)/.14f);
            point+=V(-.32f,.21f,-.08f)*lift;
        }
        orientations[player]=aim*offset;
        destinations[player]=eye+aim*point;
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
        if(!rb.gameObject.activeSelf)
        {
            rb.transform.SetPositionAndRotation(pos,rotation);
            return;
        }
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
            if(bodies[i].gameObject.activeSelf && Array.IndexOf(held,i)<0 && Array.IndexOf(belt,i)<0 && OverBed(bodies[i]))
                names.Add(Names[kinds[i]]);
        }
        return names.ToArray();
    }
}
