// SheetIndex.cs — M4 图纸目录导出（M0 拆分自 BPPlot.cs；Excel 为 P0 新增）
// CSV（原样保留）+ SpreadsheetML 2003 XML（.xls，零依赖：表头着色/列宽，Excel/WPS 直接打开）。
// 需要真 .xlsx 时再引入 DocumentFormat.OpenXml（MIT，net462 可用）——当前不引。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.EditorInput;

namespace BpPlot
{
    public static class SheetIndex
    {
        // 图纸目录 CSV + 纸张统计（A 系折算 A4 当量；按序号排序输出）+ SpreadsheetML Excel
        public static void Write(string outDir, List<string[]> rows, Editor ed)
        {
            try
            {
                // 行按序号排序（SKIP 行与 OK 行原本分组乱序，阅读困难）
                List<string[]> ordered = new List<string[]>(rows);
                ordered.Sort(delegate(string[] a, string[] b)
                {
                    int ia, ib;
                    int.TryParse(a[0], out ia);
                    int.TryParse(b[0], out ib);
                    return ia.CompareTo(ib);
                });

                // 纸张统计（裁切过的页优先按真实图幅折算）
                Dictionary<string, int> cnt = new Dictionary<string, int>();
                foreach (string[] r in ordered)
                {
                    if (r[6] != "OK") continue;
                    string std = null;
                    int arrow = r[5].IndexOf("->");
                    if (arrow >= 0)
                    {
                        Match tm = Regex.Match(r[5].Substring(arrow + 2), @"^(\d+(?:\.\d+)?)x(\d+(?:\.\d+)?)mm$");
                        if (tm.Success)
                            std = FoldStandard(double.Parse(tm.Groups[1].Value, CultureInfo.InvariantCulture),
                                               double.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture));
                    }
                    if (std == null) std = FoldStandard(r[5]);
                    if (std != null)
                    {
                        if (!cnt.ContainsKey(std)) cnt[std] = 1;
                        else cnt[std]++;
                    }
                }
                Dictionary<string, int> units = new Dictionary<string, int>();
                units["A0"] = 16; units["A1"] = 8; units["A2"] = 4; units["A3"] = 2; units["A4"] = 1;
                int a4 = 0;
                List<string> parts = new List<string>();
                List<string> order = new List<string> { "A0", "A1", "A2", "A3", "A4" };
                foreach (string key in order)
                {
                    if (!cnt.ContainsKey(key)) continue;
                    parts.Add(key + "x" + cnt[key]);
                    int u;
                    if (units.TryGetValue(key, out u)) a4 += u * cnt[key];
                }
                string statsText = a4 > 0
                    ? "纸张统计: " + string.Join("；", parts.ToArray()) + "；A4当量合计: " + a4
                    : "";
                string csvParts = string.Join("；", parts.ToArray());   // v0.7 CSV 统计行布局用

                WriteCsv(Path.Combine(outDir, "图纸目录.csv"), ordered, csvParts, a4, ed);
                WriteExcel(Path.Combine(outDir, "图纸目录.xls"), ordered, statsText, ed);
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("目录导出失败: " + ex.Message + "\n");
            }
        }

