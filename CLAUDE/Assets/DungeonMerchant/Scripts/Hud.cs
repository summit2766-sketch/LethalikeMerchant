using System.Net;
using System.Net.Sockets;
using UnityEngine;

/// 화면에 그리는 모든 것: 시작 메뉴, 조준점, 소지품 칸, 마을 시설 창.
/// 세로 720 기준으로 그리고 화면 크기에 맞춰 늘린다.
public sealed class Hud : MonoBehaviour
{
    public static int Panel = -1;   // 열려 있는 시설 창. -1이면 없음.
    private GUIStyle label, title, center, small, button;
    private float W; private const float H = 720f;
    private string lanAddress;
    private Vector2 scroll;

    public static void Open(int kind)
    {
        Panel = kind;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    public static void Close()
    {
        if (Panel < 0) return;
        Panel = -1;
        if (Game.I && Game.I.local) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
    }

    private void Styles()
    {
        if (label != null) return;
        label = new GUIStyle(GUI.skin.label) { fontSize = 16, richText = true, wordWrap = true };
        label.normal.textColor = Color.white;
        small = new GUIStyle(label) { fontSize = 13 };
        title = new GUIStyle(label) { fontSize = 24, fontStyle = FontStyle.Bold };
        center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
        button = new GUIStyle(GUI.skin.button) { fontSize = 16, richText = true };
    }

    private static void Fill(Rect r, Color c)
    {
        var old = GUI.color; GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    private void Shadowed(Rect r, string text, GUIStyle style)
    {
        var old = GUI.color; GUI.color = new Color(0, 0, 0, 0.8f);
        GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), text, style);
        GUI.color = old;
        GUI.Label(r, text, style);
    }

    private void OnGUI()
    {
        var g = Game.I;
        if (!g) return;
        Styles();
        float scale = Screen.height / H;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        W = Screen.width / scale;

        if (g.phase == Phase.Menu) { Menu(g); return; }
        var me = g.local;
        if (!me) return;

        WorldLabels(g, me, scale);
        Status(g, me);
        if (g.InDungeon) Belt(g, me);
        if (Panel >= 0) Facility(g);
        else if (Cursor.lockState != CursorLockMode.Locked) Paused(g);
        else Crosshair(me);

        if (Time.time < g.bannerUntil) Shadowed(new Rect(0, 110, W, 40), g.banner, center);
        if (me.hurtFlash > 0f) Fill(new Rect(0, 0, W, H), new Color(0.8f, 0f, 0f, me.hurtFlash * 0.5f));
        if (!me.alive) Shadowed(new Rect(0, H / 2 - 60, W, 40), "쓰러졌다. 남은 동료를 지켜본다.", center);
    }

    private void Menu(Game g)
    {
        var box = new Rect(W / 2 - 190, 150, 380, 400);
        Fill(box, new Color(0, 0, 0, 0.72f));
        GUILayout.BeginArea(new Rect(box.x + 24, box.y + 20, box.width - 48, box.height - 40));
        GUILayout.Label("던전 상인", title);
        GUILayout.Label("첫 사이클 시험판", small);
        GUILayout.Space(16);
        if (g.joining) GUILayout.Label("호스트에 접속하는 중…", label);
        else
        {
            if (GUILayout.Button("혼자 시작", button, GUILayout.Height(40))) g.StartSession(NetMode.Solo);
            GUILayout.Space(6);
            if (GUILayout.Button("방 만들기 (최대 4명)", button, GUILayout.Height(40))) g.StartSession(NetMode.Host);
            GUILayout.Space(14);
            GUILayout.Label("호스트 주소", small);
            g.address = GUILayout.TextField(g.address, GUILayout.Height(28));
            if (GUILayout.Button("참가", button, GUILayout.Height(40))) g.StartSession(NetMode.Client);
        }
        if (!string.IsNullOrEmpty(g.menuNotice)) { GUILayout.Space(10); GUILayout.Label("<color=#ffb070>" + g.menuNotice + "</color>", label); }
        GUILayout.FlexibleSpace();
        GUILayout.Label("WASD 이동 · Shift 달리기 · C 웅크리기 · Z 엎드리기 · Space 점프\n1~4 칸 선택 · E 줍기/열기 · Q 내려놓기 · 우클릭 던지기\nF 밀치기 · 좌클릭 검", small);
        GUILayout.EndArea();
    }

