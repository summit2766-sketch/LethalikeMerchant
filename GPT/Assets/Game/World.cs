using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class World : MonoBehaviour
{
    // A separate geometry layer lets patrols see the walls without seeing their own models.
    const int Geometry = 27;
    const int Width = 21, Rows = 28;
    const float NavMinZ = 4f;

    public Vector3 CartOrigin { get { return Vector3.zero; } }
    public Vector3 Board = new Vector3(0, 1, 6);
    public Vector3 Appraisal = new Vector3(-6, 1, 0);
    public Vector3 Stall = new Vector3(6, 1, 0);
    public Vector3 Recruit = new Vector3(-6, 1, 6);
    public Vector3[] LootSpawns { get; private set; } = new Vector3[0];
    public Transform[] Guards { get; private set; } = new Transform[0];

    Transform place;
    bool inDungeon;
    readonly Dictionary<int,Material> paints = new Dictionary<int,Material>();
    readonly List<Mesh> shapedMeshes = new List<Mesh>();
    Font signFont;
    AudioClip footfall;
    Patrol[] patrols = new Patrol[0];
    readonly float[] canHitAt = new float[4];
    readonly bool[] walkable = new bool[Width * Rows];
    readonly int[] previous = new int[Width * Rows], queue = new int[Width * Rows];
    static readonly int[] GridSteps = { -1, 1, -Width, Width };

    const int Oak = 0x694733, DarkOak = 0x422F2A, Brass = 0xBA9050, Iron = 0x404955;
    const int Linen = 0xD5BE91, Teal = 0x426D67, Red = 0x934C43;
    const int Slate = 0x5D6370, Stone = 0x868381, Cream = 0xD2B88E;

    class Patrol
    {
        public Transform body;
        public Vector3[] route;
        public int next, quarry = -1;
        public Vector3 step, lastSeen;
        public float nextPlan, searchingUntil;
        public Transform[] legs;
        public AudioSource boots;
        public Vector3 lastDrawn;
        public float pace;
    }

    public Vector3 Spawn(int playerId)
    {
        return new Vector3((playerId % 2 == 0 ? -1f : 1f) * 1.35f, .08f, -4.1f - (playerId / 2) * 1.2f);
    }

    static Color Tint(int rgb)
    {
        return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
    }

    Material Paint(int rgb)
    {
        if (!paints.TryGetValue(rgb, out var material))
        {
            material = new Material(Resources.Load<Material>("GuildSurface"));
            material.color = Tint(rgb);
            material.SetFloat("_Glossiness", .12f);
            paints.Add(rgb, material);
        }
        return material;
    }

    void Begin(string name, bool dungeon, int ambient, int haze)
    {
        if (place) { place.gameObject.SetActive(false); Destroy(place.gameObject); }
        foreach (var mesh in shapedMeshes) Destroy(mesh);
        shapedMeshes.Clear();
        place = new GameObject(name).transform;
        place.SetParent(transform, false);
        inDungeon = dungeon;
        LootSpawns = new Vector3[0];
        Guards = new Transform[0];
        patrols = new Patrol[0];
        Array.Clear(canHitAt, 0, canHitAt.Length);
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = Tint(ambient);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = Tint(haze);
        RenderSettings.fogStartDistance = dungeon ? 12 : 26;
        RenderSettings.fogEndDistance = dungeon ? 46 : 76;
        var sun = new GameObject(dungeon ? "Cold skylight" : "Late afternoon").AddComponent<Light>();
        sun.transform.SetParent(place, false);
        sun.transform.localRotation = Quaternion.Euler(43,-32,0);
        sun.type = LightType.Directional;
        sun.color = Tint(dungeon ? 0xC1D3DF : 0xFFE0B3);
        sun.intensity = dungeon ? .58f : 1.15f;
        sun.shadows = dungeon ? LightShadows.None : LightShadows.Soft;
        RenderSettings.sun = sun;
    }

    GameObject Shape(string name, PrimitiveType type, Transform parent, Vector3 p, Vector3 size, int color, bool solid)
    {
        var obj = GameObject.CreatePrimitive(type);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = p;
        obj.transform.localScale = size;
        obj.GetComponent<Renderer>().sharedMaterial = Paint(color);
        obj.layer = Geometry;
        if (!solid)
        {
            var collider = obj.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
        }
        return obj;
    }

    Transform Box(string name,float x,float y,float z,float w,float h,float d,int color,bool solid = true,Transform parent = null)
    {
        return Shape(name,PrimitiveType.Cube,parent ? parent : place,new Vector3(x,y,z),new Vector3(w,h,d),color,solid).transform;
    }

    Transform Drum(string name,float x,float y,float z,float w,float h,float d,int color,bool solid = false,Transform parent = null)
    {
        return Shape(name,PrimitiveType.Cylinder,parent ? parent : place,new Vector3(x,y,z),new Vector3(w,h*.5f,d),color,solid).transform;
    }

    // Closed triangular prism with individually lit faces, used for gables and the smith's awning.
    void Gable(float x,float y,float z,float w,float h,float d,int color)
    {
        var a = new Vector3(-w/2,0,-d/2); var b = new Vector3(w/2,0,-d/2);
        var c = new Vector3(0,h,-d/2); var shift = new Vector3(0,0,d);
        var farA = a+shift; var farB = b+shift; var farC = c+shift;
        var verts = new[] { a,c,b, farA,farB,farC, a,farA,c,c,farA,farC, c,farC,b,b,farC,farB, a,b,farA,farA,b,farB };
        var indices = new int[verts.Length];
        for (int i=0; i<indices.Length; i++) indices[i] = i;
        var mesh = new Mesh { name = "Pitched roof", vertices = verts, triangles = indices };
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
        shapedMeshes.Add(mesh);
        var obj = new GameObject("Pitched roof",typeof(MeshFilter),typeof(MeshRenderer));
        obj.transform.SetParent(place,false); obj.transform.localPosition = new Vector3(x,y,z);
        obj.GetComponent<MeshFilter>().sharedMesh = mesh;
        obj.GetComponent<MeshRenderer>().sharedMaterial = Paint(color);
    }

    void Lamp(float x,float y,float z,float range,int color)
    {
        Box("Lantern",x,y,z,.26f,.38f,.26f,0xEFB85C,false);
        Box("Lantern cap",x,y+.23f,z,.34f,.10f,.34f,Iron,false);
        Box("Lantern base",x,y-.23f,z,.30f,.08f,.30f,Iron,false);
        var light = new GameObject("Lamplight").AddComponent<Light>();
        light.transform.SetParent(place,false); light.transform.localPosition = new Vector3(x,y,z);
        light.type = LightType.Point; light.range = range; light.intensity = 2.2f; light.color = Tint(color);
    }

    void Sign(string title,float x,float y,float z)
    {
        if (!signFont)
            signFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic","Apple SD Gothic Neo","Noto Sans CJK KR","Arial" },48);
        Box("Painted sign",x,y,z,2.65f,.55f,.16f,DarkOak,false);
        if (!signFont) return;
        var text = new GameObject(title).AddComponent<TextMesh>();
        text.transform.SetParent(place,false); text.transform.localPosition = new Vector3(x,y,z-.087f);
        text.font = signFont; text.fontSize = 48; text.characterSize = .055f;
        text.anchor = TextAnchor.MiddleCenter; text.alignment = TextAlignment.Center;
        text.color = Tint(0xF7E4B3); text.text = title;
        text.GetComponent<MeshRenderer>().sharedMaterial = signFont.material;
    }

    void House(float x,float z,int roof,int plaster)
    {
        Box("Limewashed house",x,1.8f,z,4.8f,3.6f,4,plaster);
        foreach (float dx in new[] {-2.3f,0,2.3f})
            Box("Post",x+dx,1.8f,z-2.03f,.16f,3.6f,.16f,DarkOak,false);
        Box("Storey beam",x,2.1f,z-2.08f,4.8f,.18f,.16f,DarkOak,false);
        Box("Door",x-1.0f,.91f,z-2.08f,.85f,1.82f,.15f,Oak,false);
        Box("Window",x+1.1f,2.7f,z-2.08f,.82f,.75f,.12f,0x53525B,false);
        Box("Mullion",x+1.1f,2.7f,z-2.16f,.07f,.75f,.05f,Brass,false);
        Gable(x,3.6f,z,5.5f,1.7f,4.9f,roof);
        Box("Chimney",x-1.45f,4.65f,z+.6f,.55f,1.6f,.68f,Slate,false);
    }

    void Canopy(float x,float z,int fabric)
    {
        foreach(float dx in new[]{-1.45f,1.45f}) foreach(float dz in new[]{-.78f,.78f})
            Box("Canopy pole",x+dx,1.35f,z+dz,.12f,2.7f,.12f,Oak);
        for(int i=0;i<7;i++)
        {
            int stripe = i%2==0 ? fabric : Linen;
            Box("Canvas stripe",x+(i-3)*.48f,2.7f,z,.48f,.10f,2.0f,stripe,false).localRotation=Quaternion.Euler(-8,0,0);
            Box("Valance",x+(i-3)*.48f,2.46f,z-.98f,.46f,.25f,.07f,stripe,false);
        }
    }

    public void Village()
    {
        Begin("Guild market",false,0xBAB3A4,0xABBCBE);
        Box("Market grounds",0,-.22f,1,54,.44f,54,0x737D63);
        Box("Market square",0,-.035f,1,20,.07f,20,0xAD987D,false);
        for(int i=-2;i<=2;i++) for(int j=-4;j<=4;j++)
            Box("Worn paving",i*1.06f+(j%2)*.22f,.012f,j*1.22f,.98f,.02f,1.12f,(i+j)%3==0 ? 0xAE9E87 : 0x9F917F,false);
        for(int i=-1;i<=1;i++) House(i*7,12,i==0 ? Teal : Red, i==0 ? Cream : 0xC4AE8D);
        foreach(float side in new[]{-1f,1f})
        {
            House(side*12,-4,Slate,0xAE9D86); House(side*12,4,Teal, Cream);
            Box("Boundary",side*12,.85f,0,.45f,1.7f,22,Stone);
        }
        Box("Southern wall",0,.9f,-9.9f,24,1.8f,.45f,Stone);
        Box("Northern wall",0,.9f,10,24,1.8f,.45f,Stone);
        for(int i=0;i<13;i++)
        {
            float x = -24+(i%7)*7, z=i<7?23:-17;
            Drum("Tree trunk",x,1.8f,z,.48f,3.6f,.48f,DarkOak);
            Shape("Crown",PrimitiveType.Sphere,place,new Vector3(x,4.5f+(i%3)*.5f,z),new Vector3(3.5f,5.4f,3.5f),i%2==0?0x4A6855:0x677859,false);
        }
        // Contract board. Paper notices can be recognized from the far end of the square.
        Box("Notice board",Board.x,1.52f,Board.z,2.8f,1.55f,.24f,Oak);
        foreach(float dx in new[]{-1.27f,1.27f}) Box("Board feet",dx,1.0f,6,.18f,2,.22f,DarkOak);
        for(int i=0;i<3;i++)
            Box("Contract",-.81f+i*.77f,1.55f+(i%2)*.12f,5.85f,.52f,.65f,.035f,Linen,false).localRotation=Quaternion.Euler(0,0,6-i*6);
        Sign("행선지 게시판",0,2.58f,6);
        // Tables and the scale are at arm's height. The player can approach from the square.
        Box("Appraisal table",-6,.49f,0,2.5f,.98f,1.25f,Oak);
        Box("Scale beam",-6,1.63f,0,1.2f,.06f,.06f,Brass,false);
        Drum("Scale stem",-6,1.31f,0,.09f,.68f,.09f,Brass);
        foreach(var dx in new[]{-.51f,.51f})
        {
            Drum("Scale cord",-6+dx,1.46f,0,.024f,.31f,.024f,Brass);
            Drum("Scale pan",-6+dx,1.28f,0,.38f,.045f,.38f,Brass);
        }
        Canopy(-6,0,Teal); Sign("감정대",-6,2.18f,-.85f);
        Box("Market counter",6,.47f,0,2.7f,.94f,1.24f,Oak);
        Canopy(6,0,Red); Sign("판매 가판대",6,2.18f,-.85f);
        for(int i=0;i<3;i++) Drum("Bowl",5.3f+i*.65f,1.01f,-.11f,.4f,.16f,.4f, i==1?Brass:Linen);
        Box("Company chest",-6,.45f,6,2.55f,.9f,1.25f,DarkOak);
        foreach(var dx in new[]{-.8f,.8f}) Box("Chest band",-6+dx,.46f,6,.12f,.92f,1.27f,Brass,false);
        Box("Company standard",-6,1.9f,6.6f,.1f,3.8f,.1f,Iron);
        Box("Standard crossbar",-6,3.55f,6.6f,2,.1f,.1f,Brass,false);
        Box("Company colors",-6,2.73f,6.62f,1.5f,1.6f,.08f,Teal,false);
        Sign("용병 숙소",-6,1.75f,6.55f);
        Lamp(0,2.2f,4.85f,6,0xFFD495);
        Physics.SyncTransforms();
    }

    void Portal(float z, bool mine)
    {
        int material = mine ? Oak : Stone;
        float opening = z==6 ? 3.2f : 4.8f;
        foreach(float side in new[]{-1f,1f})
        {
            Box("Pier",side*opening,2.15f,z,.52f,4.3f,.68f,material);
            Box("Capital",side*opening,3.94f,z,.85f,.3f,.85f,mine ? DarkOak : Cream);
            Box("Stone shoe",side*opening,.20f,z,.70f,.4f,.82f,Slate);
            Box("Haunch",side*(opening-.39f),3.6f,z,.34f,1.66f,.48f,material,false)
                .localRotation = Quaternion.Euler(0,0,-side*42);
        }
        Box("Lintel",0,4.25f,z,opening*2+.65f,.42f,.70f,material);
    }

    void Rock(float x,float z,float width,float height,int variant)
    {
        var rock=Box("Broken rock",x,height*.33f,z,width,height,width*.8f,variant==0 ? 0x5C605C : 0x686963);
        rock.localRotation=Quaternion.Euler(13+variant*4,19+variant*23,15+variant*6);
    }

    public void Dungeon(int destination)
    {
        bool mine = destination==0;
        Begin(mine ? "Abandoned copper mine" : "Undercroft",true,mine?0xAAA293:0xA4A9BD,mine?0x514A44:0x444C5B);
        int floor=mine?0x776A55:0x737783, wall=mine?0x69665B:0x6B707D;
        Box("Floor",0,-.25f,13,22,.5f,40,floor);
        Box("Vault",0,5.15f,13,22,.50f,40,mine?0x4F4D46:Slate);
        foreach(float side in new[]{-1f,1f}) Box("Side wall",side*11,2.45f,13,.65f,5,40,wall);
        Box("Rear wall",0,2.45f,-7,22,5,.65f,wall);
        Box("Far wall",0,2.45f,33,22,5,.65f,wall);
        foreach(float side in new[]{-1f,1f})
            Box("Entrance wing",side*7.2f,2.45f,6,7.6f,5,.56f,wall);
        Portal(6,mine); Portal(14,mine); Portal(22,mine); Portal(30,mine);
        if (mine)
        {
            for(int i=0;i<11;i++)
            {
                float z=8+i*2.15f;
                Box("Rail sleeper",0,.018f,z,2.1f,.035f,.26f,DarkOak,false);
                if (i%2==0) Rock(-9.9f,z,1.65f,2.5f+i%3,i%2);
                else Rock(10,z,1.8f,2.5f+i%3,i%3);
            }
            foreach(float x in new[]{-.67f,.67f}) Box("Copper rail",x,.05f,19.0f,.085f,.045f,23,Iron,false);
            Box("Freight divider",-4,1.35f,17,.48f,2.7f,5.5f,DarkOak);
            for(int i=0;i<6;i++) Box("Board seam",-3.72f,1.35f,14.65f+i*.91f,.12f,2.7f,.15f,Oak,false);
            Box("Timber stack",4.8f,1.05f,23,1.5f,2.1f,3.1f,Oak);
            for(int i=0;i<4;i++) Drum("Cut log",4.8f+(i%2)*.55f-.27f,.55f+(i/2)*.75f,21.41f,.53f,.17f,.53f,Brass)
                .localRotation=Quaternion.Euler(90,0,0);
        }
        else
        {
            Box("Processional carpet",0,.018f,20,2.18f,.035f,23,0x864944,false);
            for(int i=0;i<6;i++)
            {
                float z=9+i*4.25f;
                foreach(float side in new[]{-1f,1f})
                {
                    Box("Niche",side*10.62f,2.5f,z,.10f,2.44f,1.8f,0x43505D,false);
                    Box("Window light",side*10.56f,2.6f,z,.08f,1.64f,.48f,0x80A4A6,false);
                    Box("Keystone",side*10.5f,3.74f,z,.35f,.34f,.40f,Cream,false);
                }
            }
            foreach(float side in new[]{-1f,1f})
            {
                Box("Choir screen",side*6.6f,1.05f,19,4.6f,2.1f,.51f,Slate);
                Box("Screen cope",side*6.6f,2.16f,19,4.8f,.14f,.70f,Stone);
                Box("Votive hanging",side*2.4f,2.7f,32.59f,1.12f,3.1f,.09f,Red,false);
                Box("Gilt bar",side*2.4f,3.8f,32.50f,.25f,.55f,.06f,Brass,false);
            }
        }
        var sites = mine ? new[] {
            new Vector2(-7.3f,9),new Vector2(7.2f,11),new Vector2(-7,16),new Vector2(6.7f,17),
            new Vector2(0,21),new Vector2(-7.5f,25),new Vector2(7.6f,28),new Vector2(.6f,31.4f)
        } : new[] {
            new Vector2(6.6f,9),new Vector2(-7,11),new Vector2(7.5f,15.7f),new Vector2(-7,17),
            new Vector2(-7.2f,22.5f),new Vector2(7.2f,24),new Vector2(-6.7f,29),new Vector2(0,31.35f)
        };
        LootSpawns=new Vector3[sites.Length];
        for(int i=0;i<sites.Length;i++)
        {
            float x=sites[i].x,z=sites[i].y,h=mine?.57f:.78f;
            Box(mine?"Freight chest":"Stone plinth",x,h*.5f,z,2.20f,h,1.66f,mine?Oak:Stone);
            Box("Rim",x,h-.06f,z,2.24f,.12f,1.70f,mine?Brass:Cream);
            LootSpawns[i]=new Vector3(x,h+.015f,z);
        }
        for(int i=0;i<5;i++)
        {
            float x=(i%2==0?-1:1)*3.0f, z=5.7f+i*6;
            Lamp(x,3.28f,z,9,mine?0xFFBA80:0xFFE8AF);
        }
        patrols=new Patrol[2];
        Guards=new Transform[2];
        var routeA=new[]{new Vector3(6,0,14),new Vector3(1,0,16),new Vector3(-2,0,10),new Vector3(5,0,10)};
        var routeB=new[]{new Vector3(-5,0,26),new Vector3(-2,0,22),new Vector3(4,0,28),new Vector3(-1,0,30)};
        for(int i=0;i<2;i++)
        {
            var guard=GuardModel(mine);
            var body=guard.body;
            var points=i==0?routeA:routeB;
            body.position=points[0]; body.rotation=Quaternion.LookRotation(points[1]-points[0]);
            Guards[i]=body;
            guard.route=points; guard.next=1; guard.step=guard.lastDrawn=body.position;
            patrols[i]=guard;
        }
        Physics.SyncTransforms();
        for (int i=0;i<walkable.Length;i++)
        {
            Vector3 p=GridPoint(i);
            walkable[i]=!Physics.CheckCapsule(p+Vector3.up*.43f,p+Vector3.up*1.52f,.36f,1<<Geometry,QueryTriggerInteraction.Ignore);
        }
    }

    Patrol GuardModel(bool mine)
    {
        var body=new GameObject(mine?"Mine watchman":"Crypt sentinel").transform;
        body.SetParent(place,false);
        var guard=new Patrol { body=body,legs=new Transform[2],boots=body.gameObject.AddComponent<AudioSource>() };
        if(!footfall)
        {
            const int sampleRate=22050;
            var samples=new float[3307];
            var random=new System.Random(71);
            float dust=0;
            for(int i=0;i<samples.Length;i++)
            {
                float t=(float)i/sampleRate;
                dust=.70f*dust+.30f*((float)random.NextDouble()*2-1);
                samples[i]=(Mathf.Sin(t*490f)*.47f+dust)*Mathf.Exp(-33*t)*Mathf.Min(1,t*330f);
            }
            footfall=AudioClip.Create("Boot on stone",samples.Length,1,sampleRate,false);
            footfall.SetData(samples,0);
        }
        guard.boots.playOnAwake=false; guard.boots.clip=footfall;
        guard.boots.spatialBlend=1; guard.boots.minDistance=1; guard.boots.maxDistance=12;
        guard.boots.volume=.55f; guard.boots.rolloffMode=AudioRolloffMode.Linear;
        int cloth=mine?0x704A39:0x3C5363, armor=mine?0x62554D:0x858B97;
        foreach(float side in new[]{-1f,1f})
        {
            var leg=new GameObject("Hip").transform;
            leg.SetParent(body,false); leg.localPosition=new Vector3(side*.19f,.87f,0);
            guard.legs[side<0?0:1]=leg;
            Box("Boot",0,-.62f,.025f,.26f,.5f,.38f,DarkOak,false,leg);
            Box("Leg",0,-.22f,0,.28f,.51f,.28f,cloth,false,leg);
            Box("Bracer",side*.4f,1.18f,.0f,.24f,.53f,.26f,armor,false,body);
        }
        Box("Coat",0,1.1f,0,.67f,.55f,.41f,cloth,false,body);
        Box("Breastplate",0,1.46f,0,.74f,.44f,.46f,armor,false,body);
        Box("Belt",0,1.05f,0,.70f,.09f,.43f,Brass,false,body);
        Box("Helm",0,1.86f,0,.48f,.40f,.44f,armor,false,body);
        Box("Visor",0,1.88f,.224f,.40f,.10f,.04f,DarkOak,false,body);
        Box("Eye slit",0,1.88f,.251f,.27f,.028f,.025f,0xEAAF62,false,body);
        Box("Weapon haft",.46f,1.07f,.19f,.08f,1.58f,.08f,Oak,false,body);
        Box(mine?"Pick":"Glaive",.46f,1.83f,.19f,mine?.65f:.16f,mine?.15f:.64f,.09f,Stone,false,body);
        return guard;
    }

    void LateUpdate()
    {
        foreach(var guard in patrols)
        {
            // Measure rendered travel so walking and footsteps also work for network replicas.
            float stride=Vector3.Distance(guard.lastDrawn,guard.body.position);
            guard.lastDrawn=guard.body.position;
            float previousPace=guard.pace;
            guard.pace+=Mathf.Min(stride,.65f)*3.7f;
            if((int)(guard.pace/Mathf.PI)!=(int)(previousPace/Mathf.PI)) guard.boots.Play();
            float tilt=stride>.0001f?Mathf.Sin(guard.pace)*22f:0;
            guard.legs[0].localRotation=Quaternion.Euler(tilt,0,0);
            guard.legs[1].localRotation=Quaternion.Euler(-tilt,0,0);
        }
    }

    static Vector3 GridPoint(int n) { return new Vector3(n%Width-10,0,n/Width+NavMinZ); }

    int NearestNode(Vector3 p)
    {
        int best=-1; float bestDist=float.PositiveInfinity;
        for(int i=0;i<walkable.Length;i++)
        {
            if(!walkable[i]) continue;
            Vector3 delta=GridPoint(i)-p;
            float distance=delta.x*delta.x+delta.z*delta.z;
            if(distance<bestDist) {best=i;bestDist=distance;}
        }
        return best;
    }

    Vector3 NextStep(Vector3 from,Vector3 to)
    {
        int start=NearestNode(from),end=NearestNode(to);
        if(start<0 || end<0) return from;
        if(start==end) return GridPoint(end);
        for(int i=0;i<previous.Length;i++) previous[i]=-1;
        int head=0,tail=0; queue[tail++]=start; previous[start]=start;
        while(head<tail && previous[end]<0)
        {
            int cell=queue[head++];
            foreach(int delta in GridSteps)
            {
                int neighbor=cell+delta;
                if(neighbor<0 || neighbor>=walkable.Length || Mathf.Abs(neighbor%Width-cell%Width)>1 ||
                   !walkable[neighbor] || previous[neighbor]>=0) continue;
                queue[tail++]=neighbor; previous[neighbor]=cell;
            }
        }
        if(previous[end]<0) return from;
        while(previous[end]!=start) end=previous[end];
        return GridPoint(end);
    }

    public void TickGuards(Vector3[] positions,bool[] alive,Action<int> hit,float[] eyeHeights=null)
    {
        if(!inDungeon) return;
        foreach(var guard in patrols)
        {
            Vector3 p=guard.body.position;
            int visible=-1; float nearest=float.PositiveInfinity;
            for(int i=0;i<4;i++)
            {
                if(!alive[i] || positions[i].z<4f) continue;
                Vector3 target=positions[i]-p; target.y=0;
                float distance=target.magnitude;
                float eye=eyeHeights==null?1.57f:Mathf.Clamp(eyeHeights[i],.6f,1.8f);
                float limit=i==guard.quarry?11f:(eye<1.2f?5f:7.3f);
                if(distance>limit || distance>=nearest) continue;
                if(i!=guard.quarry && distance>1.4f && Vector3.Dot(guard.body.forward,target.normalized)<.30f) continue;
                if(Physics.Linecast(p+Vector3.up*1.6f,positions[i]+Vector3.up*eye,1<<Geometry,QueryTriggerInteraction.Ignore)) continue;
                visible=i; nearest=distance;
            }
            if(visible>=0)
            {
                guard.quarry=visible; guard.lastSeen=positions[visible]; guard.searchingUntil=Time.time+2.15f;
                if(nearest<1.35f && Time.time>=canHitAt[visible]) { canHitAt[visible]=Time.time+1.35f; hit(visible); }
            }
            else if(Time.time>=guard.searchingUntil) guard.quarry=-1;

            bool chasing=guard.quarry>=0;
            Vector3 goal=chasing?guard.lastSeen:guard.route[guard.next]; goal.y=0;
            if(!chasing && (goal-p).sqrMagnitude<1.0f) guard.next=(guard.next+1)%guard.route.Length;
            if(Time.time>=guard.nextPlan)
            {
                guard.nextPlan=Time.time+.22f; guard.step=NextStep(p,goal);
            }
            Vector3 facing=guard.step-p;
            if(facing.sqrMagnitude>.001f)
                guard.body.rotation=Quaternion.RotateTowards(guard.body.rotation,Quaternion.LookRotation(facing),300f*Time.deltaTime);
            guard.body.position=Vector3.MoveTowards(p,guard.step,(chasing?2.85f:1.22f)*Time.deltaTime);
        }
    }

    void OnDestroy()
    {
        foreach(var mesh in shapedMeshes) if(mesh) Destroy(mesh);
        foreach(var mat in paints.Values) if(mat) Destroy(mat);
        if(signFont) Destroy(signFont);
        if(footfall) Destroy(footfall);
    }
}
