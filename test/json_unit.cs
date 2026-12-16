// json_unit.cs — BPConfig JSON 解析器独立调试（Config.cs 不依赖 AutoCAD，可控制台直跑）
using System;
using System.IO;
using System.Collections.Generic;
using BpPlot;

static class JsonUnit
{
    static void Dump(Dictionary<string, object> map, string ind)
    {
        foreach (KeyValuePair<string, object> kv in map)
        {
            Dictionary<string, object> sub = kv.Value as Dictionary<string, object>;
            List<object> arr = kv.Value as List<object>;
            if (sub != null) { Console.WriteLine(ind + kv.Key + ": {"); Dump(sub, ind + "  "); Console.WriteLine(ind + "}"); }
            else if (arr != null)
            {
                Console.WriteLine(ind + kv.Key + ": [");
                foreach (object o in arr)
                {
                    Dictionary<string, object> ao = o as Dictionary<string, object>;
                    if (ao != null) { Console.WriteLine(ind + "  {"); Dump(ao, ind + "    "); Console.WriteLine(ind + "  }"); }
                    else Console.WriteLine(ind + "  " + o);
                }
                Console.WriteLine(ind + "]");
            }
            else Console.WriteLine(ind + kv.Key + ": " + kv.Value);
        }
    }

    static int Main(string[] args)
    {
        string[] probes = new string[]
        {
            "{ \"a\": \"x\" }",
            "{ \"a\": [\"x\", \"y\"] }",
            "{ \"a\": 1.5 }",
            "{ \"a\": {} }",
            "{ \"a\": [] }",
            "{ \"a\": [ { \"b\": \"v\" } ] }",
            "{ \"a\": { \"c\": 1.5, \"d\": [1, 2] } }",
            "{ \"a\": [ { \"b\": \"v\", \"c\": [1, 2] } ] }",
            "{ \"a\": [\"x\", \"y\"], \"b\": { \"c\": 1.5, \"d\": [ { \"e\": \"v\", \"f\": [1, 2] } ] } }",
            "{\n \"frameBlocks\": [\"TK-A1\"],\n \"templates\": [ { \"block\": \"TK-A1\", \"tags\": { \"number\": \"图号\", \"title\": [\"图名\", \"TITLE\"] },\n   \"sortPriority\": 2, \"inset\": { \"left\": 5.5, \"top\": 3 }, \"infoCentering\": 1 } ]\n}",
            // v0.8b：字面量与尾逗号（手编 JSON 常见；旧版遇之整份解析失败静默回退默认）
            "{ \"infoCentering\": true }",
            "{ \"infoCentering\": false }",
            "{ \"tags\": null }",
            "{ \"numberTags\": [\"A\", \"B\",] }",
            "{ \"a\": 1, }",
            "{ \"minPolylineSide\": 0, \"fileTemplate\": \"{图号}\", \"templates\": null, }"
        };
        int bad = 0;
        foreach (string p in probes)
        {
            Dictionary<string, object> map;
            bool ok = BPConfig.JsonParseObject(p, out map);
            if (!ok)
            {
                bad++;
                Console.WriteLine("FAIL " + p.Replace("\n", "\\n").Substring(0, Math.Min(70, p.Length)));
            }
            else Console.WriteLine("PASS " + p.Replace("\n", "\\n").Substring(0, Math.Min(70, p.Length)));
        }
        return bad == 0 ? 0 : 1;
    }
}
