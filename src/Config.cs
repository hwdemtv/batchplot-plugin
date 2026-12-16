// Config.cs — BPConfig v2（M0 拆分自 BPPlot.cs，M2 模板库）
// %APPDATA%\BPPlot\config.json（UTF-8，开放可手编）
// v2 新增 templates[]：按块名细化属性标签/排序优先级/inset/信息居中；
// 既有扁平键（frameBlocks/numberTags/.../fileTemplate）原样保留，作为"缺省模板"，
// 老配置文件无需改动即可继续使用（向后兼容）。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BpPlot
{
    // 按块名的模板定义（config v2 templates[] 成员）
    public class TemplateDef
    {
        public string Block = "";        // 匹配的图框块名（大小写不敏感）；空 = 缺省（一般不落盘，走扁平键）
        public List<string> NumberTags = new List<string>();   // 图号属性标签
        public List<string> NameTags = new List<string>();     // 图名
        public List<string> ScaleTags = new List<string>();    // 比例
        public List<string> RevTags = new List<string>();      // 版次
        public List<string> DateTags = new List<string>();     // 日期
        public int SortPriority;         // 出图顺序第一键（大者先出；0=未指定，排在设置了优先级者之后）
        public double InsetLeft, InsetRight, InsetTop, InsetBottom;  // mm，打印范围四边微调（正值=向内剔除）
        public bool InfoCentering;       // 信息居中（可选，低频）

        public bool HasInset
        {
            get
            {
                return InsetLeft != 0 || InsetRight != 0 || InsetTop != 0 || InsetBottom != 0;
            }
        }

        public List<string> TagsOf(string role)
        {
            if (role == "number") return NumberTags;
            if (role == "name") return NameTags;
            if (role == "scale") return ScaleTags;
            if (role == "rev") return RevTags;
            if (role == "date") return DateTags;
            return null;
        }

        public static TemplateDef FromJson(Dictionary<string, object> m)
        {
            TemplateDef t = new TemplateDef();
            object v;
            if (m.TryGetValue("block", out v)) t.Block = BPConfig.AsString(v, "");
            if (m.TryGetValue("sortPriority", out v)) { double d; if (BPConfig.AsDouble(v, out d)) t.SortPriority = (int)d; }
            if (m.TryGetValue("infoCentering", out v)) { double d; if (BPConfig.AsDouble(v, out d)) t.InfoCentering = d != 0; }
            object tags;
            if (m.TryGetValue("tags", out tags))
            {
                Dictionary<string, object> tm = tags as Dictionary<string, object>;
                if (tm != null)
                {
                    FillTag(tm, "number", t.NumberTags);
                    FillTag(tm, "title", t.NameTags);
                    FillTag(tm, "name", t.NameTags);       // "name" 与 "title" 同义
                    FillTag(tm, "scale", t.ScaleTags);
                    FillTag(tm, "rev", t.RevTags);
                    FillTag(tm, "date", t.DateTags);
                }
            }
            object inset;
            if (m.TryGetValue("inset", out inset))
            {
                Dictionary<string, object> im = inset as Dictionary<string, object>;
                if (im != null)
                {
                    if (im.TryGetValue("left", out v)) { double d; if (BPConfig.AsDouble(v, out d)) t.InsetLeft = d; }
                    if (im.TryGetValue("right", out v)) { double d; if (BPConfig.AsDouble(v, out d)) t.InsetRight = d; }
                    if (im.TryGetValue("top", out v)) { double d; if (BPConfig.AsDouble(v, out d)) t.InsetTop = d; }
                    if (im.TryGetValue("bottom", out v)) { double d; if (BPConfig.AsDouble(v, out d)) t.InsetBottom = d; }
                }
            }
            return t;
        }

        static void FillTag(Dictionary<string, object> tm, string key, List<string> target)
        {
            object v;
            if (!tm.TryGetValue(key, out v)) return;
            List<string> list = BPConfig.AsStringList(v);
            if (list == null) return;
            target.Clear();
            target.AddRange(list);
        }

        public string WriteJson(string pad)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(pad).Append("{\n");
            sb.Append(pad).Append("  \"block\": \"").Append(BPConfig.Escape(Block)).Append("\",\n");
            sb.Append(pad).Append("  \"tags\": { \"number\": ").Append(BPConfig.WriteList(NumberTags))
              .Append(", \"title\": ").Append(BPConfig.WriteList(NameTags))
              .Append(", \"scale\": ").Append(BPConfig.WriteList(ScaleTags))
              .Append(", \"rev\": ").Append(BPConfig.WriteList(RevTags))
              .Append(", \"date\": ").Append(BPConfig.WriteList(DateTags)).Append(" },\n");
            sb.Append(pad).Append("  \"sortPriority\": ").Append(SortPriority.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append(pad).Append("  \"inset\": { \"left\": ").Append(InsetLeft.ToString(CultureInfo.InvariantCulture))
              .Append(", \"right\": ").Append(InsetRight.ToString(CultureInfo.InvariantCulture))
              .Append(", \"top\": ").Append(InsetTop.ToString(CultureInfo.InvariantCulture))
              .Append(", \"bottom\": ").Append(InsetBottom.ToString(CultureInfo.InvariantCulture)).Append(" },\n");
            sb.Append(pad).Append("  \"infoCentering\": ").Append(InfoCentering ? "1" : "0").Append("\n");
            sb.Append(pad).Append("}");
            return sb.ToString();
        }
    }

    // ---------- 开放式配置（%APPDATA%\BPPlot\config.json，UTF-8）----------
    public class BPConfig
    {
        public List<string> FrameBlocks = new List<string>();   // 学习到的图框块名（自动识别白名单）
        public List<string> NumberTags = new List<string>();    // 图号属性标签（缺省模板）
        public List<string> NameTags = new List<string>();      // 图名属性标签
        public List<string> ScaleTags = new List<string>();     // 比例属性标签
        public List<string> RevTags = new List<string>();       // 版次属性标签
        public List<string> DateTags = new List<string>();      // 日期属性标签
        public string FileTemplate = "{图号}_{图名}";
        public double MinPolylineSide = 15000;   // 自动模式多段线图框最短边（图形单位），过滤小矩形误判；0=关闭
        public List<TemplateDef> Templates = new List<TemplateDef>();  // v2：按块名模板

        public bool HasTemplate { get { return FileTemplate != null && FileTemplate.Length > 0; } }

        static BPConfig _current;

        // 全局配置单例：命令与收集器统一走这里；BPTEACH 学习后调用 Reload()
        public static BPConfig Current
        {
            get
            {
                if (_current == null) _current = Load();
                return _current;
            }
        }

        public static void Reload() { _current = Load(); }

        // 块名 → 模板（大小写不敏感精确匹配）；无匹配返回 null（调用方回退缺省标签）
        public TemplateDef FindTemplate(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return null;
            foreach (TemplateDef t in Templates)
                if (string.Equals(t.Block, blockName, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        // 角色标签解析：块模板优先，缺省回退扁平键（老配置行为不变）
        public List<string> TagsFor(string blockName, string role)
        {
            TemplateDef t = FindTemplate(blockName);
            if (t != null)
            {
                List<string> l = t.TagsOf(role);
                if (l != null && l.Count > 0) return l;
            }
            if (role == "number") return NumberTags;
            if (role == "name") return NameTags;
            if (role == "scale") return ScaleTags;
            if (role == "rev") return RevTags;
            if (role == "date") return DateTags;
            return null;
        }

        public int SortPriorityFor(string blockName)
        {
            TemplateDef t = FindTemplate(blockName);
            return t == null ? 0 : t.SortPriority;
        }

        public static string FilePath()
        {
            string d = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BPPlot");
            Directory.CreateDirectory(d);
            return Path.Combine(d, "config.json");
        }

        public static BPConfig Load()
        {
            BPConfig c = new BPConfig();
            try
            {
                string p = FilePath();
                if (!File.Exists(p)) return c;
                string s = File.ReadAllText(p);
                Dictionary<string, object> map;
                if (!JsonParseObject(s, out map))
                {
                    // 解析失败保持默认（坏配置静默回退），但留一行日志便于发现
                    //（否则 BPTEACH 下次 Save 会用默认值覆盖用户手编内容而不自知）
                    TryLog("config.json 解析失败，已忽略并使用默认配置: " + p);
                    return c;
                }
                FillList(map, "frameBlocks", c.FrameBlocks);
                FillList(map, "numberTags", c.NumberTags);
                FillList(map, "nameTags", c.NameTags);
                FillList(map, "scaleTags", c.ScaleTags);
                FillList(map, "revTags", c.RevTags);
                FillList(map, "dateTags", c.DateTags);
                object v;
                if (map.TryGetValue("fileTemplate", out v)) c.FileTemplate = AsString(v, c.FileTemplate);
                if (map.TryGetValue("minPolylineSide", out v))
                {
                    double d;
                    if (AsDouble(v, out d)) c.MinPolylineSide = d;
                }
                object tv;
                if (map.TryGetValue("templates", out tv))
                {
                    List<object> arr = tv as List<object>;
                    if (arr != null)
                        foreach (object o in arr)
                        {
                            Dictionary<string, object> tm = o as Dictionary<string, object>;
                            if (tm == null) continue;
                            c.Templates.Add(TemplateDef.FromJson(tm));
                        }
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"frameBlocks\": ").Append(WriteList(FrameBlocks)).Append(",\n");
            sb.Append("  \"numberTags\": ").Append(WriteList(NumberTags)).Append(",\n");
            sb.Append("  \"nameTags\": ").Append(WriteList(NameTags)).Append(",\n");
            sb.Append("  \"scaleTags\": ").Append(WriteList(ScaleTags)).Append(",\n");
            sb.Append("  \"revTags\": ").Append(WriteList(RevTags)).Append(",\n");
            sb.Append("  \"dateTags\": ").Append(WriteList(DateTags)).Append(",\n");
            sb.Append("  \"minPolylineSide\": ").Append(MinPolylineSide.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"fileTemplate\": \"").Append(Escape(FileTemplate)).Append("\"");
            // v2 模板：只落盘块名非空者（空块名 = 缺省模板，已由扁平键承载）
            List<TemplateDef> kept = new List<TemplateDef>();
            foreach (TemplateDef t in Templates)
                if (!string.IsNullOrEmpty(t.Block)) kept.Add(t);
            if (kept.Count > 0)
            {
                sb.Append(",\n  \"templates\": [\n");
                for (int i = 0; i < kept.Count; i++)
                {
                    sb.Append(kept[i].WriteJson("    "));
                    if (i < kept.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append("  ]");
            }
            sb.Append("\n}\n");
            File.WriteAllText(FilePath(), sb.ToString(), Encoding.UTF8);
        }

        // 轻量留痕：%APPDATA%\BPPlot\log.txt（失败不抛出，不影响主流程）
        static void TryLog(string msg)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetDirectoryName(FilePath()), "log.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + msg + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        static void FillList(Dictionary<string, object> map, string key, List<string> target)
        {
            object v;
            if (!map.TryGetValue(key, out v)) return;
            List<string> list = AsStringList(v);
            if (list == null) return;
            target.Clear();
            target.AddRange(list);
        }

        // ---------- 取值辅助（JSON 值可能是字符串/数值/单元素数组） ----------
        public static string AsString(object v, string fallback)
        {
            string s = v as string;
            if (s != null) return s;
            List<object> arr = v as List<object>;
            if (arr != null && arr.Count > 0)
            {
                s = arr[0] as string;
                if (s != null) return s;
            }
            return fallback;
        }

        public static bool AsDouble(object v, out double d)
        {
            d = 0;
            if (v is double) { d = (double)v; return true; }
            if (v is string) return double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            return false;
        }

        public static List<string> AsStringList(object v)
        {
            string s = v as string;
            if (s != null)
            {
                List<string> one = new List<string>();
                one.Add(s);
                return one;
            }
            List<object> arr = v as List<object>;
            if (arr == null) return null;
            List<string> list = new List<string>();
            foreach (object o in arr)
            {
                s = o as string;
                if (s != null) list.Add(s);
            }
            return list;
        }

        // ---------- 迷你 JSON 解析（递归下降；支持对象/数组/字符串/数值的任意嵌套） ----------
        // 值形态：string | double | List<object> | Dictionary<string,object>（键大小写不敏感）
        static int JsonSkipWs(string s, int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
            return i;
        }

        static int JsonParseString(string s, int i, out string val)
        {
            val = null;
            i = JsonSkipWs(s, i);
            if (i >= s.Length || s[i] != '"') return -1;
            StringBuilder sb = new StringBuilder();
            i++;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '\\')
                {
                    if (i + 1 >= s.Length) return -1;
                    char e = s[i + 1];
                    if (e == '"') sb.Append('"');
                    else if (e == '\\') sb.Append('\\');
                    else if (e == '/') sb.Append('/');
                    else if (e == 'n') sb.Append('\n');
                    else if (e == 't') sb.Append('\t');
                    else if (e == 'r') sb.Append('\r');
                    else if (e == 'b') sb.Append('\b');
                    else if (e == 'f') sb.Append('\f');
                    else if (e == 'u' && i + 5 < s.Length)
                    {
                        int code;
                        if (!int.TryParse(s.Substring(i + 2, 4), NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture, out code)) return -1;
                        sb.Append((char)code);
                        i += 4;
                    }
                    else return -1;
                    i += 2;
                }
                else if (c == '"') { val = sb.ToString(); return i + 1; }
                else { sb.Append(c); i++; }
            }
            return -1;
        }

        static object JsonParseValue(string s, ref int i, out bool ok)
        {
            ok = false;
            i = JsonSkipWs(s, i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '"')
            {
                string v;
                int j = JsonParseString(s, i, out v);
                if (j < 0) return null;
                i = j; ok = true; return v;
            }
            if (c == '[')
            {
                List<object> list = new List<object>();
                i = JsonSkipWs(s, i + 1);
                if (i < s.Length && s[i] == ']') { i++; ok = true; return list; }
                while (true)
                {
                    object item = JsonParseValue(s, ref i, out ok);
                    if (!ok) return null;
                    list.Add(item);
                    i = JsonSkipWs(s, i);
                    if (i < s.Length && s[i] == ',')
                    {
                        i = JsonSkipWs(s, i + 1);
                        // 容忍尾逗号（手编常见笔误）
                        if (i < s.Length && s[i] == ']') { i++; ok = true; return list; }
                        continue;
                    }
                    if (i < s.Length && s[i] == ']') { i++; ok = true; return list; }
                    return null;
                }
            }
            if (c == '{')
            {
                Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                i = JsonSkipWs(s, i + 1);
                if (i < s.Length && s[i] == '}') { i++; ok = true; return map; }
                while (true)
                {
                    string key;
                    int j = JsonParseString(s, i, out key);
                    if (j < 0) return null;
                    i = JsonSkipWs(s, j);
                    if (i >= s.Length || s[i] != ':') return null;
                    i = JsonSkipWs(s, i + 1);   // 跳过冒号本身（缺失时值解析从':'起头必失败）
                    object val = JsonParseValue(s, ref i, out ok);
                    if (!ok) return null;
                    map[key] = val;
                    i = JsonSkipWs(s, i);
                    if (i < s.Length && s[i] == ',')
                    {
                        i = JsonSkipWs(s, i + 1);
                        // 容忍尾逗号（手编常见笔误，旧版整份解析失败静默回退默认）
                        if (i < s.Length && s[i] == '}') { i++; ok = true; return map; }
                        continue;
                    }
                    if (i < s.Length && s[i] == '}') { i++; ok = true; return map; }
                    return null;
                }
            }
            // 字面量：true/false/null（手编 JSON 常见；旧版遇之整份解析失败静默回退默认）。
            // 布尔落成 1.0/0.0（消费方 AsDouble 可读），null 落成空值（各消费方按"缺省"处理）
            if (c == 't' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "true", 0, 4) == 0)
            { i += 4; ok = true; return 1.0; }
            if (c == 'f' && i + 5 <= s.Length && string.CompareOrdinal(s, i, "false", 0, 5) == 0)
            { i += 5; ok = true; return 0.0; }
            if (c == 'n' && i + 4 <= s.Length && string.CompareOrdinal(s, i, "null", 0, 4) == 0)
            { i += 4; ok = true; return null; }
            int k = i;
            while (k < s.Length && "-+.0123456789eE".IndexOf(s[k]) >= 0) k++;
            if (k == i) return null;
            double d;
            if (!double.TryParse(s.Substring(i, k - i), NumberStyles.Float,
                CultureInfo.InvariantCulture, out d)) return null;
            i = k; ok = true; return d;
        }

        public static bool JsonParseObject(string s, out Dictionary<string, object> map)
        {
            map = null;
            int i = 0;
            bool ok;
            object v = JsonParseValue(s, ref i, out ok);
            if (!ok) { map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); return false; }
            map = v as Dictionary<string, object>;
            return map != null;
        }

        public static string WriteList(List<string> list)
        {
            StringBuilder sb = new StringBuilder("[");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('"').Append(Escape(list[i])).Append('"');
            }
            sb.Append(']');
            return sb.ToString();
        }

        // JSON 字符串转义：引号/反斜杠/控制字符（模板含换行也能写出合法 JSON）
        public static string Escape(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
