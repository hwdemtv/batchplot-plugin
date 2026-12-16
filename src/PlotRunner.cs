// PlotRunner.cs — M3/M4 三阶段出图管线（M0 拆分自 BPPlot.cs）
// 阶段一：逐框构建页面设置（空窗跳过）；阶段二：逐框出图；阶段三：裁切 + 合并。
// 目录导出走 SheetIndex（CSV + Excel）。
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.PlottingServices;
#if ACAD_NET8
// net8（AutoCAD 2025+）：Application 静态类移至 Core
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
#else
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
#endif

namespace BpPlot
{
    // 一次出图任务的全部参数（对话框 OK 后 / 自动命令组装）
    public class PlotJob
    {
        public List<FrameInfo> Frames;
        public int GlobalScale = 100;
        public string OutDir;
        public bool Mono = true;
        public double Margin;
        public bool Merge;
        public OutputFormat Format = OutputFormat.Pdf;
    }

    public static class PlotRunner
    {
        // ---------- 批量出图核心（BPLOT/BPLOTAUTO/BP1/BPLOTMERGE 共用） ----------
        public static void Plot(Document doc, PlotJob job)
        {
            Editor ed = doc.Editor;
            List<FrameInfo> frames = job.Frames;
            int scale = job.GlobalScale;
            string outDir = job.OutDir;
            bool mono = job.Mono;
            double margin = job.Margin;
            bool merge = job.Merge;
            FormatProfile prof = FormatProfiles.Get(job.Format);
            if (merge && job.Format != OutputFormat.Pdf)
            {
                // PdfSharp 只认 PDF；DWF/光栅/PLT/EPS 逐页输出
                ed.WriteMessage("\n[note] 合成单文件仅 PDF 格式支持，本次 " + prof.Ext.ToUpperInvariant()
                    + " 按逐页输出\n");
                merge = false;
            }

            object oldBg = null;
            object oldTf = null;
            try
            {
                oldBg = AcadApp.GetSystemVariable("BACKGROUNDPLOT");
                AcadApp.SetSystemVariable("BACKGROUNDPLOT", 0);
            }
            catch { }
            try
            {
                // M7 文字填充：出图期 TEXTFILL=1（TrueType 文字实心填充），出图后恢复
                oldTf = AcadApp.GetSystemVariable("TEXTFILL");
                AcadApp.SetSystemVariable("TEXTFILL", 1);
            }
            catch { }

            int beforeDedupe = frames.Count;
            FrameCollector.DropContained(frames);
            if (frames.Count < beforeDedupe)
                ed.WriteMessage("\nBPLOT: 剔除包含/重复图框 " + (beforeDedupe - frames.Count)
                    + " 个，实际出图 " + frames.Count + " 个\n");
            // 出图顺序：模板 sortPriority → 图号自然排序（A2 < A10）
            FrameTemplate.SortFrames(frames);
            if (outDir == null || outDir.Trim().Length == 0)
                outDir = DefaultOutDir(doc.Database, "PDF_OUT");
            // 规范化路径：脚本/USERS2 常用正斜杠（C:/dir），DWF 写出器不认正斜杠文件路径
            // （PDF/CSV 各自的 IO 无此问题）；统一转回 Windows 反斜杠形式
            try { outDir = Path.GetFullPath(outDir.Trim()); } catch { }
            ed.WriteMessage(string.Format("\nBPLOT v{0}: {1} 个图框，比例 1:{2}{3}{4}{5}，输出 {6}\n",
                BpVersion.Number, frames.Count, scale, mono ? "，黑白" : "，彩色",
                margin != 0 ? "，留白" + margin.ToString("0.##") + "mm" : "",
                merge ? "，合成单" + prof.Ext.ToUpperInvariant() : "", outDir));

            int ok = 0, fail = 0;
            List<string[]> csvRows = new List<string[]>();
            var pages = new List<object[]>();   // 提升作用域：EndPlot 后的落盘校验也要读

            PlotEngine pe = null;
            try
            {
                Directory.CreateDirectory(outDir);
                pe = PlotFactory.CreatePublishEngine();
                pe.BeginPlot(null, null);

                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    ObjectId layId = LayoutManager.Current.GetLayoutId("Model");
                    Layout lay = tr.GetObject(layId, OpenMode.ForWrite) as Layout;
                    if (lay == null)
                        throw new System.Exception("无法打开 Model 布局");

                    PlotSettingsValidator val = PlotSettingsValidator.Current;

                    // 设备 + 可用纸张表（只取一次，用 detached 对象探测）
                    List<Media> medias;
                    using (PlotSettings probe = new PlotSettings(true))

                    {
                        val.SetPlotConfigurationName(probe, prof.Device, null);
                        medias = PageBuilder.ParseMediaList(val.GetCanonicalMediaNameList(probe));
                    }
                    if (medias.Count == 0)
                        throw new System.Exception("打印设备 " + prof.Device + " 无可用毫米/像素纸型"
                            + (prof.StockDevice ? "" : "（该设备非 AutoCAD 出厂自带，可用 ADDAPLOTTER 向导自建或改用 PDF/DWF/JPG/PNG）"));

                    string ctb = mono ? PageBuilder.FindCtb(val) : null;
                    if (mono)
                        ed.WriteMessage(ctb != null
                            ? "黑白打印样式: " + ctb + "\n"
                            : "黑白打印样式: 未找到 monochrome.ctb，按彩色输出\n");

                    HashSet<string> usedNames = new HashSet<string>();
                    string mergedPath = merge
                        ? Path.Combine(outDir, FrameTemplate.Sanitize(Path.GetFileNameWithoutExtension(doc.Name))
                            + "_合并." + prof.Ext)
                        : null;
                    List<MergeItem> mergeItems = merge ? new List<MergeItem>() : null;
                    FrameCollector.ResetVisCache();

                    // 模型空间实体外接框清单（一次遍历缓存，窗口可见性扫描用）
                    List<EntBox> msBoxes;
                    {
                        BlockTable bt2 = (BlockTable)tr.GetObject(doc.Database.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms2 = (BlockTableRecord)tr.GetObject(bt2[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                        msBoxes = FrameCollector.BuildEntityBoxes(tr, ms2);
                    }

                    // 阶段一：逐框构建页面设置（跳过窗口内无可见内容的空图框）
                    int seq = 0;
                    foreach (FrameInfo f in frames)
                    {
                        seq++;
                        int fscale = f.Scale > 0 ? f.Scale : scale;
                        string fname = FrameTemplate.ApplyTemplate(f, fscale, seq);
                        string baseName = FrameTemplate.Sanitize(fname);
                        string uniq = baseName;
                        int k = 2;
                        while (!usedNames.Add(uniq.ToUpperInvariant()))
                            uniq = baseName + "_" + (k++);

                        if (FrameCollector.CountVisibleInWindow(tr, msBoxes, f) == 0)
                        {
                            ed.WriteMessage("  [SKIP] " + fname + "（窗口内无可见内容：图层冻结/关闭或内容为空）\n");
                            csvRows.Add(new string[] { seq.ToString(), "",
                                f.Number ?? "", f.Title ?? "", "1:" + fscale, "", "SKIP(无可见内容)" });
                            continue;
                        }

                        try
                        {
                            if (fscale != scale)
                                ed.WriteMessage("  [note] " + fname + " 使用图框内比例 1:" + fscale + "\n");
                            string mediaUsed;
                            double paperW, paperH, trueW, trueH;
                            int rotUsed;
                            // 块模板 inset（mm，纸面口径）→ 图形单位
                            TemplateDef tmpl = string.IsNullOrEmpty(f.BlockName)
                                ? null : BPConfig.Current.FindTemplate(f.BlockName);
                            double inL = tmpl != null ? tmpl.InsetLeft * fscale : 0;
                            double inR = tmpl != null ? tmpl.InsetRight * fscale : 0;
                            double inT = tmpl != null ? tmpl.InsetTop * fscale : 0;
                            double inB = tmpl != null ? tmpl.InsetBottom * fscale : 0;
                            PlotInfo pi = PageBuilder.Build(val, lay, f, fscale, medias, doc, ctb, margin,
                                prof.Device, prof.Raster,
                                inL, inR, inT, inB,
                                out mediaUsed, out paperW, out paperH, out trueW, out trueH, out rotUsed);
                            string csvName = merge ? ("#第" + (pages.Count + 1) + "页") : (uniq + "." + prof.Ext);
                            // 仅当"纸张大于内容超过 0.5mm"才需要裁切：
                            // 负留白语义=固定纸张，纸张小于内容(clipRisk 布满)时也不得裁
                            // 非可裁格式（DWF/光栅/PLT/EPS：页=纸）跳过裁切
                            bool crop = prof.CanCrop && margin >= 0 && trueW > 0 &&
                                (paperW - trueW > 0.5 || paperH - trueH > 0.5);
                            pages.Add(new object[] { pi, uniq, csvName,
                                new string[] { seq.ToString(), csvName, f.Number ?? "", f.Title ?? "",
                                    "1:" + fscale, mediaUsed, "OK" },
                                paperW, paperH, trueW, trueH, crop, rotUsed });
                        }
                        catch (System.Exception ex)
                        {
                            fail++;
                            ed.WriteMessage("  [FAIL] " + fname + ": " + ex.Message + "\n");
                            csvRows.Add(new string[] { seq.ToString(), "", f.Number ?? "", f.Title ?? "",
                                "1:" + fscale, "", "FAIL" });
                        }
                    }

                    // 阶段二：逐框出图（该路径久经验证）
                    foreach (object[] p in pages)
                    {
                        PlotInfo pi = (PlotInfo)p[0];
                        string file = Path.Combine(outDir, (string)p[1] + "." + prof.Ext);
                        try
                        {
                            pe.BeginDocument(pi, Path.GetFileName(doc.Name), null, 1, true, file);
                            EmitPage(pe, pi, true);
                            pe.EndDocument(null);
                            ok++;
                            ed.WriteMessage("  [OK] " + (string)p[2] + "\n");
                        }
                        catch (System.Exception ex)
                        {
                            fail++;
                            try { pe.EndDocument(null); } catch { }   // BeginDocument 成功后半途失败时复位引擎
                            ((string[])p[3])[6] = "FAIL";             // CSV 与统计同步，不再虚计 OK
                            ed.WriteMessage("  [FAIL] " + (string)p[2] + ": " + ex.Message + "\n");
                        }
                    }

                    // 阶段三：非标准幅面裁切到真实图幅（① 任意尺寸纸张；rot=90 页做旋转补偿）
                    foreach (object[] p in pages)
                    {
                        if (!(bool)p[8]) continue;
                        string file = Path.Combine(outDir, (string)p[1] + "." + prof.Ext);
                        if (PdfCrop.Crop(file, (double)p[6], (double)p[7], (double)p[4], (double)p[5], (int)p[9]))
                        {
                            csvRowPatch(p, ((double)p[6]).ToString("0.#") + "x" + ((double)p[7]).ToString("0.#") + "mm");
                            ed.WriteMessage("  [crop] " + (string)p[2] + " -> 真实图幅 "
                                + ((double)p[6]).ToString("0.#") + "x" + ((double)p[7]).ToString("0.#") + "mm\n");
                        }
                        else
                        {
                            ed.WriteMessage("  [crop失败] " + (string)p[2] + ": 裁切未生效，保留整幅纸张页"
                                + "（请确认 PdfSharp.dll 与 BPPlot.dll 同目录）\n");
                        }
                    }

                    // 合并模式：PdfSharp 合成单文件（页序=目录顺序，书签=图号图名文件名）。
                    // 只并入出图成功（OK）的页：失败页若残留上次运行的同名旧 PDF，混进新册会被误当成新图
                    if (merge && pages.Count > 0)
                    {
                        foreach (object[] p in pages)
                        {
                            if (((string[])p[3])[6] != "OK") continue;   // 出图失败的页不进册
                            mergeItems.Add(new MergeItem
                            {
                                File = Path.Combine(outDir, (string)p[1] + "." + prof.Ext),
                                Bookmark = (string)p[1],
                                Group = null
                            });
                        }
                        if (mergeItems.Count > 0)
                        {
                            string mergeErr;
                            if (PdfMerge.Merge(mergeItems, mergedPath,
                                Path.GetFileNameWithoutExtension(doc.Name), false, out mergeErr))
                                ed.WriteMessage("合并 " + prof.Ext.ToUpperInvariant() + "(" + mergeItems.Count + "页,含书签): " + mergedPath + "\n");
                            else
                                ed.WriteMessage("PDF 合并失败: " + mergeErr
                                    + "（保留逐页文件；若提示找不到 PdfSharp 请确认其与 BPPlot.dll 同目录）\n");
                        }
                        else
                            ed.WriteMessage("本次无出图成功页，跳过合并\n");
                    }
                    foreach (object[] p in pages) csvRows.Add((string[])p[3]);
                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("BPLOT 致命错误: " + ex.Message + "\n");
            }
            finally
            {
                if (pe != null)
                {
                    try { pe.EndPlot(null); } catch { }
                }
            }

            // 非 PDF 格式落盘校验：引擎报告 OK 不代表写出器真落了盘（本机 AutoCAD 2023 的
            // DWF6 写出器在"加载即出图"脚本上下文下观察到不落盘）；缺文件如实改记 FAIL
            if (prof.Ext != "pdf" && pages.Count > 0)
            {
                foreach (object[] p in pages)
                {
                    if (((string[])p[3])[6] != "OK") continue;
                    string file = Path.Combine(outDir, (string)p[1] + "." + prof.Ext);
                    if (!File.Exists(file))
                    {
                        fail++; ok--;
                        ((string[])p[3])[6] = "FAIL";
                        ed.WriteMessage("  [落盘失败] " + (string)p[2]
                            + "：引擎报告成功但文件未生成（该设备在脚本上下文的已知限制），建议改用 PDF 或界面模式\n");
                    }
                }
            }

            SheetIndex.Write(outDir, csvRows, ed);
            ed.WriteMessage(string.Format("\nBPLOT_SUMMARY OK={0} FAIL={1}\n", ok, fail));

            // 机器可读状态（M6 批处理编排用）：BPPLOT_STATUS_FILE 非空时追加一行
            // DWG=<名>\tOK=n\tFAIL=m\tTIME=...；批打工具据此汇总失败清单，无需解析控制台日志
            string statusFile = null;
            try { statusFile = Environment.GetEnvironmentVariable("BPPLOT_STATUS_FILE"); } catch { }
            if (!string.IsNullOrEmpty(statusFile))
            {
                try
                {
                    string docName = "未命名";
                    try { docName = Path.GetFileNameWithoutExtension(doc.Name); } catch { }
                    File.AppendAllText(statusFile,
                        string.Format("DWG={0}\tOK={1}\tFAIL={2}\tTIME={3}\r\n",
                            docName, ok, fail, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
                        Encoding.UTF8);
                }
                catch { }
            }

            if (oldBg != null)
            {
                try { AcadApp.SetSystemVariable("BACKGROUNDPLOT", oldBg); } catch { }
            }
            if (oldTf != null)
            {
                try { AcadApp.SetSystemVariable("TEXTFILL", oldTf); } catch { }
            }
        }

        // 引擎提交一页（lastPage：单文件多页时仅末页为 true）
        public static void EmitPage(PlotEngine pe, PlotInfo pi, bool lastPage)
        {
            pe.BeginPage(new PlotPageInfo(), pi, lastPage, null);
            pe.BeginGenerateGraphics(null);
            pe.EndGenerateGraphics(null);
            pe.EndPage(null);
        }

        static void csvRowPatch(object[] p, string paperSuffix)
        {
            string[] row = (string[])p[3];
            row[5] = row[5] + "->" + paperSuffix;
        }

        // 默认输出目录：DWG 所在目录；未保存图纸（无路径）回退到"我的文档"，
        // 避免相对路径落到 AutoCAD 当前工作目录（安装目录/随机位置）
        public static string DefaultOutDir(Database db, string sub)
        {
            string dir = null;
            try { dir = Path.GetDirectoryName(db.Filename); } catch { }
            if (string.IsNullOrEmpty(dir))
                dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Path.Combine(dir, sub);
        }
    }
}
