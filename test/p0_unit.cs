// p0_unit.cs — P0 单元测试（accoreconsole 内运行：NETLOAD 触发 Initialize，写结果文件）
// 覆盖：自然排序 / SortFrames 稳定性 / config v2 嵌套 JSON 解析 / 模板查找与标签回退
// 结果 → test\p0_unit_result.txt（ALL PASS = 退出前提）
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.Runtime;
using BpPlot;

namespace P0Unit
{
    public class P0UnitApp : IExtensionApplication
    {
        static int _fail = 0;
        static StringBuilder _log = new StringBuilder();

        static void Eq(string name, object expect, object actual)
        {
            bool ok = Equals(expect, actual);
            if (!ok) _fail++;
            _log.Append(ok ? "PASS " : "FAIL ").Append(name);
            if (!ok) _log.Append("  expect=").Append(expect).Append(" actual=").Append(actual);
            _log.AppendLine();
        }

        public void Initialize()
        {
            try
            {
                Run();
            }
            catch (System.Exception ex)
            {
                _log.AppendLine("EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
                _fail++;
            }
            // 结果目录：优先 BPPLOT_UNIT_OUT 环境变量（避免 USERS2 被主插件/旧部署消费）
            string dir = Environment.GetEnvironmentVariable("BPPLOT_UNIT_OUT");
            if (string.IsNullOrEmpty(dir))
            {
                try
                {
                    object u2 = Autodesk.AutoCAD.ApplicationServices.Application.GetSystemVariable("USERS2");
                    if (u2 != null && u2.ToString().Trim().Length > 0) dir = u2.ToString().Trim();
                }
                catch { }
            }
            if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
            File.WriteAllText(Path.Combine(dir, "p0_unit_result.txt"),
                _log.ToString() + (_fail == 0 ? "\nALL PASS\n" : "\n" + _fail + " FAILURES\n"), Encoding.UTF8);
        }

        public void Terminate() { }

        static void Run()
        {
            // ---- 自然排序：A2 < A10；数字段按值；空串最后；字母段忽略大小写 ----
            Eq("nat A2<A10", -1, Math.Sign(FrameTemplate.NaturalCompare("A2", "A10")));
            Eq("nat A10>A2", 1, Math.Sign(FrameTemplate.NaturalCompare("A10", "A2")));
            Eq("nat A02==A2", 0, Math.Sign(FrameTemplate.NaturalCompare("A02", "A2")));
            Eq("nat A1<A2", -1, Math.Sign(FrameTemplate.NaturalCompare("A1", "A2")));
            Eq("nat 空最后(空vsA1)", 1, Math.Sign(FrameTemplate.NaturalCompare("", "A1")));
            Eq("nat 空最后(nullvsA1)", 1, Math.Sign(FrameTemplate.NaturalCompare(null, "A1")));
            Eq("nat a1==A1", 0, Math.Sign(FrameTemplate.NaturalCompare("a1", "A1")));
            Eq("nat 竖版1<竖版10", -1, Math.Sign(FrameTemplate.NaturalCompare("竖版1", "竖版10")));
            Eq("nat X9<X10", -1, Math.Sign(FrameTemplate.NaturalCompare("X9", "X10")));

            // ---- SortFrames：sortPriority 优先，其次图号自然序，同键保持原序 ----
            List<FrameInfo> fs = new List<FrameInfo>();
            string[] spec = { "B|0", "A10|0", "A2|0", "S1|1", "A1|1", "C|0" };
            foreach (string s in spec)
            {
                string[] p = s.Split('|');
                FrameInfo f = new FrameInfo();
                f.Number = p[0];
                f.SortPriority = int.Parse(p[1]);
                fs.Add(f);
            }
            FrameTemplate.SortFrames(fs);
            string got = "";
            foreach (FrameInfo f in fs) got += (f.Number ?? "-") + ",";
            // pri=1 组先出（组内自然序 A1<S1）；pri=0 按自然序 A2,A10,B
            Eq("sort pri+nat", "A1,S1,A2,A10,B,C,", got);

            List<FrameInfo> fs2 = new List<FrameInfo>();
            foreach (string n in new string[] { null, "A3", null, "A1" })
            {
                FrameInfo f = new FrameInfo();
                f.Number = n;
                fs2.Add(f);
            }
            FrameTemplate.SortFrames(fs2);
            string got2 = "";
            foreach (FrameInfo f in fs2) got2 += (f.Number ?? "-") + ",";
            Eq("sort null 后置且保序", "A1,A3,-,-,", got2);

            // ---- config v2：嵌套 templates 解析 + 老扁平键兼容 ----
            Dictionary<string, object> map;
            bool okJson = BPConfig.JsonParseObject(
                "{\n \"frameBlocks\": [\"TK-A1\"],\n \"fileTemplate\": \"{图号}_{图名}\",\n" +
                " \"templates\": [ { \"block\": \"TK-A1\", \"tags\": { \"number\": \"图号\", \"title\": [\"图名\", \"TITLE\"] },\n" +
                "   \"sortPriority\": 2, \"inset\": { \"left\": 5.5, \"top\": 3 }, \"infoCentering\": 1 },\n" +
                "  { \"block\": \"TK-A0\", \"sortPriority\": 0 } ]\n}", out map);
            Eq("json parse", true, okJson);
            Eq("json templates count", 2, ((List<object>)map["templates"]).Count);
            Dictionary<string, object> t0 =
                (Dictionary<string, object>)((List<object>)map["templates"])[0];
            TemplateDef td = TemplateDef.FromJson(t0);
            Eq("t0 block", "TK-A1", td.Block);
            Eq("t0 numberTag", "图号", td.NumberTags[0]);
            Eq("t0 titleTags", 2, td.NameTags.Count);
            Eq("t0 sortPriority", 2, td.SortPriority);
            Eq("t0 insetLeft", 5.5, td.InsetLeft);
            Eq("t0 insetTop", 3.0, td.InsetTop);
            Eq("t0 infoCentering", true, td.InfoCentering);
            TemplateDef td1 =
                TemplateDef.FromJson((Dictionary<string, object>)((List<object>)map["templates"])[1]);
            Eq("t1 block", "TK-A0", td1.Block);
            Eq("t1 insetBlank", false, td1.HasInset);

            // 值含逗号/引号转义（v0.6 回归项不回退）
            Dictionary<string, object> map2;
            Eq("json 转义逗号", true, BPConfig.JsonParseObject(
                "{ \"fileTemplate\": \"{图号}_a,b\\\"c\" }", out map2));
            Eq("json 转义值", "{图号}_a,b\"c", (string)map2["fileTemplate"]);

            // ---- 模板查找/标签回退 ----
            BPConfig c = new BPConfig();
            c.Templates.Add(td);
            c.NumberTags.Add("DWGNO");
            Eq("find exact", td, c.FindTemplate("tk-a1"));
            Eq("find miss", null, c.FindTemplate("其它块"));
            Eq("tags block 优先", "图号", c.TagsFor("TK-A1", "number")[0]);
            Eq("tags 回退扁平", "DWGNO", c.TagsFor("别的块", "number")[0]);
            Eq("priority", 2, c.SortPriorityFor("TK-A1"));
            Eq("priority miss", 0, c.SortPriorityFor("别的块"));
        }
    }
}