        static void WriteCsv(string csvPath, List<string[]> ordered, string csvParts, int a4, Editor ed)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("序号,文件名,图号,图名,比例,纸张,结果\r\n");
                foreach (string[] r in ordered)
                {
                    sb.Append(r[0]).Append(',').Append(Csv(r[1])).Append(',')
                      .Append(Csv(r[2])).Append(',').Append(Csv(r[3])).Append(',')
                      .Append(r[4]).Append(',').Append(Csv(r[5])).Append(',').Append(r[6]).Append("\r\n");
                }
                if (a4 > 0)
                {
                    // v0.7 的 CSV 统计行布局（纸张统计/A4当量分列）
                    sb.Append("\r\n纸张统计:,").Append(csvParts)
                      .Append(",A4当量合计:,").Append(a4).Append("\r\n");
                    ed.WriteMessage("纸张统计: " + csvParts.Replace("；", " ")
                        + "（A4当量 " + a4 + " 张）\n");
                }
                File.WriteAllText(csvPath, sb.ToString(), Encoding.UTF8);
                ed.WriteMessage("目录已导出: " + csvPath + "\n");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("CSV 导出失败: " + ex.Message + "\n");
            }
        }

        // ---------- SpreadsheetML 2003（XML 文本即 .xls，零依赖） ----------
        static void WriteExcel(string xlsPath, List<string[]> ordered, string statsText, Editor ed)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
                sb.Append("<?mso-application progid=\"Excel.Sheet\"?>\n");
                sb.Append("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\"\n");
                sb.Append(" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">\n");
                sb.Append(" <Styles>\n");
                // 表头：加粗 + 浅蓝底 + 细边框
                sb.Append("  <Style ss:ID=\"hdr\"><Font ss:Bold=\"1\" ss:FontName=\"微软雅黑\"/>")
                  .Append("<Interior ss:Color=\"#D9E1F2\" ss:Pattern=\"Solid\"/>")
                  .Append("<Borders><Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\"/></Borders>")
                  .Append("<Alignment ss:Vertical=\"Center\"/></Style>\n");
                // 正文：微软雅黑 + 细边框
                sb.Append("  <Style ss:ID=\"cell\"><Font ss:FontName=\"微软雅黑\"/>")
                  .Append("<Borders>")
                  .Append("<Border ss:Position=\"Bottom\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\"/>")
                  .Append("<Border ss:Position=\"Left\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\"/>")
                  .Append("<Border ss:Position=\"Right\" ss:LineStyle=\"Continuous\" ss:Weight=\"1\"/>")
                  .Append("</Borders><Alignment ss:Vertical=\"Center\"/></Style>\n");
                // 统计行：加粗
                sb.Append("  <Style ss:ID=\"stat\"><Font ss:Bold=\"1\" ss:FontName=\"微软雅黑\"/></Style>\n");
                sb.Append(" </Styles>\n");
                sb.Append(" <Worksheet ss:Name=\"图纸目录\">\n");
                sb.Append("  <Table>\n");
                double[] widths = new double[] { 36, 230, 90, 230, 60, 150, 70 };
                foreach (double w in widths) sb.Append("   <Column ss:Width=\"").Append(w).Append("\"/>\n");

                string[] headers = new string[] { "序号", "文件名", "图号", "图名", "比例", "纸张", "结果" };
                sb.Append("   <Row ss:Height=\"20\">");
                foreach (string h in headers)
                    sb.Append("<Cell ss:StyleID=\"hdr\"><Data ss:Type=\"String\">").Append(Xml(h)).Append("</Data></Cell>");
                sb.Append("</Row>\n");

                foreach (string[] r in ordered)
                {
                    sb.Append("   <Row>");
                    for (int i = 0; i < r.Length && i < headers.Length; i++)
                    {
                        // 序号列写数值，便于 Excel 内排序
                        int num = 0;
                        bool isNum = i == 0 && int.TryParse(r[i], out num);
                        sb.Append("<Cell ss:StyleID=\"cell\"><Data ss:Type=\"")
                          .Append(isNum ? "Number" : "String").Append("\">")
                          .Append(isNum ? num.ToString(CultureInfo.InvariantCulture) : Xml(r[i]))
                          .Append("</Data></Cell>");
                    }
                    sb.Append("</Row>\n");
                }
                if (statsText.Length > 0)
                {
                    sb.Append("   <Row/>");
                    sb.Append("   <Row><Cell ss:StyleID=\"stat\"><Data ss:Type=\"String\">")
                      .Append(Xml(statsText)).Append("</Data></Cell></Row>\n");
                }
                sb.Append("  </Table>\n");
                sb.Append(" </Worksheet>\n");
                sb.Append("</Workbook>\n");
                System.IO.File.WriteAllText(xlsPath, sb.ToString(), new UTF8Encoding(true));
                ed.WriteMessage("Excel 目录已导出: " + xlsPath + "\n");
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("Excel 目录导出失败（CSV 不受影响）: " + ex.Message + "\n");
            }
        }

        static string Xml(string s)
        {
            return SecurityElement.Escape(s == null ? "" : s);
        }

        static string Csv(string s) { return "\"" + (s ?? "").Replace("\"", "\"\"") + "\""; }

        // 按纸张尺寸折算到 ISO A 系（取能容纳的最小标准，横竖均认，用于统计）
        static string FoldStandard(string canonical)
        {
            if (canonical == null) return null;
            Media md = PageBuilder.ParseMedia(canonical);
            if (md == null) return null;
            return FoldStandard(md.W, md.H);
        }

        // 尺寸重载：容差 3mm（加长幅/裁切后真实图幅常比名义 A 系大零点几毫米，1mm 容差会高估一档）
        static string FoldStandard(double w, double h)
        {
            double[,] std = new double[,] { { 297, 210 }, { 420, 297 }, { 594, 420 }, { 841, 594 }, { 1189, 841 } };
            string[] names = new string[] { "A4", "A3", "A2", "A1", "A0" };
            double tol = 3.0;
            for (int i = 0; i < std.GetLength(0); i++)
                if ((w <= std[i, 0] + tol && h <= std[i, 1] + tol) || (w <= std[i, 1] + tol && h <= std[i, 0] + tol))
                    return names[i];
            return "A0";
        }
    }
}
