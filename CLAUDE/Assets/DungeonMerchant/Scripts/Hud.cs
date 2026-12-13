using System.Net;
using System.Net.Sockets;
using UnityEngine;

/// 화면에 그리는 모든 것: 시작 메뉴, 조준점, 소지품 칸, 마을 시설 창.
/// 세로 720 기준으로 그리고 화면 크기에 맞춰 늘린다.
public sealed class Hud : MonoBehaviour
{
    public static int Panel = -1;   // 열려 있는 시설 창. -1이면 없음.
    private GUIStyle label, title, center, small, button, field, slider, thumb;
    private Font sans, serif;
    // 마을 분위기에 맞춘 색: 황혼 자주 바탕, 황동 테두리, 진홍 머리띠, 양피지 글자.
    private static readonly Color PanelC = Data.C("ui.panel_hex"), BorderC = Data.C("ui.border_hex"), HeaderC = Data.C("ui.header_hex"), TextC = Data.C("ui.text_hex"), TitleC = Data.C("ui.title_hex");
    private static readonly Color ButtonC = Data.C("ui.button_hex"), ButtonHoverC = Data.C("ui.button_hover_hex"), ButtonPressC = Data.C("ui.button_press_hex");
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
        sans = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 16);
        serif = Font.CreateDynamicFontFromOSFont(new[] { "Batang", "AppleMyungjo", "Noto Serif CJK KR", "Malgun Gothic", "Arial" }, 26);
        label = new GUIStyle(GUI.skin.label) { font = sans, fontSize = 16, richText = true, wordWrap = true };
        label.normal.textColor = TextC;
        small = new GUIStyle(label) { fontSize = 13 };
        title = new GUIStyle(label) { font = serif, fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false };
        title.normal.textColor = TitleC;
        center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
        var dark = Color.Lerp(PanelC, Color.black, 0.35f);
        button = new GUIStyle(GUI.skin.button) { font = sans, fontSize = 16, richText = true, border = new RectOffset(2, 2, 2, 2), padding = new RectOffset(10, 10, 6, 6) };
        Paint(button.normal, ButtonC, BorderC * 0.7f); Paint(button.hover, ButtonHoverC, BorderC); Paint(button.active, ButtonPressC, BorderC);
        Paint(button.focused, ButtonC, BorderC * 0.7f);
        field = new GUIStyle(GUI.skin.textField) { font = sans, fontSize = 16, border = new RectOffset(2, 2, 2, 2), padding = new RectOffset(8, 8, 4, 4) };
        Paint(field.normal, dark, BorderC * 0.6f); Paint(field.hover, dark, BorderC); Paint(field.focused, dark, BorderC);
        slider = new GUIStyle(GUI.skin.horizontalSlider) { border = new RectOffset(2, 2, 2, 2), fixedHeight = 12, overflow = new RectOffset(), padding = new RectOffset() };
        Paint(slider.normal, dark, BorderC * 0.6f);
        thumb = new GUIStyle(GUI.skin.horizontalSliderThumb) { border = new RectOffset(2, 2, 2, 2), fixedHeight = 12, fixedWidth = 16, overflow = new RectOffset(), padding = new RectOffset() };
        Paint(thumb.normal, BorderC, dark); Paint(thumb.hover, TitleC, dark); Paint(thumb.active, TitleC, dark);
    }

    /// 단색 바탕에 한 줄 테두리를 두른 작은 그림. 단추와 입력칸의 겉모습으로 쓴다.
    private static void Paint(GUIStyleState state, Color fill, Color edge)
    {
        const int n = 8;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        fill.a = 1f; edge.a = 1f;
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) tex.SetPixel(x, y, x == 0 || y == 0 || x == n - 1 || y == n - 1 ? edge : fill);
        tex.Apply();
        state.background = tex; state.textColor = TextC;
    }

    /// 황동 테두리를 두른 자주색 판.
    private static void Frame(Rect r)
    {
        Fill(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), BorderC);
        Fill(r, PanelC);
        var line = BorderC; line.a = 0.3f;
        Fill(new Rect(r.x + 4, r.y + 4, r.width - 8, 1), line); Fill(new Rect(r.x + 4, r.yMax - 5, r.width - 8, 1), line);
        Fill(new Rect(r.x + 4, r.y + 4, 1, r.height - 8), line); Fill(new Rect(r.xMax - 5, r.y + 4, 1, r.height - 8), line);
    }

    /// 진홍 머리띠에 제목을 얹은 창. 내용을 그릴 자리를 돌려준다.
    private Rect Window(Rect box, string name)
    {
        Frame(box);
        Fill(new Rect(box.x, box.y, box.width, 48), HeaderC);
        Fill(new Rect(box.x, box.y + 48, box.width, 2), BorderC);
        GUI.Label(new Rect(box.x, box.y, box.width, 48), "◆  " + name + "  ◆", title);
        return new Rect(box.x + 24, box.y + 62, box.width - 48, box.height - 80);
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
        if (g.InDungeon && (Panel >= 0 || Cursor.lockState == CursorLockMode.Locked || Application.isBatchMode)) Belt(g, me);   // 멈춤 메뉴와 겹치지 않게
        if (Panel >= 0) Facility(g);
        else if (Cursor.lockState != CursorLockMode.Locked) Paused(g);
        else Crosshair(me);

        if (Time.time < g.bannerUntil) Shadowed(new Rect(0, 110, W, 40), g.banner, center);
        if (me.hurtFlash > 0f) Fill(new Rect(0, 0, W, H), new Color(0.8f, 0f, 0f, me.hurtFlash * 0.5f));
        if (!me.alive) Shadowed(new Rect(0, H / 2 - 60, W, 40), "쓰러졌다. 남은 동료를 지켜본다.", center);
    }

    private void Menu(Game g)
    {
        var box = new Rect(W / 2 - 190, 120, 380, 470);
        GUILayout.BeginArea(Window(box, "던전 상인"));
        GUILayout.Label("첫 사이클 시험판", new GUIStyle(small) { alignment = TextAnchor.MiddleCenter });
        GUILayout.Space(16);
        if (g.joining) GUILayout.Label("호스트에 접속하는 중…", label);
        else
        {
            if (GUILayout.Button("혼자 시작", button, GUILayout.Height(40))) g.StartSession(NetMode.Solo);
            GUILayout.Space(6);
            if (GUILayout.Button("방 만들기 (최대 4명)", button, GUILayout.Height(40))) g.StartSession(NetMode.Host);
            GUILayout.Space(14);
            GUILayout.Label("호스트 주소", small);
            g.address = GUILayout.TextField(g.address, field, GUILayout.Height(30));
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
        Frame(new Rect(12, 12, 250, 92));
        GUI.Label(new Rect(22, 16, 240, 24), "금고  <b>" + l.gold + "G</b>", label);
        GUI.Label(new Rect(22, 40, 240, 24), "상납  " + l.Quota + "G", label);
        GUI.Label(new Rect(22, 64, 240, 24), l.Overdue ? "<color=#ff8060>상납 기한</color>" : "기한까지 원정 " + l.expeditionsLeft + "회", label);
        string where = g.InDungeon ? "던전" : "마을";
        Frame(new Rect(W - 162, 12, 150, 32));
        GUI.Label(new Rect(W - 162, 12, 150, 32), where + " · " + g.mercs.Count + "/" + Net.MaxPlayers + "명", new GUIStyle(center) { fontSize = 16 });

        if (!g.InDungeon) { Roster(g, me); return; }
        Bar(new Rect(20, H - 54, 220, 14), me.hp / (float)Mathf.Max(1, me.maxHp), new Color(0.72f, 0.16f, 0.16f), "체력 " + me.hp + "/" + me.maxHp);
        Bar(new Rect(20, H - 32, 220, 14), me.stamina, new Color(0.88f, 0.66f, 0.24f), "기력");
    }

    /// 1P~4P가 고른 용병. 옷 색 네모가 그 사람의 색이다.
    private void Roster(Game g, Merc me)
    {
        float y = 116f, rowH = 26f;
        Frame(new Rect(12, y, 250, 34 + rowH * g.mercs.Count + 26));
        GUI.Label(new Rect(22, y + 4, 240, 24), "<color=#ffd070><b>이번 원정의 용병</b></color>", small);
        y += 28f;
        foreach (var m in g.mercs.Values)
        {
            int seat = m.Seat;
            Fill(new Rect(22, y + 3, 16, 16), Merc.SeatColors[seat]);
            string pick = m.race < 0
                ? "<color=#aaaaaa>미선택 → " + Ledger.Races[Ledger.DefaultRace].name + " " + Ledger.StarText(0) + "</color>"
                : Ledger.Races[m.race].name + " <color=#ffd070>" + Ledger.StarText(m.star) + "</color> " + Ledger.Stars[m.star].cost + "G";
            GUI.Label(new Rect(44, y, 214, 24), (seat + 1) + "P" + (m == me ? "(나)" : "") + "  " + pick, small);
            y += rowH;
        }
        GUI.Label(new Rect(22, y + 2, 240, 24), "출발 비용 합계  <b>" + g.HireCost() + "G</b>", small);
    }

    private static string Wear(Loot.Def d, int durability, string lead)
    {
        if (d.maxDurability <= 0) return "";
        return lead + (d.fragile ? "상태 " + durability + "%" : durability + "/" + d.maxDurability);
    }

    private void Bar(Rect r, float fill, Color c, string text)
    {
        Fill(new Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2), BorderC * 0.8f);
        Fill(r, Color.Lerp(PanelC, Color.black, 0.35f));
        Fill(new Rect(r.x, r.y, r.width * Mathf.Clamp01(fill), r.height), c);
        GUI.Label(new Rect(r.xMax + 8, r.y - 5, 160, 22), text, small);
    }

    private void Belt(Game g, Merc me)
    {
        const float size = 74f, gap = 6f;
        float x0 = W / 2 - (size * 6 + gap * 5) / 2, y = H - size - 14;
        bool both = me.twoHanded >= 0;
        for (int n = 0; n < Merc.BeltOrder.Length; n++)
        {
            int i = Merc.BeltOrder[n];
            var r = new Rect(x0 + n * (size + gap), y, size, size);
            bool on = !both && me.selected == i;
            Fill(r, on ? TitleC : BorderC * 0.45f);
            var inner = on ? Color.Lerp(PanelC, HeaderC, 0.45f) : PanelC; inner.a = 0.92f;
            Fill(new Rect(r.x + 3, r.y + 3, size - 6, size - 6), inner);
            string text = i == 0 ? "횃불" : i == Merc.RodSlot ? "다우징\n로드" : "";
            if (i > 0 && i < Merc.Slots && g.loot.TryGetValue(me.slots[i], out var item))
                text = item.Info.name + Wear(item.Info, item.durability, "\n") + PriceTag(me, item, "\n");
            GUI.Label(new Rect(r.x + 6, r.y + 4, 20, 20), (n + 1).ToString(), small);
            var c = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(new Rect(r.x + 4, r.y + 14, size - 8, size - 18), text, c);
        }
        if (both && g.loot.TryGetValue(me.twoHanded, out var big))
            Shadowed(new Rect(0, y - 34, W, 28), "두 손으로 운반 중: " + big.Info.name + PriceTag(me, big, "  ") + "  (Q 내려놓기 · 횃불을 들 수 없다)", center);
    }

    private static string PriceTag(Merc me, Loot item, string lead)
    {
        if (!me.Body.priceSight) return "";
        return lead + "<color=#ffd070>" + Ledger.GradeNames[Mathf.Clamp(item.grade, 0, Ledger.GradeNames.Length - 1)] + " " + Ledger.BasePrice(item.kind, item.grade, item.swing, item.durability) + "G</color>";
    }

    private void Crosshair(Merc me)
    {
        Fill(new Rect(W / 2 - 2, H / 2 - 2, 4, 4), new Color(TextC.r, TextC.g, TextC.b, 0.85f));
        string prompt = null;
        if (me.aimLoot)
        {
            var d = me.aimLoot.Info;
            prompt = "E  " + d.name + (d.twoHanded ? "  · 두 손" : "") + "  · " + d.weight + "kg" + (d.fragile ? "  · 깨지기 쉬움" : "") + Wear(d, me.aimLoot.durability, "  ");
        }
        else if (me.aimThing) prompt = me.aimThing.prompt;
        if (prompt != null) Shadowed(new Rect(0, H / 2 + 26, W, 28), prompt, center);
        if (Game.I.InDungeon && (me.aimWagon || World.Wagon.Contains(me.transform.position))) Shadowed(new Rect(0, H / 2 + 54, W, 28), WagonLoad(Game.I), center);
        if (me.Hidden) Shadowed(new Rect(0, H - 150, W, 28), "<color=#7fe0d0>은신 중</color>", center);
        else if (me.alive && Game.I.InDungeon)
        {
            int zone = World.HideZone(me.transform.position);
            if (zone >= 0)
            {
                var hide = World.Hides[zone];
                float clear = hide.box.size.y + 0.02f;
                string lack = hide.need == 3 && Merc.ProneFor(me.Tall) > clear ? "틈이 너무 낮다 · 드워프와 고블린만 숨는다"
                    : hide.door && hide.door.open ? "옷장 문을 닫아야 숨는다 · E"
                    : me.PoseHeight <= clear ? "횃불 빛이 새어 나간다 · 2~4번으로 횃불 넣기"
                    : Merc.CrouchHeight * me.Tall <= clear ? "웅크려야 숨는다 · C" : "엎드려야 숨는다 · Z";
                Shadowed(new Rect(0, H - 150, W, 28), "<color=#ffb060>" + lack + "</color>", center);
            }
        }
    }

    /// 늘 떠 있는 이름표는 없다. 시설과 물건의 이름은 조준했을 때 조준점 아래에만 뜬다. 적의 낌새 표시만 머리 위에 띄운다.
    private void WorldLabels(Game g, Merc me, float scale)
    {
        if (!g.InDungeon) return;
        var cam = me.cam;
        foreach (var f in g.monsters.Values)
        {
            string mark = f.state == Monster.S.Investigate ? "?" : f.state >= Monster.S.Chase && f.state <= Monster.S.Recover ? "!" : null;
            if (mark == null || Physics.Linecast(cam.transform.position, f.Head, World.SolidMask)) continue;
            var p = cam.WorldToScreenPoint(f.Head);
            if (p.z > 0f && p.z <= 30f) Shadowed(new Rect(p.x / scale - 100, (Screen.height - p.y) / scale - 14, 200, 28), mark, center);
        }
    }

    /// 짐마차에 실린 양. 짐마차를 조준하거나 짐칸에 올라섰을 때만 보인다.
    private string WagonLoad(Game g)
    {
        int cargo = 0; float kg = World.Wagon.Load();
        foreach (var item in g.loot.Values) if (item.state == Loot.St.World && World.Wagon.Contains(item.transform.position)) cargo++;
        string load = kg > Wagon.Capacity + 0.01f ? "<color=#ff8060>" + kg.ToString("0.#") + " / " + Wagon.Capacity + "kg 초과</color>" : kg.ToString("0.#") + " / " + Wagon.Capacity + "kg";
        return "짐마차 · " + cargo + "점 · " + load;
    }

    private void Paused(Game g)
    {
        var box = new Rect(W / 2 - 230, H / 2 - 280, 460, 560);
        GUILayout.BeginArea(Window(box, "잠시 멈춤"));
        if (Net.Mode == NetMode.Host) GUILayout.Label("호스트 주소  " + LanAddress() + "  · UDP " + Net.Port, small);
        GUILayout.Space(10);
        if (GUILayout.Button("계속", button, GUILayout.Height(38))) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        GUILayout.Space(6);
        if (GUILayout.Button(Net.Mode == NetMode.Client ? "방 나가기" : "끝내고 메뉴로", button, GUILayout.Height(38))) g.EndSession(null);
        GUILayout.Space(14);
        GUILayout.Label("화면 밝기  " + Mathf.RoundToInt(Options.Brightness * 100) + "%", small);
        float bright = GUILayout.HorizontalSlider(Options.Brightness, 0.6f, 1.8f, slider, thumb);
        if (!Mathf.Approximately(bright, Options.Brightness)) Options.Brightness = bright;
        GUILayout.Space(6);
        GUILayout.Label("소리 크기  " + Mathf.RoundToInt(Options.Volume * 100) + "%", small);
        float loud = GUILayout.HorizontalSlider(Options.Volume, 0f, 1f, slider, thumb);
        if (!Mathf.Approximately(loud, Options.Volume)) Options.Volume = loud;
        GUILayout.Space(6);
        GUILayout.Label("화면 흔들림  " + Mathf.RoundToInt(Options.Shake * 100) + "%", small);
        float sway = GUILayout.HorizontalSlider(Options.Shake, 0f, 1.5f, slider, thumb);
        if (!Mathf.Approximately(sway, Options.Shake)) Options.Shake = sway;
        GUILayout.Space(14);
        GUILayout.Label("조작법", small);
        GUILayout.Label("W A S D  이동      Shift  달리기      Space  점프\nC  웅크리기 (누르는 동안)      Z  엎드리기 / 일어나기\nE  줍기 · 열기 · 시설 쓰기\n1  횃불      2  다우징 로드 (장물로 가는 길을 가리킨다)\n3 4 5 6  장물 칸\n왼쪽 클릭  검 휘두르기      오른쪽 클릭  던지기      Q  내려놓기\nF  밀치기      Esc  이 메뉴", small);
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
        float wide = Panel == Interactable.Shop ? 760f : 600f;
        var box = new Rect(W / 2 - wide / 2, 56, wide, 620);
        string name = Panel == Interactable.Tavern ? "용병 모집소" : Panel == Interactable.Board ? "의뢰 게시판" : Panel == Interactable.Shop ? "장물 판매대" : "길드 창구";
        GUILayout.BeginArea(Window(box, name));
        switch (Panel)
        {
            case Interactable.Tavern:
            {
                GUILayout.Label("각자 자기가 조종할 용병을 고른다. 종족마다 몸이 다르고, 별이 많을수록 튼튼하고 빠르다. 값은 출발할 때 금고에서 한 사람씩 따로 나간다. 원정 마차 옆에 선 용병을 E로 골라도 된다.", small);
                GUILayout.Space(8);
                var mine = g.local;
                for (int i = 0; i < Ledger.Races.Length; i++)
                {
                    var race = Ledger.Races[i];
                    if (!race.selectable) continue;
                    GUILayout.Label("<b>" + race.name + "</b>  <size=13>" + race.note + "</size>", label);
                    GUILayout.BeginHorizontal();
                    for (int k = 0; k < Ledger.Stars.Length; k++)
                    {
                        var st = Ledger.Stars[k];
                        bool on = mine && mine.race == i && mine.star == k;
                        string text = (on ? "<color=#ffd070>● " : "<color=#ffe8ba>") + Ledger.StarText(k) + "</color>  " + (st.cost == 0 ? "무료" : st.cost + "G") + "\n<size=13>체력 " + Ledger.MercHp(i, k) + "</size>";
                        if (GUILayout.Button(text, button, GUILayout.Height(50))) g.Request(new Req(Req.Hire, i * 10 + k + (mine && mine.female ? 100 : 0)));
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(6);
                }
                if (mine)
                {
                    // 몸(남·여)은 겉모습만 다르다.
                    int now = (mine.race < 0 ? Ledger.DefaultRace : mine.race) * 10 + (mine.race < 0 ? 0 : mine.star);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("몸", label, GUILayout.Width(40), GUILayout.Height(30));
                    if (GUILayout.Button((mine.female ? "" : "<color=#ffd070>● </color>") + "남성", button, GUILayout.Height(30))) g.Request(new Req(Req.Hire, now));
                    if (GUILayout.Button((mine.female ? "<color=#ffd070>● </color>" : "") + "여성", button, GUILayout.Height(30))) g.Request(new Req(Req.Hire, now + 100));
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4);
                }
                GUILayout.Label("지금 고른 용병들의 출발 비용 합계 " + g.HireCost() + "G  ·  금고 " + l.gold + "G", small);
                break;
            }

            case Interactable.Board:
            {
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
                int cost = g.HireCost();
                bool ready = l.CanDepart(cost, out var why);
                GUI.enabled = ready;
                if (GUILayout.Button(ready ? "마차를 타고 출발  (고용비 " + cost + "G)" : "출발", button, GUILayout.Height(46)))
                    g.Request(new Req(Req.Depart));
                GUI.enabled = true;
                if (!ready) GUILayout.Label("<color=#ffb070>" + why + "</color>", label);
                int waiting = 0; foreach (var s in l.stock) if (s.listed) waiting++;
                if (waiting > 0) GUILayout.Label("진열해 둔 " + waiting + "점은 이번 원정에서 돌아올 때 팔렸는지 정해진다.", small);
                break;
            }

            case Interactable.Shop:
            {
                GUILayout.Label("감정하면 기준가가 드러난다. 값을 정해 진열해 두면 다음 원정에서 돌아왔을 때 팔렸는지 정해진다. 기준가보다 싸게 부를수록 잘 팔리고, 비싸게 부를수록 안 팔린다. 급매는 기준가의 " + Ledger.QuickSellPct + "%를 바로 받는다.", small);
                GUILayout.Space(8);
                if (l.stock.Count == 0) GUILayout.Label("재고가 없다.", label);
                scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(350));
                for (int i = 0; i < l.stock.Count; i++)
                {
                    var s = l.stock[i]; var d = Loot.Defs[s.kind];
                    GUILayout.BeginHorizontal();
                    string wear = Wear(d, s.durability, " ");
                    if (!s.appraised)
                    {
                        GUILayout.Label(d.name + wear + "  <color=#aaaaaa>미감정 · " + d.price[0] + "~" + d.price[2] + "G</color>", label, GUILayout.Width(470));
                        if (GUILayout.Button("감정", button, GUILayout.Width(110), GUILayout.Height(30))) g.Request(new Req(Req.Appraise, i));
                    }
                    else
                    {
                        int chance = Ledger.SaleChance(s.askPct);
                        string odds = "<color=" + (chance >= 70 ? "#90e090" : chance >= 35 ? "#ffd070" : "#ff8060") + ">" + chance + "%</color>";
                        GUILayout.Label((s.listed ? "<color=#ffd070>●</color> " : "") + d.name + wear + "  <size=13>" + Ledger.GradeNames[s.grade] + " · 기준 " + Ledger.BasePrice(s) + "G</size>", label, GUILayout.Width(250));
                        GUI.enabled = !s.listed;
                        if (GUILayout.Button("−", button, GUILayout.Width(30), GUILayout.Height(30))) g.Request(new Req(Req.Ask, i, new Vector3(-1, 0, 0)));
                        GUI.enabled = true;
                        GUILayout.Label("<b>" + Ledger.AskPrice(s) + "G</b> <size=13>(" + s.askPct + "%)</size>", center, GUILayout.Width(110), GUILayout.Height(30));
                        GUI.enabled = !s.listed;
                        if (GUILayout.Button("+", button, GUILayout.Width(30), GUILayout.Height(30))) g.Request(new Req(Req.Ask, i, new Vector3(1, 0, 0)));
                        GUI.enabled = true;
                        GUILayout.Label("팔릴 확률 " + odds, small, GUILayout.Width(96), GUILayout.Height(30));
                        if (GUILayout.Button(s.listed ? "내리기" : "진열", button, GUILayout.Width(74), GUILayout.Height(30))) g.Request(new Req(Req.List, i));
                        if (GUILayout.Button("급매 " + Ledger.QuickPrice(s) + "G", button, GUILayout.Width(100), GUILayout.Height(30))) g.Request(new Req(Req.QuickSell, i));
                    }
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();
                break;
            }

            case Interactable.Guild:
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
