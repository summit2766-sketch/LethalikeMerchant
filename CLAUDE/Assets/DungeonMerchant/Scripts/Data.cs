using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// 데이터테이블. 조정용 숫자와 이름은 모두 Resources/Data 폴더의 CSV 파일에 있고, 게임은 시작할 때 그것을 읽는다.
/// 키 규칙은 Resources/Data/README.md에 적혀 있다.
public static class Data
{
    public sealed class Row
    {
        public string table;
        public readonly Dictionary<string, string> cells = new Dictionary<string, string>();

        public bool Has(string key) { return cells.TryGetValue(key, out var v) && v != ""; }

        public string S(string key)
        {
            if (cells.TryGetValue(key, out var v)) return v;
            Debug.LogError("데이터테이블 " + table + ".csv에 '" + key + "' 열이 없다.");
            return "";
        }

        public float F(string key)
        {
            string v = S(key);
            if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) return f;
            Debug.LogError("데이터테이블 " + table + ".csv의 " + Id + " 줄 '" + key + "' 값이 숫자가 아니다: '" + v + "'");
            return 0f;
        }

        public int I(string key) { return Mathf.RoundToInt(F(key)); }
        public bool B(string key) { return F(key) != 0f; }
        public Color C(string key) { return Hex(S(key), table + ".csv " + Id + " " + key); }
        public string Id => cells.TryGetValue("id", out var v) ? v : "?";
    }

    private static readonly Dictionary<string, List<Row>> tables = new Dictionary<string, List<Row>>();
    private static Dictionary<string, string> config;

    /// 게임이 뜨자마자 모든 테이블을 읽어 둔다. (Unity는 컴포넌트가 만들어지는 도중에는 파일을 못 읽게 한다)
    public static void Preload()
    {
        foreach (var name in new[] { "config", "item", "quest", "race", "merc_star", "monster", "grade", "sale_curve", "room" }) Table(name);
        Config("economy.start_gold_g");
    }

    /// 테이블 한 장을 줄 목록으로 돌려준다. 파일 이름은 확장자 없이 쓴다. 예: Table("item")
    public static List<Row> Table(string name)
    {
        if (tables.TryGetValue(name, out var rows)) return rows;
        rows = new List<Row>();
        tables[name] = rows;
        var asset = Resources.Load<TextAsset>("Data/" + name);
        if (!asset) { Debug.LogError("데이터테이블 Resources/Data/" + name + ".csv가 없다."); return rows; }
        var lines = Parse(Decode(asset.bytes));
        if (lines.Count == 0) return rows;
        var head = lines[0];
        for (int i = 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Count == 0 || line[0].StartsWith("#") || (line.Count == 1 && line[0] == "")) continue;
            var row = new Row { table = name };
            for (int c = 0; c < head.Count; c++) row.cells[head[c].Trim()] = c < line.Count ? line[c].Trim() : "";
            rows.Add(row);
        }
        return rows;
    }

    /// id가 맞는 줄. 없으면 오류를 남기고 첫 줄을 돌려준다.
    public static Row Find(string table, string id)
    {
        var rows = Table(table);
        foreach (var r in rows) if (r.Id == id) return r;
        Debug.LogError("데이터테이블 " + table + ".csv에 id '" + id + "' 줄이 없다.");
        return rows.Count > 0 ? rows[0] : new Row { table = table };
    }

    public static int IndexOf(string table, string id)
    {
        var rows = Table(table);
        for (int i = 0; i < rows.Count; i++) if (rows[i].Id == id) return i;
        Debug.LogError("데이터테이블 " + table + ".csv에 id '" + id + "' 줄이 없다.");
        return 0;
    }

    // ───────── config.csv: 키 하나에 값 하나 ─────────

    private static string Config(string key)
    {
        if (config == null)
        {
            config = new Dictionary<string, string>();
            foreach (var r in Table("config")) config[r.S("key")] = r.S("value");
        }
        if (config.TryGetValue(key, out var v)) return v;
        Debug.LogError("데이터테이블 config.csv에 '" + key + "' 키가 없다.");
        return "0";
    }

    public static float F(string key)
    {
        string v = Config(key);
        if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) return f;
        Debug.LogError("데이터테이블 config.csv의 '" + key + "' 값이 숫자가 아니다: '" + v + "'");
        return 0f;
    }

    public static int I(string key) { return Mathf.RoundToInt(F(key)); }
    public static Color C(string key) { return Hex(Config(key), "config.csv " + key); }

    private static Color Hex(string text, string where)
    {
        if (ColorUtility.TryParseHtmlString(text.StartsWith("#") ? text : "#" + text, out var c)) return c;
        Debug.LogError("데이터테이블 " + where + " 값이 색(예: 4a7fd0)이 아니다: '" + text + "'");
        return Color.magenta;
    }

    // ───────── 파일 읽기 ─────────

    /// 엑셀에서 그냥 CSV로 저장하면 한글이 UTF-8이 아니라 CP949로 들어간다. 둘 다 읽는다.
    private static string Decode(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch
        {
            try { text = Encoding.GetEncoding(949).GetString(bytes); }
            catch { text = Encoding.UTF8.GetString(bytes); }
        }
        return text.TrimStart('﻿');
    }

    private static List<List<string>> Parse(string text)
    {
        var lines = new List<List<string>>(); var line = new List<string>(); var cell = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { line.Add(cell.ToString()); cell.Length = 0; }
            else if (ch == '\n') { line.Add(cell.ToString()); cell.Length = 0; lines.Add(line); line = new List<string>(); }
            else if (ch != '\r') cell.Append(ch);
        }
        if (cell.Length > 0 || line.Count > 0) { line.Add(cell.ToString()); lines.Add(line); }
        return lines;
    }
}
