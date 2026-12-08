using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class World : MonoBehaviour
{
    // A separate geometry layer lets patrols see the walls without seeing their own models.
    const int Geometry = 27;
    const int Width = 75, Rows = 82;
    const float NavMinZ = 4f;

    public Vector3 CartOrigin { get { return Vector3.zero; } }
    public Vector3 Board = new Vector3(0, 1, 6);
    public Vector3 Appraisal = new Vector3(-6, 1, 0);
    public Vector3 Stall = new Vector3(6, 1, 0);
    public Vector3 Recruit = new Vector3(-6, 1, 6);
    public Vector3[] LootSpawns { get; private set; } = new Vector3[0];
    public Transform[] Guards { get; private set; } = new Transform[0];
    public Action<Vector3,string> OnSound;
    DungeonAtmosphere atmosphere;
    public void SoundAt(Vector3 point,string cue)
    {
        if (atmosphere) atmosphere.SoundAt(point,cue);
    }
    public int AmbushState
    {
        get
        {
            int state=0;
            for(int i=0;i<doors.Length;i++) state|=doors[i].phase<<(2*i);
            return state;
        }
    }

    Transform place;
    bool inDungeon;
    readonly Dictionary<int,Material> paints = new Dictionary<int,Material>();
    readonly List<Mesh> shapedMeshes = new List<Mesh>();
    readonly List<Bounds> shelters = new List<Bounds>();
    Font signFont;
    AudioClip footfall;
    Patrol[] patrols = new Patrol[0];
    SentryDoor[] doors = new SentryDoor[0];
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
        public Vector3 step, lastSeen, heardAt;
        public float nextPlan, searchingUntil, stunnedUntil, listenUntil;
        public int health = 3;
        public Transform[] legs;
        public AudioSource boots;
        public Vector3 lastDrawn;
        public float pace;
    }

    class SentryDoor
    {
        public Transform frame, leaf;
        public Light signal;
        public BoxCollider barrier;
        public Patrol sentry;
        public int phase; // shut, warning, open
        public float changed;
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
        atmosphere = null;
        if (place) { place.gameObject.SetActive(false); Destroy(place.gameObject); }
        foreach (var mesh in shapedMeshes) Destroy(mesh);
        shapedMeshes.Clear();
        place = new GameObject(name).transform;
        place.SetParent(transform, false);
        inDungeon = dungeon;
        shelters.Clear();
        LootSpawns = new Vector3[0];
        Guards = new Transform[0];
        patrols = new Patrol[0];
        doors = new SentryDoor[0];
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

    // Rows run north from the wagon. # = rock, * = goods, h = crawlspace,
    // a–e = furnishings, A–L = waypoints for the three patrol circuits.
    static readonly string[] Mine =
    {
        "#######.....#######",
        "#######.....#######",
        "#######.....#######",
        "#########.#########",
        "#######.....##.....",
        ".*...##*.a..##..b*.",
        "..bB....A.h....E...",
        ".h.*.##.....##...h.",
        ".....###.#####*....",
        "###.####.#######.##",
        "###.###.*...####.##",
        "#..C..#..cH.....F..",
        "#*a....D..h.##..c.*",
        "#..h..#....*##*G.h.",
        "#..K.*###.####.....",
        "##.######.######.##",
        "##.######.######.##",
        "..J..##.*L..####.##",
        ".*d.....I...###....",
        "...h.##.....###*d..",
        "#######.e.h......h.",
        "#######.....###...*",
        "########.*.########"
    };
    static readonly string[] Crypt =
    {
        "#######.....#######",
        "#######.....#######",
        "#######.....#######",
        "#########.#########",
        "######.*....#....*#",
        "######..a.h...Ea..#",
        "##.......A..#*..h.#",
        "##*B.####.###.....#",
        "##.bh####.#####.###",
        "##...#.....####.###",
        "##..*#*b.......F...",
        "###C...hD..###...h.",
        "###.##....*###*c...",
        "......##.#####..G.*",
        "*.c...#............",
        ".h.L....d.H..####.#",
        "....*.#..hI*.####.#",
        "##.####......####.#",
        "##.#######.####.*.#",
        "#..K.###..........#",
        "#.dh.....J...##he.#",
        "#*...###*.eh.##..*#",
        "########....*######"
    };


    static bool OpenTile(string[] plan,int x,int z)
    {
        return z>=0 && z<plan.Length && x>=0 && x<plan[z].Length && plan[z][x]!='#';
    }

    static Vector3 Tile(int x,int z) => new Vector3((x-9)*4f,0,z*4f-4f);

    void Wall(Vector3 center,float length,bool eastWest,bool mine)
    {
        float w=eastWest ? length+.36f : .36f;
        float d=eastWest ? .36f : length+.36f;
        Box(mine?"절리 암벽":"지하 석벽",center.x,2.36f,center.z,w,4.72f,d,mine?0x655E52:0x646C78);
        Box(mine?"광맥 띠":"기단",center.x,mine?2.80f:.40f,center.z,w+.09f,mine?.24f:.36f,d+.09f,
            mine?0x8B775B:Slate,false);
        if(length<7.9f) return;
        for(float along=2f-length/2;along<length/2;along+=5f)
        {
            float x=center.x+(eastWest?along:0),z=center.z+(eastWest?0:along);
            Box(mine?"버팀목":"벽기둥",x,2.1f,z,eastWest?.32f:.56f,4.2f,eastWest?.56f:.32f,
                mine?DarkOak:0x838695,false);
        }
    }

    void BuildWalls(string[] plan,bool mine)
    {
        int w=plan[0].Length,h=plan.Length;
        for(int z=0;z<=h;z++)
        {
            int start=-1,side=0;
            for(int x=0;x<=w;x++)
            {
                int edge=(OpenTile(plan,x,z)?1:0)-(OpenTile(plan,x,z-1)?1:0);
                if(edge==side) continue;
                if(side!=0) Wall((Tile(start,z)+Tile(x-1,z))*.5f+Vector3.back*2,(x-start)*4,true,mine);
                start=x; side=edge;
            }
        }
        for(int x=0;x<=w;x++)
        {
            int start=-1,side=0;
            for(int z=0;z<=h;z++)
            {
                int edge=(OpenTile(plan,x,z)?1:0)-(OpenTile(plan,x-1,z)?1:0);
                if(edge==side) continue;
                if(side!=0) Wall((Tile(x,start)+Tile(x,z-1))*.5f+Vector3.left*2,(z-start)*4,false,mine);
                start=z; side=edge;
            }
        }
    }

    void Shelter(Vector3 p,bool mine)
    {
        float x=p.x,z=p.z;
        int board=mine?Oak:0x595C64, edge=mine?DarkOak:Slate;
        // 1.30 m under the lid: a crouched 1.12 m controller fits, a standing one cannot.
        Box(mine?"광석 선별대":"성가대 좌대",x,1.41f,z,2.96f,.22f,2.50f,board);
        Box("은신처 등판",x,.65f,z+1.15f,2.96f,1.30f,.20f,edge);
        foreach(float side in new[]{-1f,1f})
        {
            Box("은신처 옆판",x+side*1.39f,.65f,z,.18f,1.30f,2.36f,edge);
            Box("입구 표시",x+side*1.37f,.94f,z-1.20f,.19f,.30f,.05f,Teal,false);
        }
        Sign("C  은신처",x,1.79f,z-1.17f);
        shelters.Add(new Bounds(p+new Vector3(0,.22f,.13f),new Vector3(2.25f,.75f,1.52f)));
    }

    public bool Hidden(Vector3 feet,float eyeHeight)
    {
        if(!inDungeon || eyeHeight>1.2f) return false;
        foreach(var pocket in shelters) if(pocket.Contains(feet)) return true;
        return false;
    }

    void Landmark(char kind,Vector3 p,bool mine)
    {
        float x=p.x,z=p.z;
        string name;
        if(mine)
        {
            switch(kind)
            {
                case 'a':
                    name="권양기실";
                    foreach(float side in new[]{-1f,1f}) Box("권양기 기둥",x+side*1.08f,1.14f,z,.26f,2.28f,.48f,Oak);
                    Drum("권양기 드럼",x,1.49f,z,1.05f,2.17f,1.05f,Iron,true).localRotation=Quaternion.Euler(0,0,90);
                    for(int i=-2;i<=2;i++) Drum("삼줄",x+i*.18f,1.49f,z,1.10f,.08f,1.10f,Brass).localRotation=Quaternion.Euler(0,0,90);
                    break;
                case 'b':
                    name="광석 세척장";
                    Box("세척통",x,.44f,z,2.65f,.88f,1.38f,Oak);
                    Box("물",x,.895f,z,2.39f,.04f,1.14f,0x507D83,false);
                    for(int i=-1;i<=1;i++) Box("체망",x+i*.74f,.96f,z,.12f,.12f,1.37f,DarkOak,false);
                    break;
                case 'c':
                    name="광차 수선소";
                    Box("광차 본체",x,.84f,z,2.44f,1.05f,1.33f,Iron);
                    Box("붉은 광석",x,1.38f,z,2.19f,.18f,1.16f,0x996C48,false);
                    foreach(float ax in new[]{-.81f,.81f}) foreach(float az in new[]{-.66f,.66f})
                        Drum("차륜",x+ax,.32f,z+az,.60f,.14f,.60f,DarkOak).localRotation=Quaternion.Euler(90,0,0);
                    break;
                case 'd':
                    name="제련로";
                    Drum("화덕",x,.87f,z,2.16f,1.74f,2.16f,0x735946,true);
                    Drum("굴뚝",x,2.98f,z,.75f,2.57f,.75f,Slate,true);
                    Box("불문",x,.75f,z-1.02f,.68f,.70f,.12f,0xD8874F,false);
                    break;
                default:
                    name="측량실";
                    Box("도면 책상",x,.48f,z,2.48f,.96f,1.41f,DarkOak);
                    Box("갱도 도면",x,.98f,z,1.68f,.03f,.92f,Linen,false);
                    Drum("측량 추",x+.8f,1.16f,z,.24f,.36f,.24f,Brass);
                    break;
            }
        }
        else
        {
            switch(kind)
            {
                case 'a':
                    name="종의 회랑";
                    foreach(float side in new[]{-1f,1f}) Box("종루 기둥",x+side*1.12f,1.53f,z,.34f,3.06f,.40f,Stone);
                    Box("횡목",x,3.02f,z,2.62f,.28f,.44f,DarkOak);
                    Drum("종",x,2.16f,z,1.08f,1.14f,1.08f,Brass,true);
                    Drum("종 아가리",x,1.68f,z,1.40f,.24f,1.40f,Brass,true);
                    break;
                case 'b':
                    name="필사실";
                    Box("필사본 서가",x,1.01f,z,2.58f,2.02f,.91f,DarkOak);
                    for(int i=0;i<8;i++) Box("가죽 책등",x-1.01f+i*.29f,1.35f,z-.47f,.21f,.63f,.07f,i%3==0?Red:Teal,false);
                    break;
                case 'c':
                    name="석관실";
                    Box("석관",x,.51f,z,1.35f,1.02f,2.63f,Stone);
                    Box("석관 뚜껑",x,1.08f,z,1.53f,.20f,2.77f,Cream);
                    Box("석관 인장",x,1.20f,z,.20f,.05f,1.25f,Brass,false);
                    break;
                case 'd':
                    name="기도실";
                    Box("제단",x,.58f,z,2.44f,1.16f,1.20f,Slate);
                    Box("제대포",x,1.19f,z,1.28f,.08f,1.27f,Red,false);
                    foreach(float side in new[]{-1f,1f}) Drum("촛대",x+side*.82f,1.48f,z,.13f,.64f,.13f,Brass);
                    break;
                default:
                    name="성물고";
                    Drum("성물함 받침",x,.65f,z,1.65f,1.30f,1.65f,Stone,true);
                    Box("성물함",x,1.70f,z,1.03f,.82f,.75f,Brass,true);
                    Gable(x,2.11f,z,1.23f,.49f,.99f,Teal);
                    break;
            }
        }
        Sign(name,x,3.28f,z);
        Lamp(x+1.22f,2.96f,z,10,mine?0xFFC183:0xC9DDFF);
    }

    // Each unused rock cell touches one open room beside a cache. Carving it adds a
    // real dead-end guardroom without opening a shortcut through another gallery.
    static readonly Vector2Int[] MineCells = {
        new Vector2Int(5,8),new Vector2Int(10,9),new Vector2Int(1,10),new Vector2Int(6,10),new Vector2Int(14,10),
        new Vector2Int(13,14),new Vector2Int(4,15),new Vector2Int(7,16),new Vector2Int(14,18),new Vector2Int(2,20)
    };
    static readonly Vector2Int[] CryptCells = {
        new Vector2Int(2,5),new Vector2Int(11,7),new Vector2Int(12,7),new Vector2Int(1,8),new Vector2Int(7,8),
        new Vector2Int(1,12),new Vector2Int(14,15),new Vector2Int(5,17),new Vector2Int(13,17),new Vector2Int(15,17)
    };
    static readonly Vector2Int[] Neighbors = {Vector2Int.up,Vector2Int.right,Vector2Int.down,Vector2Int.left};

    SentryDoor CarveGuardroom(string[] plan,Vector2Int cell,bool mine)
    {
        Vector2Int mouth=cell;
        foreach(var delta in Neighbors)
            if(OpenTile(plan,cell.x+delta.x,cell.y+delta.y)) { mouth=cell+delta; break; }
        char[] row=plan[cell.y].ToCharArray();
        row[cell.x]='.';
        plan[cell.y]=new string(row);
        Vector3 bed=Tile(cell.x,cell.y), hall=Tile(mouth.x,mouth.y);
        Quaternion facing=Quaternion.LookRotation(hall-bed);
        var frame=new GameObject(mine?"경비 곁방":"봉인된 경비실").transform;
        frame.SetParent(place,false);
        frame.SetPositionAndRotation((bed+hall)*.5f,facing);
        frame.gameObject.layer=Geometry;
        foreach(float x in new[]{-1.83f,1.83f}) Box("문설주",x,1.53f,0,.34f,3.06f,.47f,mine?Oak:Stone,true,frame);
        Box("문인방",0,3.79f,0,4,1.72f,.45f,mine?DarkOak:Slate,true,frame);
        var leaf=Box("들문",0,1.48f,0,3.30f,2.96f,.22f,mine?DarkOak:Iron,false,frame);
        foreach(float y in new[]{-.27f,.27f})
            Box("철제 빗장",0,y,.57f,1.0f,.055f,.22f,mine?Iron:Brass,false,leaf);
        var bar=frame.gameObject.AddComponent<BoxCollider>();
        bar.center=Vector3.up*1.48f; bar.size=new Vector3(3.34f,2.99f,.25f);
        bar.enabled=false; // Build the navigation grid for the eventually open doorway.
        var signal=new GameObject("문틈의 등불").AddComponent<Light>();
        signal.transform.SetParent(frame,false); signal.transform.localPosition=new Vector3(0,2.55f,.65f);
        signal.type=LightType.Point; signal.color=Tint(0xFFA34F); signal.range=6f; signal.enabled=false;
        var sentry=GuardModel(mine);
        sentry.body.SetPositionAndRotation(bed,facing);
        sentry.step=sentry.lastDrawn=bed;
        sentry.route=new[]{hall,bed};
        sentry.body.gameObject.SetActive(false);
        return new SentryDoor {frame=frame,leaf=leaf,barrier=bar,signal=signal,sentry=sentry};
    }

    public void Dungeon(int destination,int seed=0)
    {
        bool mine=destination==0;
        string[] plan=(string[])(mine?Mine:Crypt).Clone();
        Begin(mine?"Abandoned copper mine":"Undercroft",true,mine?0xA69B88:0x9DA4B5,mine?0x514A44:0x444C5B);
        var candidates=mine?MineCells:CryptCells;
        var random=new System.Random(seed);
        doors=new SentryDoor[2];
        for(int i=0;i<doors.Length;i++)
            doors[i]=CarveGuardroom(plan,candidates[i*5+random.Next(5)],mine);
        Box("지하 바닥",0,-.22f,40,76,.44f,92,mine?0x786A55:0x727682);
        Box("갱도 천장",0,4.82f,40,76,.38f,92,mine?0x49463F:Slate);
        BuildWalls(plan,mine);
        var loot=new List<Vector3>();
        var routes=new Vector3[3][] {new Vector3[4],new Vector3[4],new Vector3[4]};
        for(int z=0;z<plan.Length;z++) for(int x=0;x<plan[z].Length;x++)
        {
            char token=plan[z][x];
            if(token=='#') continue;
            Vector3 p=Tile(x,z);
            if(token=='*')
            {
                float height=mine?.62f:.78f;
                Box(mine?"광부의 보관함":"봉헌대",p.x,height/2,p.z,2.20f,height,1.66f,mine?Oak:Stone);
                Box("테두리",p.x,height-.045f,p.z,2.24f,.09f,1.7f,mine?Brass:Cream);
                loot.Add(p+Vector3.up*(height+.015f));
            }
            else if(token=='h') Shelter(p,mine);
            else if(token>='a' && token<='e') Landmark(token,p,mine);
            else if(token>='A' && token<='L') routes[(token-'A')/4][(token-'A')%4]=p;
            bool northSouth=!OpenTile(plan,x-1,z) && !OpenTile(plan,x+1,z);
            bool eastWest=!OpenTile(plan,x,z-1) && !OpenTile(plan,x,z+1);
            if(!northSouth && !eastWest) continue;
            if(mine)
            {
                foreach(float side in new[]{-.68f,.68f})
                    Box("운반 레일",p.x+(northSouth?side:0),.04f,p.z+(northSouth?0:side),
                        northSouth?.08f:4f,.055f,northSouth?4f:.08f,Iron,false);
                Box("침목",p.x,.015f,p.z,northSouth?2.06f:.28f,.03f,northSouth?.28f:2.06f,DarkOak,false);
            }
            else Box("행렬석",p.x,.015f,p.z,northSouth?1.22f:3.70f,.03f,northSouth?3.70f:1.22f,0x8C8179,false);
        }
        Sign(mine?"폐광 입구":"지하 예배당",0,3.35f,8);
        Lamp(-1.46f,2.76f,7.5f,10,0xFFD29F);
        atmosphere = DungeonAtmosphere.Build(destination,plan,place);
        LootSpawns=loot.ToArray();
        patrols=new Patrol[routes.Length+doors.Length]; Guards=new Transform[patrols.Length];
        for(int i=0;i<routes.Length;i++)
        {
            var guard=GuardModel(mine); guard.route=routes[i]; guard.next=1;
            guard.body.SetPositionAndRotation(guard.route[0],Quaternion.LookRotation(guard.route[1]-guard.route[0]));
            guard.step=guard.lastDrawn=guard.body.position;
            patrols[i]=guard; Guards[i]=guard.body;
        }
        for(int i=0;i<doors.Length;i++)
        {
            int slot=routes.Length+i;
            patrols[slot]=doors[i].sentry; Guards[slot]=patrols[slot].body;
        }
        Physics.SyncTransforms();
        for(int i=0;i<walkable.Length;i++)
        {
            Vector3 p=GridPoint(i);
            int x=Mathf.FloorToInt((p.x+38)/4f),z=Mathf.FloorToInt((p.z+6)/4f);
            walkable[i]=OpenTile(plan,x,z) && !Physics.CheckCapsule(p+Vector3.up*.43f,p+Vector3.up*1.52f,.36f,1<<Geometry,QueryTriggerInteraction.Ignore);
        }
        foreach(var door in doors) door.barrier.enabled=true;
    }

    public int StrikeGuard(Vector3 eye,Vector3 direction)
    {
        if(!inDungeon || direction.sqrMagnitude<.01f) return -1;
        direction.Normalize();
        int target=-1;
        float nearest=2.6f;
        for(int i=0;i<patrols.Length;i++)
        {
            var guard=patrols[i];
            if(!guard.body.gameObject.activeSelf) continue;
            Vector3 torso=guard.body.position+Vector3.up*Mathf.Clamp(eye.y-guard.body.position.y,.60f,1.82f);
            Vector3 offset=torso-eye;
            float distance=offset.magnitude,along=Vector3.Dot(offset,direction);
            if(distance>nearest || along<=0 || (offset-direction*along).sqrMagnitude>.82f*.82f) continue;
            if(Physics.Linecast(eye,torso,1<<Geometry,QueryTriggerInteraction.Ignore)) continue;
            nearest=distance; target=i;
        }
        if(target<0) return -1;
        Patrol struck=patrols[target];
        if(--struck.health<=0) struck.body.gameObject.SetActive(false);
        else
        {
            struck.stunnedUntil=Time.time+1.05f;
            struck.body.rotation=Quaternion.Euler(-22,struck.body.eulerAngles.y,0);
        }
        return target;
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
        foreach(var door in doors)
        {
            if(door.phase==0) continue;
            float age=Time.time-door.changed;
            bool warning=door.phase==1;
            float rattle=warning?Mathf.Sin(age*47f)*.095f:0f;
            float lift=warning?Mathf.Abs(rattle):Mathf.SmoothStep(0,3.12f,age/.55f);
            door.leaf.localPosition=new Vector3(rattle,1.48f+lift,0);
            door.signal.intensity=warning?2f+1.4f*Mathf.Sin(age*13f):1.15f;
        }
        foreach(var guard in patrols)
        {
            if(!guard.body.gameObject.activeSelf) continue;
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

    static Vector3 GridPoint(int n) { return new Vector3(n%Width-Width/2,0,n/Width+NavMinZ); }

    int NearestNode(Vector3 p)
    {
        int x=Mathf.Clamp(Mathf.RoundToInt(p.x)+Width/2,0,Width-1);
        int z=Mathf.Clamp(Mathf.RoundToInt(p.z-NavMinZ),0,Rows-1);
        if(walkable[x+z*Width]) return x+z*Width;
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

    void SetDoorPhase(SentryDoor door,int phase)
    {
        if(phase==door.phase) return;
        door.phase=phase; door.changed=Time.time;
        door.barrier.enabled=phase!=2;
        door.signal.enabled=phase!=0;
    }

    // Replicas get latch phases with the same snapshot as guard visibility. A dead
    // sentry remains dead when its already open doorway is synchronized.
    public void ApplyAmbushState(int bits)
    {
        for(int i=0;i<doors.Length;i++)
        {
            int phase=(bits>>(i*2))&3;
            if(phase<=2) SetDoorPhase(doors[i],phase);
        }
    }

    static bool Heard(Vector3 ear,Vector3 source,float radius)
    {
        float distance=(ear-source).sqrMagnitude;
        if(distance>radius*radius) return false;
        if(Physics.Linecast(ear,source,1<<Geometry,QueryTriggerInteraction.Ignore)) radius*=.48f;
        return distance<=radius*radius;
    }

    public void MakeNoise(Vector3 at,float radius)
    {
        if(!inDungeon || at.z<NavMinZ || radius<=0) return;
        Vector3 source=new Vector3(at.x,Mathf.Max(.98f,at.y),at.z);
        foreach(var door in doors)
        {
            Vector3 latch=door.frame.position+door.frame.forward*.62f+Vector3.up*1.35f;
            if(door.phase!=0 || !Heard(latch,source,radius)) continue;
            door.sentry.heardAt=at;
            SetDoorPhase(door,1);
            OnSound?.Invoke(latch,"rattle");
        }
        foreach(var guard in patrols)
        {
            if(!guard.body.gameObject.activeSelf || guard.quarry>=0 ||
                !Heard(guard.body.position+Vector3.up*1.45f,source,radius)) continue;
            guard.heardAt=at; guard.listenUntil=Time.time+5.0f;
        }
    }

    public bool IsPursued(int player)
    {
        if(!inDungeon || (uint)player>=4) return false;
        foreach(var guard in patrols)
            if(guard.body.gameObject.activeSelf && guard.quarry==player && Time.time<guard.searchingUntil) return true;
        return false;
    }

    public void TickGuards(Vector3[] positions,bool[] alive,Action<int,Vector3> hit,float[] eyeHeights=null)
    {
        if(!inDungeon) return;
        foreach(var door in doors)
        {
            if(door.phase!=1 || Time.time-door.changed<1.55f) continue;
            SetDoorPhase(door,2);
            door.sentry.body.gameObject.SetActive(true);
            door.sentry.stunnedUntil=Time.time+.65f;
            door.sentry.listenUntil=Time.time+6f;
            OnSound?.Invoke(door.frame.position+Vector3.up*1.35f,"alarm");
        }
        foreach(var guard in patrols)
        {
            if(!guard.body.gameObject.activeSelf || Time.time<guard.stunnedUntil) continue;
            Vector3 p=guard.body.position;
            int visible=-1; float nearest=float.PositiveInfinity;
            for(int i=0;i<4;i++)
            {
                if(!alive[i] || positions[i].z<4f) continue;
                Vector3 target=positions[i]-p; target.y=0;
                float distance=target.magnitude;
                float eye=eyeHeights==null?1.57f:Mathf.Clamp(eyeHeights[i],.6f,1.8f);
                float limit=i==guard.quarry?19f:(eye<1.2f?5f:8.0f);
                if(distance>limit || distance>=nearest || Hidden(positions[i],eye)) continue;
                if(i!=guard.quarry && distance>1.4f && Vector3.Dot(guard.body.forward,target.normalized)<.30f) continue;
                if(Physics.Linecast(p+Vector3.up*1.6f,positions[i]+Vector3.up*eye,1<<Geometry,QueryTriggerInteraction.Ignore)) continue;
                visible=i; nearest=distance;
            }
            if(visible>=0)
            {
                guard.quarry=visible; guard.lastSeen=positions[visible]; guard.searchingUntil=Time.time+3.1f;
                if(nearest<1.35f && Time.time>=canHitAt[visible]) { canHitAt[visible]=Time.time+1.35f; hit(visible,p); }
            }
            else if(Time.time>=guard.searchingUntil || (guard.quarry>=0 && (!alive[guard.quarry] || positions[guard.quarry].z<NavMinZ)))
                guard.quarry=-1;

            bool chasing=guard.quarry>=0;
            bool searching=!chasing && Time.time<guard.listenUntil;
            Vector3 goal=chasing?guard.lastSeen:searching?guard.heardAt:guard.route[guard.next]; goal.y=0;
            if(!chasing && !searching && (goal-p).sqrMagnitude<1.0f) guard.next=(guard.next+1)%guard.route.Length;
            if(Time.time>=guard.nextPlan && (p-guard.step).sqrMagnitude<.0025f)
            {
                guard.nextPlan=Time.time+.22f; guard.step=NextStep(p,goal);
            }
            Vector3 facing=guard.step-p;
            if(facing.sqrMagnitude>.001f)
                guard.body.rotation=Quaternion.RotateTowards(guard.body.rotation,Quaternion.LookRotation(facing),300f*Time.deltaTime);
            guard.body.position=Vector3.MoveTowards(p,guard.step,(chasing?4.0f:searching?2.45f:1.4f)*Time.deltaTime);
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
