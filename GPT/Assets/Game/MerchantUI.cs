using System.Collections.Generic;
using UnityEngine;

public partial class MerchantGame
{
    static readonly Color Ink = new Color(.055f,.075f,.078f,.96f);
    static readonly Color Slate = new Color(.12f,.16f,.16f,.97f);
    static readonly Color Gold = new Color(.9f,.72f,.40f);
    static readonly Color Paper = new Color(.96f,.93f,.84f);
    static readonly Color Muted = new Color(.71f,.77f,.73f);
    static readonly Color Green = new Color(.19f,.34f,.29f);
    GUIStyle letter;
    Font gameFont;
    float uiW,uiH;
    Vector2 lotScroll;

    void OnGUI()
    {
        if (gameFont == null) gameFont = Font.CreateDynamicFontFromOSFont(new[]{"Malgun Gothic","Apple SD Gothic Neo","Noto Sans CJK KR","Arial"},18);
        if (letter == null) letter = new GUIStyle(GUI.skin.label) { font=gameFont, clipping=TextClipping.Clip, padding=new RectOffset(0,0,0,0) };
        float scale = Mathf.Min(Screen.width/1024f, Screen.height/690f);
        if (scale <= 0) return;
        var saved = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale,scale,1));
        uiW = Screen.width/scale; uiH=Screen.height/scale;
        if (!party.Connected) Title();
        else if (waitingForState) BoxMessage("원정대 장부를 받는 중…");
        else if (Ending) EndCard();
        else
        {
            Hud();
            if (panel == "pause") Pause();
            else if (panel != "") FacilityCard();
        }
        if (party.Connected && !waitingForState) DrawPersonalFeedback();
        GUI.matrix=saved;
    }

    static void Fill(Rect r,Color c)
    {
        Color old=GUI.color; GUI.color=c; GUI.DrawTexture(r,Texture2D.whiteTexture); GUI.color=old;
    }
    void Write(Rect r,string s,int size,Color tone, bool bold=false,TextAnchor align=TextAnchor.MiddleLeft)
    {
        letter.fontSize=size;
        letter.fontStyle=bold ? FontStyle.Bold : FontStyle.Normal;
        letter.alignment=align;
        letter.normal.textColor=tone;
        GUI.Label(r,s,letter);
    }
    bool Button(float x,float y,float w,float h,string s,bool accent=false,bool enabled=true)
    {
        var rect=new Rect(x,y,w,h);
        bool hover=enabled && rect.Contains(Event.current.mousePosition);
        Fill(rect, !enabled ? new Color(.14f,.16f,.16f) : hover ? new Color(.34f,.39f,.32f) : accent ? Green : Slate);
        if(accent) Fill(new Rect(x,y,3,h),Gold);
        Write(new Rect(x+10,y,w-20,h),s,17,enabled ? Paper : Muted,accent,TextAnchor.MiddleCenter);
        return enabled && GUI.Button(rect,GUIContent.none,GUIStyle.none);
    }
    void Title()
    {
        float x=44,y=(uiH-480)/2;
        Fill(new Rect(0,0,452,uiH),Ink);
        Fill(new Rect(x,y,48,3),Gold);
        Write(new Rect(x,y+24,365,75),"던전 상인",56,Paper,true);
        Write(new Rect(x,y+111,365,28),"세 번의 원정 안에 길드 상납금을 마련하세요.",16,Muted);
        if(Button(x,y+173,354,49,"혼자 시작",true)) StartSession(0);
        if(Button(x,y+232,354,45,"협동 방 만들기")) StartSession(1);
        Write(new Rect(x,y+312,354,26),"참가할 호스트의 IPv4 주소",15,Muted);
        GUI.SetNextControlName("address");
        var fieldStyle=new GUIStyle(GUI.skin.textField) { font=gameFont,fontSize=18,alignment=TextAnchor.MiddleLeft };
        address=GUI.TextField(new Rect(x,y+344,238,42),address,128,fieldStyle);
        if(Button(x+246,y+344,108,42,"참가")) StartSession(2);
        Write(new Rect(x,y+398,365,46),party.Status,14,Gold);
        if(Button(x,uiH-48,86,30,"종료")) Application.Quit();
    }
    void BoxMessage(string text)
    {
        var r=new Rect((uiW-440)/2,(uiH-70)/2,440,70); Fill(r,Ink);
        Write(r,text,19,Paper,true,TextAnchor.MiddleCenter);
    }

    void Hud()
    {
        bool inField=run.stage==Stage.Expedition;
        int count=0; foreach(bool p in party.Present) if(p) count++;
        string place=inField ? Destinations[run.destination] : "상인의 마을";
        Fill(new Rect(16,16,272,77),Ink);
        Fill(new Rect(16,16,3,77),Gold);
        Write(new Rect(30,21,245,32),place,22,Paper,true);
        Write(new Rect(30,54,245,28),"원정  "+run.outings+" / 3     금고  "+run.purse+" / "+RunState.Quota+" G",15,Gold);
        int id = party.LocalId;
        int hp = health[id];
        bool hidden = inField && hp > 0 && world.Hidden(party.Positions[id],party.EyeHeights[id]);
        float right = uiW - 216;
        Fill(new Rect(right,16,200,inField ? 97 : 38),Ink);
        Write(new Rect(right+12,18,100,31),"용병단  "+count+" / 4",15,Muted);
        if (inField)
        {
            string alert = hidden ? "은신 중" : pursuedHere ? "추격 중" : Time.unscaledTime < escapedUntil ? "따돌렸다" : "";
            if (alert!="") Write(new Rect(right+105,18,82,31),alert,15,pursuedHere&&!hidden ? Wound : Gold,true,TextAnchor.MiddleRight);
            Write(new Rect(right+12,44,92,32),"체력  "+hp+" / 3",19,Paper,true);
            for (int i=0; i<3; i++)
                Fill(new Rect(right+116+24*i,54,20,13),i<hp ? new Color(.89f,.39f,.30f) : Slate);
            Write(new Rect(right+12,75,75,26),"지구력",14,Muted);
            Fill(new Rect(right+87,85,98,6),Slate);
            Fill(new Rect(right+87,85,98*party.Stamina,6), party.Stamina < .36f ? Wound : Gold);
        }

        if(panel!="") return;
        float mid=uiW/2;
        if(inField && health[party.LocalId] > 0)
        {
            Fill(new Rect(mid-2,uiH/2-2,4,4),Paper);
            string focus=cart.Prompt(id,party.Eye(id),party.Aims[id]*Vector3.forward);
            string prompt="";
            if(Closing) prompt="뒷문을 닫는 중  ·  생존자는 마차 곁에 모이세요";
            else if(cart.IsHolding(id))
            {
                string use=cart.HeldUse(id);
                string verb=use=="sword" ? "    좌클릭  베기" : use=="shield" ? "    좌클릭  방어" :
                            use=="potion" ? "    좌클릭  마시기" : "";
                string pack=cart.CanBelt(cart.HeldItem(id)) ? "    B  보관" : "    양손 짐";
                prompt=focus+verb+pack+"    R  회전    Q  놓기    T  던지기";
            }
            else if(cart.ClosedCache(party.Eye(id),party.Aims[id]*Vector3.forward)>=0)
                prompt="잠긴 빗장 풀기    E  상자 열기";
            else if(focus!="") prompt=focus+"    E  집기";
            if(!Closing && cart.Near(party.Positions[id])) prompt+=(prompt==""?"":"     ·     ")+"G  뒷문 닫고 귀환";
            if(prompt!="") Strip(prompt,uiH-153);
            Belt(id);
        }
        else if(inField) Strip("전사  ·  생존한 동료를 관전하는 중",uiH-108);
        else
        {
            Marker(world.Board,"의뢰 게시판"); Marker(world.Appraisal,"감정대");
            Marker(world.Stall,"가판대"); Marker(world.Recruit,"용병 고용소");
            string facility=Facility(party.LocalId);
            if(facility!="") Strip("E   "+FacilityName(facility),uiH-108);
            else if(run.outings==0) Strip("의뢰 게시판에서 첫 행선지를 고르세요.",uiH-108);
            else if(run.outings==3) Strip("남은 회수품을 감정하고 가판대에 판매 등록하세요.",uiH-108);
        }
        if(Time.unscaledTime<messageUntil && message!="") Strip(message,105);
        string controls=inField
            ? "WASD  이동     Shift  달리기     C  웅크려 은신처 진입     Space  점프     1–4  벨트 선택     F  등불     Esc  메뉴"
            : "WASD  이동     Shift  달리기     E  시설 이용     Esc  메뉴";
        Fill(new Rect(0,uiH-34,uiW,34),new Color(.035f,.05f,.05f,.80f));
        Write(new Rect(12,uiH-34,uiW-24,34),controls,14,Paper,false,TextAnchor.MiddleCenter);
    }
    void Belt(int id)
    {
        const float width=148, gap=4;
        float left=(uiW-4*width-3*gap)/2, top=uiH-101;
        int active=cart.ActiveSlot(id);
        int held=cart.HeldItem(id);
        for(int slot=0;slot<4;slot++)
        {
            float x=left+slot*(width+gap);
            if (slot==1 && held>=0 && !cart.CanBelt(held))
            {
                float span=3*width+2*gap;
                Fill(new Rect(x,top,span,46),Green);
                Fill(new Rect(x,top,span,3),Gold);
                Write(new Rect(x+9,top+4,50,39),"2–4",16,Gold,true);
                Write(new Rect(x+59,top+4,span-163,39),cart.ItemName(held),17,Paper,true);
                Write(new Rect(x+span-99,top+4,88,39),"양손 운반",15,Paper,false,TextAnchor.MiddleRight);
                break;
            }
            bool selected=slot==active;
            int item=cart.SlotItem(id,slot);
            string name=slot==0 ? "등불" : item>=0 ? cart.ItemName(item) : "빈 칸";
            Fill(new Rect(x,top,width,46),selected ? Green : Ink);
            Fill(new Rect(x,top,width,selected ? 3 : 1),selected ? Gold : Slate);
            Write(new Rect(x+7,top+4,21,39),(slot+1).ToString(),15,selected ? Gold : Muted,true);
            Write(new Rect(x+28,top+4,width-32,39),name,15,slot!=0 && item<0 ? Muted : Paper,selected);
        }
    }
    void Marker(Vector3 point,string name)
    {
        if(party.View==null) return;
        var screen=party.View.WorldToViewportPoint(point+Vector3.up*1.3f);
        if(screen.z<1f || screen.x<.07f || screen.x>.93f || screen.y<.14f || screen.y>.82f) return;
        float x=uiW*screen.x-54,y=uiH*(1-screen.y)-10;
        Fill(new Rect(x,y,108,25),new Color(.035f,.05f,.05f,.78f));
        Write(new Rect(x,y,108,25),name,14,Paper,false,TextAnchor.MiddleCenter);
    }
    void Strip(string line,float y)
    {
        float w=Mathf.Min(uiW-64,Mathf.Max(260,line.Length*15+48));
        var r=new Rect((uiW-w)/2,y,w,37); Fill(r,Ink); Write(r,line,16,Paper,false,TextAnchor.MiddleCenter);
    }
    static string FacilityName(string f)
    {
        switch(f) { case "board":return "의뢰 게시판"; case "appraise":return "감정대"; case "stall":return "가판대"; default:return "용병 고용소"; }
    }
    Rect Card(string title,float w,float h)
    {
        Fill(new Rect(0,0,uiW,uiH),new Color(.02f,.035f,.035f,.52f));
        var r=new Rect((uiW-w)/2,(uiH-h)/2,w,h);
        Fill(r,Ink); Fill(new Rect(r.x,r.y,w,3),Gold);
        Write(new Rect(r.x+24,r.y+16,w-120,45),title,28,Paper,true);
        if(Button(r.xMax-82,r.y+22,60,32,"닫기")) panel="";
        return r;
    }
    void Pause()
    {
        var r=Card("원정대",450,240);
        Write(new Rect(r.x+25,r.y+74,400,34),party.Status,16,Gold);
        if(Button(r.x+25,r.y+131,193,49,"계속하기",true)) panel="";
        if(Button(r.x+232,r.y+131,193,49,"방 나가기")) LeaveSession();
    }
    void FacilityCard()
    {
        string here=panel; var r=Card(FacilityName(here),600,424);
        float x=r.x+25,y=r.y+77,w=r.width-50;
        if(here=="board")
        {
            string note=run.outings==3 ? "세 번째 원정이 끝났다. 남은 회수품을 정산하자." : !run.hired ? "다시 떠나려면 용병 고용소에서 대원을 모집하세요." : "행선지를 고르면 용병단이 함께 출발합니다.";
            Write(new Rect(x,y,w,35),note,17,Muted);
            bool ready=run.hired && run.outings<3;
            if(Button(x,y+66,w,62,Destinations[0],true,ready)) Request("depart",0);
            if(Button(x,y+144,w,62,Destinations[1],false,ready)) Request("depart",1);
            Write(new Rect(x,y+245,w,32),"남은 원정  "+(3-run.outings)+"회",17,Gold);
        }
        else if(here=="recruit")
        {
            string state=run.outings==3 ? "이번 계약의 원정이 모두 끝났습니다." : run.hired ? "다음 원정에 나설 인간 용병단이 준비됐습니다." : "다음 원정에 나설 인간 용병단을 모집합니다.";
            Write(new Rect(x,y,w,36),state,17,Paper);
            Write(new Rect(x,y+60,w,35),"공동 금고  "+run.purse+" G",18,Gold);
            Write(new Rect(x,y+103,w,40),"기본 고용비  "+RunState.HireFee+" G  ·  금고가 부족하면 부족분 면제",15,Muted);
            if(Button(x,y+185,w,54,"용병단 재고용   "+run.HireCost+" G",true,!run.hired && run.outings<3)) Request("hire");
        }
        else Lots(here=="appraise",x,y,w);
    }
    void Lots(bool appraisal,float x,float y,float w)
    {
        var visible=new List<Lot>();
        foreach(var lot in run.lots)
            if(appraisal ? lot.status==LotStatus.Unappraised : lot.status==LotStatus.Appraised || lot.status==LotStatus.Listed) visible.Add(lot);
        string label=appraisal ? "실물을 감정하면 모두에게 가격이 공개됩니다." : "감정품을 등록하면 판매 대금이 공동 금고에 들어옵니다.";
        Write(new Rect(x,y,w,30),label,16,Muted);
        if(visible.Count==0) { Write(new Rect(x,y+80,w,45),appraisal ? "감정할 회수품이 없습니다." : "판매할 감정품이 없습니다.",18,Paper); return; }
        var area=new Rect(x,y+44,w,265);
        var content=new Rect(0,0,w-20,Mathf.Max(264,visible.Count*54));
        lotScroll=GUI.BeginScrollView(area,lotScroll,content);
        for(int i=0;i<visible.Count;i++)
        {
            Lot lot=visible[i]; float top=i*54;
            Fill(new Rect(0,top,content.width,48),Slate);
            Write(new Rect(12,top,244,48),lot.name,18,Paper);
            if(!appraisal) Write(new Rect(252,top,96,48),lot.price+" G",17,Gold);
            bool listed=lot.status==LotStatus.Listed;
            if(Button(content.width-141,top+5,136,38,appraisal?"감정하기":listed?"판매 중…":"판매 등록",true,!listed))
                Request(appraisal ? "appraise" : "list",lot.id);
        }
        GUI.EndScrollView();
        if(Time.unscaledTime<messageUntil) Write(new Rect(x,y+312,w,26),message,15,Gold);
    }
    void EndCard()
    {
        Fill(new Rect(0,0,uiW,uiH),new Color(.025f,.045f,.042f,.88f));
        float x=(uiW-530)/2,y=(uiH-265)/2;
        Fill(new Rect(x,y,48,3),Gold);
        Write(new Rect(x,y+21,530,75),run.stage==Stage.Paid ? "상납금을 마련했다" : "길드 계약 종료",42,Paper,true);
        Write(new Rect(x,y+104,530,35),"원정 "+run.outings+"회   ·   최종 금고 "+run.purse+" G   ·   상납 목표 "+RunState.Quota+" G",18,Gold);
        if(Button(x,y+188,300,52,"제목 화면으로",true)) LeaveSession();
    }
}
