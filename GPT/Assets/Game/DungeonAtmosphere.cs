using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public sealed class DungeonAtmosphere : MonoBehaviour
{
    enum Surface { Rock, Ore, Shale, Timber, Iron, Rope, Masonry, Flags, Limestone, Carved, Crimson, Teal, Brass, Amber, Wet, Soot }

    // One draw mesh per local sector. All shapes here are cosmetic and share the atlas.
    sealed class Batch
    {
        readonly List<Vector3> points = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> indices = new List<int>();
        public bool Empty => points.Count == 0;

        static Vector2 Atlas(Surface surface, float u, float v)
        {
            int cell = (int)surface;
            return new Vector2((cell%4+.016f+.968f*u)*.25f, (3-cell/4+.016f+.968f*v)*.25f);
        }
        public void PoolTriangle(Vector3 center,Vector3 a,Vector3 b)
        {
            int start=points.Count;
            points.Add(center); points.Add(center+a); points.Add(center+b);
            uv.Add(Atlas(Surface.Wet,.5f,.5f));
            uv.Add(Atlas(Surface.Wet,.5f+a.x/2.26f,.5f+a.z/1.12f));
            uv.Add(Atlas(Surface.Wet,.5f+b.x/2.26f,.5f+b.z/1.12f));
            indices.Add(start); indices.Add(start+1); indices.Add(start+2);
        }
        public void StonePoint(Surface s,Vector3 root,Vector3 tip,float radius)
        {
            Vector3 axis=(tip-root).normalized;
            Vector3 t=Vector3.Cross(axis,Mathf.Abs(axis.y)>.85f ? Vector3.right : Vector3.up).normalized;
            Vector3 n=Vector3.Cross(axis,t);
            for(int i=0;i<5;i++)
            {
                float a=Mathf.PI*2*i/5,b=Mathf.PI*2*(i+1)/5;
                Vector3 v=t*Mathf.Cos(a)+n*Mathf.Sin(a),w=t*Mathf.Cos(b)+n*Mathf.Sin(b);
                Vector3 shoulder=root+(tip-root)*.37f;
                Vector3 l=shoulder+v*radius,r=shoulder+w*radius;
                Quad(s,root+v*(radius*.75f),root+w*(radius*.75f),r,l);
                int k=points.Count;
                points.Add(l);points.Add(r);points.Add(tip);
                uv.Add(Atlas(s,.1f,.15f));uv.Add(Atlas(s,.87f,.15f));uv.Add(Atlas(s,.42f,.96f));
                indices.Add(k);indices.Add(k+1);indices.Add(k+2);
            }
        }
        public void Quad(Surface surface, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
            float u0=0, float v0=0, float u1=1, float v1=1, bool back=false)
        {
            int start=points.Count;
            points.Add(a); points.Add(b); points.Add(c); points.Add(d);
            uv.Add(Atlas(surface,u0,v0)); uv.Add(Atlas(surface,u1,v0));
            uv.Add(Atlas(surface,u1,v1)); uv.Add(Atlas(surface,u0,v1));
            indices.Add(start); indices.Add(start+1); indices.Add(start+2);
            indices.Add(start); indices.Add(start+2); indices.Add(start+3);
            if(back) Quad(surface,b,a,d,c,u1,v0,u0,v1);
        }
        // Closed prism. Its longest edge follows the first texture dimension vertically.
        public void Beam(Surface s,Vector3 a,Vector3 b,float width,float depth)
        {
            Vector3 along=(b-a).normalized;
            Vector3 seed=Mathf.Abs(along.y)>.88f ? Vector3.forward : Vector3.up;
            Vector3 side=Vector3.Cross(along,seed).normalized*(width*.5f);
            Vector3 face=Vector3.Cross(side,along).normalized*(depth*.5f);
            Vector3 p=a-side-face,q=a+side-face,r=a+side+face,t=a-side+face,h=b-a;
            Quad(s,q,p,p+h,q+h); Quad(s,r,q,q+h,r+h); Quad(s,t,r,r+h,t+h); Quad(s,p,t,t+h,p+h);
            Quad(s,p,q,r,t); Quad(s,t+h,r+h,q+h,p+h);
        }
        public Mesh Finish(string label)
        {
            var mesh=new Mesh { name=label };
            if(points.Count>65535) mesh.indexFormat=IndexFormat.UInt32;
            mesh.SetVertices(points); mesh.SetUVs(0,uv); mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }

    readonly List<Mesh> meshes=new List<Mesh>();
    readonly List<Light> hearths=new List<Light>();
    readonly List<Vector3> ambientSpots=new List<Vector3>();
    readonly Dictionary<string,AudioClip> clips=new Dictionary<string,AudioClip>();
    readonly AudioSource[] voices=new AudioSource[12];
    Camera listener;
    float nextLight, nextAmbient;
    int nextVoice, ambientIndex;
    bool mine;

    public static DungeonAtmosphere Build(int destination, string[] plan, Transform parent)
    {
        var art = new GameObject(destination==0 ? "광산 지층과 지보공" : "지하 성소 석공 장식").AddComponent<DungeonAtmosphere>();
        art.transform.SetParent(parent,false);
        art.mine=destination==0;
        art.Dress(plan);
        return art;
    }

    static bool Open(string[] plan,int x,int z) => z>=0 && z<plan.Length && x>=0 && x<plan[z].Length && plan[z][x]!='#';
    static Vector3 Tile(int x,int z) => new Vector3((x-9)*4f,0,z*4f-4f);
    static float Sample(int x,int z,int salt)
    {
        unchecked
        {
            uint bits=(uint)(x*92837111 ^ z*689287499 ^ salt*283923481);
            bits ^= bits>>15; bits *= 2246822519u; bits ^=bits>>13;
            return (bits&65535)/65535f;
        }
    }
    static readonly Vector3[] Normals={Vector3.forward, Vector3.right, Vector3.back, Vector3.left};
    static readonly int[] DX={0,1,0,-1}, DZ={1,0,-1,0};

    void Dress(string[] plan)
    {
        Material surface=Resources.Load<Material>("DungeonAtlas");
        Material glow=Resources.Load<Material>("DungeonEmbers");
        if (!surface) surface=Resources.Load<Material>("GuildSurface");
        if (!glow) glow=surface;
        RenderSettings.ambientLight=mine ? new Color(.33f,.32f,.31f) : new Color(.33f,.36f,.40f);
        RenderSettings.fogColor=mine ? new Color(.12f,.115f,.105f) : new Color(.105f,.13f,.16f);
        RenderSettings.fogStartDistance=12; RenderSettings.fogEndDistance=46;
        if(RenderSettings.sun) RenderSettings.sun.intensity=mine ? .27f : .31f;
        foreach(var light in transform.parent.GetComponentsInChildren<Light>())
            if(light.type==LightType.Point) { light.range=Mathf.Min(light.range,7.5f); light.intensity=1.7f; }

        const int sector=5;
        for(int sz=0;sz<plan.Length;sz+=sector)
        for(int sx=0;sx<plan[0].Length;sx+=sector)
        {
            var batch=new Batch(); var flames=new Batch();
            for(int z=sz;z<Mathf.Min(sz+sector,plan.Length);z++)
            for(int x=sx;x<Mathf.Min(sx+sector,plan[z].Length);x++)
            {
                if(!Open(plan,x,z)) continue;
                Vector3 p=Tile(x,z);
                float pick=Sample(x,z,113);
                // Decoration stops at the wagon's loading ground.
                if(z<3) { Floor(batch,p,Surface.Shale,x,z); continue; }
                char room=plan[z][x];
                Floor(batch,p,mine ? Surface.Shale : Surface.Flags,x,z);
                Ceiling(batch,p,x,z);
                for(int side=0;side<4;side++)
                {
                    if(Open(plan,x+DX[side],z+DZ[side])) continue;
                    Vector3 inside=-Normals[side], right=Vector3.Cross(Vector3.up,inside);
                    Vector3 wall=p-inside*1.70f;
                    float choice=Sample(x,z,side+91);
                    Face(batch,wall,inside,right,x,z,side,choice);
                    if(room!='h' && room!='*' && !mine && choice>.75f)
                        Banner(batch,wall+inside*.17f,right,inside,(x+z)%2==0);
                    if(room!='h' && room!='*' && choice<.22f && CanPlaceLamp(wall))
                        Sconce(batch,flames,wall,inside,right);
                    if(choice>.78f) ambientSpots.Add(wall+inside*.4f+Vector3.up*2.8f);
                }
                bool narrowX=!Open(plan,x-1,z) && !Open(plan,x+1,z);
                bool narrowZ=!Open(plan,x,z-1) && !Open(plan,x,z+1);
                if(narrowX || narrowZ)
                {
                    Vector3 along=narrowX ? Vector3.forward : Vector3.right;
                    Vector3 across=Vector3.Cross(Vector3.up,along);
                    if(mine) MinePassage(batch,p,across,along,(narrowX ? z : x)%2==1 || z==3);
                    else if(pick>.43f || z==3) Arch(batch,p,across,along);
                }
            }
            PutMesh(batch,surface,"건축과 지층 "+sx+"·"+sz,false);
            PutMesh(flames,glow,"등잔 불씨 "+sx+"·"+sz,true);
        }
        nextAmbient=Time.time+4.5f;
    }

    void PutMesh(Batch batch,Material material,string title,bool emissive)
    {
        if(batch.Empty) return;
        var mesh=batch.Finish(title);
        meshes.Add(mesh);
        var obj=new GameObject(title,typeof(MeshFilter),typeof(MeshRenderer));
        obj.transform.SetParent(transform,false);
        obj.GetComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=obj.GetComponent<MeshRenderer>();
        renderer.sharedMaterial=material;
        renderer.shadowCastingMode=emissive ? ShadowCastingMode.Off : ShadowCastingMode.On;
        renderer.receiveShadows=!emissive;
    }

    void Floor(Batch b,Vector3 p,Surface s,int x,int z)
    {
        p.y=.008f;
        Vector3 a=Vector3.forward*2, r=Vector3.right*2;
        if((x+z)%2==0) b.Quad(s,p-r-a,p-r+a,p+r+a,p+r-a);
        else b.Quad(s,p+r+a,p+r-a,p-r-a,p-r+a);
        if(mine && Sample(x,z,32)>.79f)
        {
            var c=p+new Vector3(.5f,.014f,.35f);
            const int sides=7;
            for(int i=0;i<sides;i++)
            {
                float u=2*Mathf.PI*i/sides,v=2*Mathf.PI*(i+1)/sides;
                Vector3 left=new Vector3(Mathf.Sin(u)*1.13f,0,Mathf.Cos(u)*.56f);
                Vector3 right=new Vector3(Mathf.Sin(v)*1.13f,0,Mathf.Cos(v)*.56f);
                b.PoolTriangle(c,left,right);
            }
        }
    }
    void Ceiling(Batch b,Vector3 p,int x,int z)
    {
        p.y=4.56f;
        var a=p+new Vector3(-2,0,-2); var c=p+new Vector3(2,0,2);
        b.Quad(mine ? Surface.Rock : Surface.Soot,a,p+new Vector3(2,0,-2),c,p+new Vector3(-2,0,2));
    }

    void Face(Batch b,Vector3 p,Vector3 n,Vector3 t,int x,int z,int side,float choice)
    {
        Surface s=mine ? (choice>.80f ? Surface.Ore : Surface.Rock) : Surface.Masonry;
        if(!mine)
        {
            b.Quad(s,p-t*2,p+t*2,p+t*2+Vector3.up*4.63f,p-t*2+Vector3.up*4.63f);
            return;
        }
        // A relief grid breaks the torchlit silhouette without moving any level colliders.
        const int wide=4, high=4;
        Vector3 Corner(int u,int v)
        {
            bool middle=u>0 && u<wide && v>0 && v<high;
            float uneven=Sample(x*wide+u,z*high+v,side+18);
            float across=-2+u+(middle ? (uneven-.5f)*.32f : 0);
            float h=4.63f*v/high+(middle ? (Sample(x+u,z+v,side+16)-.5f)*.35f : 0);
            return p+t*across+Vector3.up*h+n*(middle ? .012f+.22f*uneven*uneven : 0);
        }
        for(int v=0;v<high;v++)
        for(int u=0;u<wide;u++)
            b.Quad(s,Corner(u,v),Corner(u+1,v),Corner(u+1,v+1),Corner(u,v+1),
                u/(float)wide,v/(float)high,(u+1f)/wide,(v+1f)/high);
        if(choice>.80f)
        {
            // Broken copper crystal faces emerge along a diagonal fracture, inside the wall edge.
            for(int j=0;j<3;j++)
            {
                Vector3 root=p+t*(j*.28f-.45f)+Vector3.up*(1.44f+.18f*j);
                b.StonePoint(j==1?Surface.Brass:Surface.Ore,root,
                    root+n*(.29f+.10f*j)+t*(.12f*(j-1))+Vector3.up*.17f,.09f+.018f*j);
            }
        }
        if(choice<.46f)
        {
            Vector3 root=p+t*(choice*3-1)+n*.31f+Vector3.up*4.59f;
            b.StonePoint(Surface.Rock,root,root+n*.10f-Vector3.up*(.52f+.70f*choice),.27f);
            b.StonePoint(Surface.Rock,root+t*.32f,root+t*.39f-Vector3.up*.32f,.15f);
        }
    }

    void MinePassage(Batch b,Vector3 p,Vector3 cross,Vector3 along,bool framed)
    {
        foreach(float side in new[]{-1f,1f})
        {
            Vector3 rail=p+cross*(side*.68f)+Vector3.up*.085f;
            b.Beam(Surface.Iron,rail-along*2,rail+along*2,.105f,.034f);
        }
        for(int i=-1;i<=1;i++)
        {
            Vector3 sleeper=p+along*(i*1.32f)+Vector3.up*.042f;
            b.Beam(Surface.Timber,sleeper-cross,sleeper+cross,.19f,.056f);
        }
        Vector3 anchor=p+cross*1.52f+Vector3.up*3.17f;
        Vector3 last=anchor-along*2;
        for(int i=1;i<=4;i++)
        {
            float t=i/4f;
            Vector3 next=anchor+along*(4*t-2)-Vector3.up*(.22f*Mathf.Sin(Mathf.PI*t));
            b.Beam(Surface.Rope,last,next,.041f,.041f);
            last=next;
        }
        if(!framed) return;
        for(int k=-1;k<=1;k+=2)
        {
            Vector3 foot=p+cross*(k*1.69f);
            Vector3 cap=p+cross*(k*1.57f)+Vector3.up*3.79f;
            b.Beam(Surface.Timber,foot,cap,.28f,.24f);
            b.Beam(Surface.Iron,foot+Vector3.up*.25f,foot+Vector3.up*.45f,.30f,.26f);
            b.Beam(Surface.Timber,cap-Vector3.up*.8f,cap-cross*(k*.68f),.16f,.20f);
            b.Beam(Surface.Iron,cap-Vector3.up*.15f,cap+Vector3.up*.04f,.32f,.29f);
        }
        Vector3 lintel=p+Vector3.up*3.92f;
        b.Beam(Surface.Timber,lintel-cross*1.86f,lintel+cross*1.86f,.34f,.26f);
    }

    void Arch(Batch b,Vector3 p,Vector3 cross,Vector3 along)
    {
        Vector3 center=p+Vector3.up*2.29f, d=along*.22f;
        foreach(float side in new[]{-1f,1f})
        {
            var pier=p+cross*(1.72f*side);
            b.Beam(Surface.Limestone,pier,pier+Vector3.up*2.29f,.35f,.48f);
            b.Beam(Surface.Carved,pier+Vector3.up*2.10f,pier+Vector3.up*2.30f,.45f,.54f);
            b.Beam(Surface.Limestone,pier,pier+Vector3.up*.24f,.47f,.56f);
        }
        for(int i=0;i<11;i++)
        {
            float a=Mathf.PI*i/11+.006f, z=Mathf.PI*(i+1)/11-.006f;
            Vector3 u=cross*Mathf.Cos(a)+Vector3.up*Mathf.Sin(a);
            Vector3 v=cross*Mathf.Cos(z)+Vector3.up*Mathf.Sin(z);
            float outer=i==5?1.99f:1.89f;
            Vector3 a0=center+u*1.55f,a1=center+u*outer,b0=center+v*1.55f,b1=center+v*outer;
            Surface stone=i==5 ? Surface.Carved : Surface.Limestone;
            b.Quad(stone,a0+d,a1+d,b1+d,b0+d);
            b.Quad(stone,b0-d,b1-d,a1-d,a0-d);
            b.Quad(stone,a0-d,a0+d,b0+d,b0-d);
            b.Quad(stone,b1-d,b1+d,a1+d,a1-d);
            b.Quad(stone,a1-d,a1+d,a0+d,a0-d);
            b.Quad(stone,b0-d,b0+d,b1+d,b1-d);
        }
    }

    void Banner(Batch b,Vector3 p,Vector3 t,Vector3 n,bool wine)
    {
        Vector3 rod=p+Vector3.up*3.72f+n*.09f;
        b.Beam(Surface.Brass,rod-t*.66f,rod+t*.66f,.065f,.065f);
        const int pleats=6;
        Vector3 Fold(int i,bool hem)
        {
            float u=i/(float)pleats;
            return rod + t*((u-.5f)*1.06f) + n*(.04f + .08f*Mathf.Sin(u*Mathf.PI*4.6f)) -
                   Vector3.up*(hem ? 1.54f+.41f*(1-Mathf.Abs(u*2-1))+.06f*(i%2) : .035f);
        }
        for(int i=0;i<pleats;i++)
            b.Quad(wine ? Surface.Crimson : Surface.Teal,Fold(i,true),Fold(i+1,true),Fold(i+1,false),Fold(i,false),
                i/(float)pleats,0,(i+1f)/pleats,1,true);
    }

    bool CanPlaceLamp(Vector3 p)
    {
        foreach(var l in hearths) if((l.transform.localPosition-p).sqrMagnitude<12*12) return false;
        return true;
    }
    void Sconce(Batch b,Batch flames,Vector3 wall,Vector3 n,Vector3 t)
    {
        Vector3 fix=wall+n*.17f+Vector3.up*2.76f, center=fix+n*.37f-Vector3.up*.19f;
        b.Beam(Surface.Iron,fix-Vector3.up*.28f,fix+Vector3.up*.14f,.16f,.12f);
        b.Beam(Surface.Iron,fix,center+Vector3.up*.23f,.07f,.08f);
        b.Beam(Surface.Brass,center-Vector3.up*.18f,center-Vector3.up*.12f,.30f,.30f);
        b.Beam(Surface.Iron,center+Vector3.up*.12f,center+Vector3.up*.19f,.29f,.29f);
        for(int i=0;i<4;i++)
        {
            float a=i*Mathf.PI*.5f+.785f;
            Vector3 rim=(t*Mathf.Cos(a)+n*Mathf.Sin(a));
            b.Beam(Surface.Iron,center+rim*.15f-Vector3.up*.14f,center+rim*.12f+Vector3.up*.15f,.023f,.023f);
        }
        flames.Beam(Surface.Amber,center-Vector3.up*.105f,center+Vector3.up*.095f,.108f,.108f);
        var o=new GameObject("등잔의 빛");
        o.transform.SetParent(transform,false); o.transform.localPosition=center+n*.18f;
        var light=o.AddComponent<Light>();
        light.type=LightType.Point; light.shadows=LightShadows.None;
        light.color=mine ? new Color(1,.61f,.31f) : new Color(1,.72f,.46f);
        light.range=mine ? 7.6f : 8.2f; light.intensity=1.1f;
        hearths.Add(light);
    }

    void Update()
    {
        if(Time.time<nextLight) return;
        nextLight=Time.time+.1f;
        if(!listener || !listener.isActiveAndEnabled) listener=Camera.main;
        if(!listener) return;
        Vector3 here=listener.transform.position;
        for(int i=0;i<hearths.Count;i++)
        {
            var l=hearths[i]; l.enabled=(l.transform.position-here).sqrMagnitude<22*22;
            if(l.enabled) l.intensity=1.28f+.25f*Mathf.Sin(Time.time*6.3f+i*2.13f)+.12f*Mathf.Sin(Time.time*10.7f+i);
        }
        if(Time.time<nextAmbient || ambientSpots.Count==0) return;
        nextAmbient=Time.time+8+6*Sample(ambientIndex++,mine?9:31,54);
        for(int i=0;i<ambientSpots.Count;i++)
        {
            int j=(i+ambientIndex*17)%ambientSpots.Count;
            Vector3 pos=transform.TransformPoint(ambientSpots[j]);
            float dist=(pos-here).sqrMagnitude;
            if(dist<3*3 || dist>16*16) continue;
            SoundAt(pos,mine && ambientIndex%3==0 ? "creak" : "drip"); break;
        }
    }

    public void SoundAt(Vector3 position,string cue)
    {
        if(cue=="clear") cue="release";
        switch(cue)
        {
            case "rattle": case "slam": case "chest": case "release": case "alarm": case "drip": case "creak": break;
            default: return;
        }
        if(!clips.TryGetValue(cue,out var clip)) clips.Add(cue,clip=MakeCue(cue));
        int slot=nextVoice++%voices.Length;
        if(!voices[slot])
        {
            var s=new GameObject("장면 음원").AddComponent<AudioSource>();
            s.transform.SetParent(transform,false); s.playOnAwake=false; s.spatialBlend=1;
            s.dopplerLevel=0; s.rolloffMode=AudioRolloffMode.Linear;
            voices[slot]=s;
        }
        AudioSource voice=voices[slot];
        bool ambient=cue=="drip" || cue=="creak";
        voice.Stop(); voice.transform.position=position; voice.clip=clip;
        voice.volume=ambient ? .22f : cue=="release" ? .64f : .91f;
        voice.minDistance=2; voice.maxDistance=ambient ? 14f : cue=="alarm" ? 36f : 26f;
        voice.Play();
    }

    static float Tap(float time,float onset,float decay)
    {
        float t=time-onset;
        return t<0 ? 0 : (1-Mathf.Exp(-350*t))*Mathf.Exp(-decay*t);
    }
    static float Tone(float phase) => Mathf.Sin(phase*2*Mathf.PI);
    static AudioClip MakeCue(string cue)
    {
        const int rate=22050;
        float duration=cue=="alarm" ? 1.43f : cue=="creak" ? 1.25f : cue=="drip" ? .53f : .93f;
        var samples=new float[Mathf.CeilToInt(rate*duration)];
        var noise=new System.Random(75);
        float low=0;
        for(int i=0;i<samples.Length;i++)
        {
            float t=i/(float)rate, white=(float)noise.NextDouble()*2-1;
            low+=.14f*(white-low);
            float v;
            switch(cue)
            {
                case "rattle":
                    v=(Tap(t,0,16)+.75f*Tap(t,.145f,20)+.82f*Tap(t,.28f,14))*
                        (.41f*Tone(786*t)+.25f*Tone(1217*t)+.23f*white); break;
                case "slam":
                    v=Tap(t,0,10)*(.78f*Tone(103*t-52*t*t)+.72f*low)+
                        .37f*Tap(t,.082f,18)*Tone(289*t)+.42f*Tap(t,.19f,13)*low; break;
                case "chest":
                    v=Tap(t,0,35)*(.56f*Tone(944*t)+.36f*white)+
                        .31f*Tap(t,.12f,4)*(Tone(187*t+8*t*t+.09f*Tone(16*t))+.33f*low)+
                        .39f*Tap(t,.57f,17)*Tone(121*t); break;
                case "release":
                    v=.46f*Tap(t,0,13)*(Tone(345*t)+.3f*low)+.38f*Tap(t,.105f,10)*Tone(524*t)+
                        .37f*Tap(t,.27f,8)*Tone(697*t); break;
                case "alarm":
                    float breath=Tap(t,0,2.5f)*Mathf.Clamp01((.67f-t)*15)+Tap(t,.72f,2.4f);
                    float phase=155*t+6*t*t+.06f*Tone(t*4);
                    v=breath*(.50f*Tone(phase)+.21f*Tone(phase*2)+.12f*Tone(phase*3)+.33f*low); break;
                case "creak":
                    v=.32f*Mathf.Sin(Mathf.PI*t/duration)*(Tone(104*t+19*t*t+.19f*Tone(14*t))+.45f*low); break;
                default:
                    v=.54f*Tap(t,0,16)*Tone(826*t-410*t*t)+.31f*Tap(t,.12f,15)*Tone(773*t); break;
            }
            samples[i]=Mathf.Clamp(v,-.95f,.95f)*Mathf.Clamp01((duration-t)*40);
        }
        var clip=AudioClip.Create("지하 · "+cue,samples.Length,1,rate,false);
        clip.SetData(samples,0); return clip;
    }
    void OnDestroy()
    {
        foreach(var mesh in meshes) if(mesh) Destroy(mesh);
        foreach(var clip in clips.Values) if(clip) Destroy(clip);
    }
}