    private void Status(Game g, Merc me)
    {
        var l = g.ledger;
        Fill(new Rect(12, 12, 250, 92), new Color(0, 0, 0, 0.5f));
        GUI.Label(new Rect(22, 16, 240, 24), "금고  <b>" + l.gold + "G</b>", label);
        GUI.Label(new Rect(22, 40, 240, 24), "상납  " + l.Quota + "G", label);
        GUI.Label(new Rect(22, 64, 240, 24), l.Overdue ? "<color=#ff8060>상납 기한</color>" : "기한까지 원정 " + l.expeditionsLeft + "회", label);
        string where = g.InDungeon ? "던전" : "마을";
        GUI.Label(new Rect(W - 190, 14, 180, 24), where + " · " + g.mercs.Count + "/" + Net.MaxPlayers + "명", label);

        if (!g.InDungeon) return;
        Bar(new Rect(20, H - 54, 220, 14), me.hp / (float)Mathf.Max(1, me.maxHp), new Color(0.80f, 0.20f, 0.20f), "체력 " + me.hp + "/" + me.maxHp);
        Bar(new Rect(20, H - 32, 220, 14), me.stamina, new Color(0.85f, 0.75f, 0.25f), "기력");
    }

    private static string Wear(Loot.Def d, int durability, string lead)
    {
        if (d.maxDurability <= 0) return "";
        return lead + (d.fragile ? "상태 " + durability + "%" : durability + "/" + d.maxDurability);
    }

    private void Bar(Rect r, float fill, Color c, string text)
    {
        Fill(r, new Color(0, 0, 0, 0.6f));
        Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(fill), r.height), c);
        GUI.Label(new Rect(r.xMax + 8, r.y - 5, 160, 22), text, small);
    }

    private void Belt(Game g, Merc me)
    {
        const float size = 74f, gap = 6f;
        float x0 = W / 2 - (size * 4 + gap * 3) / 2, y = H - size - 14;
        bool both = me.twoHanded >= 0;
        for (int i = 0; i < Merc.Slots; i++)
        {
            var r = new Rect(x0 + i * (size + gap), y, size, size);
            bool on = !both && me.selected == i;
            Fill(r, on ? new Color(0.85f, 0.70f, 0.30f, 0.85f) : new Color(0, 0, 0, 0.6f));
            Fill(new Rect(r.x + 3, r.y + 3, size - 6, size - 6), new Color(0.12f, 0.12f, 0.12f, 0.9f));
            string text = i == 0 ? "횃불" : "";
            if (i > 0 && g.loot.TryGetValue(me.slots[i], out var item))
                text = item.Info.name + Wear(item.Info, item.durability, "\n");
            GUI.Label(new Rect(r.x + 6, r.y + 4, 20, 20), (i + 1).ToString(), small);
            var c = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(r.x + 4, r.y + 14, size - 8, size - 18), text, c);
        }
        if (both && g.loot.TryGetValue(me.twoHanded, out var big))
            Shadowed(new Rect(0, y - 34, W, 28), "두 손으로 운반 중: " + big.Info.name + "  (Q 내려놓기 · 횃불을 들 수 없다)", center);
    }

    private void Crosshair(Merc me)
    {
        Fill(new Rect(W / 2 - 2, H / 2 - 2, 4, 4), new Color(1, 1, 1, 0.8f));
        string prompt = null;
        if (me.aimLoot)
        {
            var d = me.aimLoot.Info;
            prompt = "E  " + d.name + (d.twoHanded ? "  · 두 손" : "") + "  · " + d.weight + "kg" + (d.fragile ? "  · 깨지기 쉬움" : "") + Wear(d, me.aimLoot.durability, "  ");
        }
        else if (me.aimThing) prompt = me.aimThing.prompt;
        if (prompt != null) Shadowed(new Rect(0, H / 2 + 26, W, 28), prompt, center);
        if (me.Hidden) Shadowed(new Rect(0, H - 150, W, 28), "<color=#7fe0d0>은신 중</color>", center);
        else if (me.alive && Game.I.InDungeon)
        {
            int zone = World.HideZone(me.transform.position);
            if (zone >= 0)
            {
                var hide = World.Hides[zone];
                string lack = hide.door && hide.door.open ? "옷장 문을 닫아야 숨는다 · E"
                    : hide.need == 2 && !me.prone ? "엎드려야 숨는다 · Z"
                    : hide.need == 1 && !me.crouch && !me.prone ? "웅크려야 숨는다 · C"
                    : "횃불 빛이 새어 나간다 · 2~4번으로 횃불 넣기";
                Shadowed(new Rect(0, H - 150, W, 28), "<color=#ffb060>" + lack + "</color>", center);
            }
        }
    }

    private void WorldLabels(Game g, Merc me, float scale)
    {
        var cam = me.cam;
        if (!g.InDungeon)
            foreach (var s in World.Stations) WorldText(cam, s.transform.position + Vector3.up * 2.4f, s.label, 30f, scale);
        else
        {
            int cargo = 0;
            foreach (var item in g.loot.Values) if (item.state == Loot.St.World && World.Wagon.Contains(item.transform.position)) cargo++;
            WorldText(cam, World.WagonPos + Vector3.up * 2.6f, "짐마차 · " + cargo + "점", 25f, scale);
            foreach (var f in g.monsters.Values)
            {
                string mark = f.state == Monster.S.Investigate ? "?" : f.state >= Monster.S.Chase && f.state != Monster.S.Dead ? "!" : null;
                if (mark != null && !Physics.Linecast(cam.transform.position, f.Head, World.SolidMask)) WorldText(cam, f.Head, mark, 30f, scale);
            }
        }
    }

    private void WorldText(Camera cam, Vector3 at, string text, float range, float scale)
    {
        var p = cam.WorldToScreenPoint(at);
        if (p.z <= 0f || p.z > range) return;
        Shadowed(new Rect(p.x / scale - 100, (Screen.height - p.y) / scale - 14, 200, 28), text, center);
    }

    private void Paused(Game g)
    {
        var box = new Rect(W / 2 - 160, H / 2 - 110, 320, 220);
        Fill(box, new Color(0, 0, 0, 0.75f));
        GUILayout.BeginArea(new Rect(box.x + 20, box.y + 16, box.width - 40, box.height - 32));
        GUILayout.Label("잠시 멈춤", title);
        if (Net.Mode == NetMode.Host) GUILayout.Label("호스트 주소  " + LanAddress() + "  · UDP " + Net.Port, small);
        GUILayout.Space(10);
        if (GUILayout.Button("계속", button, GUILayout.Height(38))) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        GUILayout.Space(6);
        if (GUILayout.Button(Net.Mode == NetMode.Client ? "방 나가기" : "끝내고 메뉴로", button, GUILayout.Height(38))) g.EndSession(null);
        GUILayout.EndArea();
    }

    private string LanAddress()
    {
        if (lanAddress != null) return lanAddress;
        lanAddress = "127.0.0.1";
        try
        {
            foreach (var ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip)) { lanAddress = ip.ToString(); break; }
        }
        catch { }
        return lanAddress;
    }

    // ───────── 마을 시설 ─────────

    private void Facility(Game g)
    {
        var l = g.ledger;
        var box = new Rect(W / 2 - 280, 90, 560, 520);
        Fill(box, new Color(0.05f, 0.05f, 0.06f, 0.92f));
        GUILayout.BeginArea(new Rect(box.x + 24, box.y + 18, box.width - 48, box.height - 36));
        switch (Panel)
        {
            case Interactable.Tavern:
                GUILayout.Label("용병 주점", title);
                GUILayout.Label("던전에는 고용한 용병이 들어간다. 계약은 원정 한 번이고, 고용비는 출발할 때 낸다.", small);
                GUILayout.Space(10);
                for (int i = 0; i < Ledger.Tiers.Length; i++)
                {
                    var t = Ledger.Tiers[i];
                    string mark = l.tier == i ? "<color=#ffd070>● 계약 중</color>  " : "";
                    if (GUILayout.Button(mark + t.name + "  —  " + t.cost + "G\n<size=13>" + t.note + "</size>", button, GUILayout.Height(58)))
                        g.Request(new Req(Req.Hire, i));
                }
                break;

            case Interactable.Board:
                GUILayout.Label("의뢰서 벽", title);
                GUILayout.Label(l.Overdue ? "상납 기한이다. 길드 창구에서 상납해야 다음 의뢰를 받을 수 있다." : "의뢰를 고르고 출발한다. 상납까지 남은 원정 " + l.expeditionsLeft + "회.", small);
                GUILayout.Space(10);
                for (int i = 0; i < Ledger.Quests.Length; i++)
                {
                    var q = Ledger.Quests[i];
                    string mark = l.quest == i ? "<color=#ffd070>● 수주</color>  " : "";
                    if (GUILayout.Button(mark + q.name + "\n<size=13>" + q.note + "</size>", button, GUILayout.Height(58)))
                        g.Request(new Req(Req.Quest, i));
                }
                GUILayout.Space(14);
                bool ready = l.CanDepart(out var why);
                GUI.enabled = ready;
                if (GUILayout.Button(ready ? "마차를 타고 출발  (고용비 " + Ledger.Tiers[l.tier].cost + "G)" : "출발", button, GUILayout.Height(46)))
                    g.Request(new Req(Req.Depart));
                GUI.enabled = true;
                if (!ready) GUILayout.Label("<color=#ffb070>" + why + "</color>", label);
                break;

            case Interactable.Shop:
                GUILayout.Label("나의 상점", title);
                GUILayout.Label("감정하면 등급과 값이 정해지고 되돌릴 수 없다. 진열하면 " + Ledger.SaleSeconds + "초 뒤 금고에 돈이 들어온다.", small);
                GUILayout.Space(8);
                if (l.stock.Count == 0) GUILayout.Label("재고가 없다.", label);
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(330));
                for (int i = 0; i < l.stock.Count; i++)
                {
                    var s = l.stock[i]; var d = Loot.Defs[s.kind];
                    GUILayout.BeginHorizontal();
                    string wear = Wear(d, s.durability, " ");
                    if (s.grade == Ledger.Unappraised)
                    {
                        GUILayout.Label(d.name + wear + "  <color=#aaaaaa>미감정 · 기준가 " + d.price[0] + "~" + d.price[2] + "G</color>", label, GUILayout.Width(360));
                        if (GUILayout.Button("감정", button, GUILayout.Width(120), GUILayout.Height(30))) g.Request(new Req(Req.Appraise, i));
                    }
                    else if (s.saleTimer < 0f)
                    {
                        GUILayout.Label(d.name + wear + "  <b>" + Ledger.GradeNames[s.grade] + " " + s.price + "G</b>", label, GUILayout.Width(360));
                        if (GUILayout.Button("진열", button, GUILayout.Width(120), GUILayout.Height(30))) g.Request(new Req(Req.List, i));
                    }
                    else GUILayout.Label(d.name + wear + "  " + s.price + "G  <color=#aaaaaa>손님 기다리는 중 " + Mathf.CeilToInt(s.saleTimer) + "초</color>", label);
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();
                break;

            case Interactable.Guild:
                GUILayout.Label("길드 창구", title);
                GUILayout.Label("원정 " + Ledger.ExpeditionsPerQuota + "회 안에 상납금을 내야 한다. 지금까지 " + l.tributes + "번 상납했다.", small);
                GUILayout.Space(10);
                GUILayout.Label("이번 상납금  <b>" + l.Quota + "G</b>   ·   금고 " + l.gold + "G", label);
                GUILayout.Space(8);
                if (GUILayout.Button("상납한다", button, GUILayout.Height(46))) g.Request(new Req(Req.Tribute));
                if (l.Overdue)
                {
                    GUILayout.Space(16);
                    GUILayout.Label("남은 재고를 모두 팔아도 모자라면 상점을 닫을 수밖에 없다.", small);
                    if (GUILayout.Button("상점을 닫고 처음부터 다시 시작", button, GUILayout.Height(38))) g.Request(new Req(Req.Bankrupt));
                }
                break;
        }
        GUILayout.FlexibleSpace();
        if (!string.IsNullOrEmpty(l.notice)) GUILayout.Label("<color=#ffd070>" + l.notice + "</color>", label);
        if (GUILayout.Button("닫기 (Esc)", button, GUILayout.Height(34))) Close();
        GUILayout.EndArea();
    }
}
