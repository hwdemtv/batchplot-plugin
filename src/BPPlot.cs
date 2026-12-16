// BPPlot.cs — AutoCAD 批量打印 MVP（原创实现）
// 功能：识别模型空间图框（图块/闭合多段线），按打印比例自动匹配纸张，
//       逐框输出 PDF（DWG To PDF.pc3，精确比例，居中）。
// 命令：BPLOT      交互式：手选图框 → 输入比例 → 输入输出目录
//       BPLOTAUTO  脚本/自动化：自动识别全部图框，比例取 USERS1，输出目录取 USERS2
// 目标平台：AutoCAD 2021~2024（.NET Framework 4.8），本机 AutoCAD 2023 验证
// 无任何硬件指纹采集、无网络访问。
//
// v0.8（P0 地基）：单文件拆分为模块（FrameInfo/Config/FrameCollector/FrameTemplate/
//   PageBuilder/PlotRunner/FormatProfiles/PdfCrop/PdfMerge/SheetIndex，实现与命令层分离）；
//   config v2 模板库（按块名标签/排序优先级/inset，向后兼容）；出图顺序=模板优先级→
//   图号自然排序（A2<A10）；对话框重复图号/文件名整行标红；BPCHECK 预检高亮；
//   SpreadsheetML Excel 目录（图纸目录.xls，零依赖）。
//
// v0.6 修复（2026-09）：
//   1. CropPdf 支持旋转页（rot=90）：竖版图框不再被裁切错位（先按 BPPLOT_KEEP_ORIG=1
//      实测中间 PDF 形态后定稿变换）
//   2. 图框收集只认模型空间实体（OwnerId 校验），布局页签/跨布局选择不再产生幽灵图框
//   3. 比例解析防溢出（TryParse）；非标准比例（1:150/250/500/1000 等）改用
//      SetCustomPrintScale，去掉 1000 → 1000:1 的错误枚举映射
//   4. 未保存图纸默认输出目录回退到"我的文档"；设备探测/建目录异常就地报错
//   5. 负留白与"纸张小于内容"时不再进入裁切阶段（语义与文档一致）
//   6. 加载即出图（USERS2 触发）仅 accoreconsole 生效，GUI 下 NETLOAD 不再误触发
//   7. config.json 换成正规迷你 JSON 解析器（值含逗号/转义不再解析错乱）
//   8. 对话框：提交前 EndEdit；勾选列单击即切换；DPI 自适应；预览含留白
//   9. 出图失败的页 CSV 记 FAIL；合并跳过缺失页并报出真实原因
//  10. 空窗判定自动模式下排除图框自身；剔除包含框有提示；CSV 按序号排序；
//      文件名处理 Windows 保留名与尾部点；纸张统计按真实图幅折算
//  11. 性能：模型空间实体外接框一次性缓存（可见性检查与 BPSPLIT 共用）

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using PdfSharp.Pdf;
using PdfSharp.Drawing;
#if ACAD_NET8
// net8（AutoCAD 2025+）：Application 静态类移至 Core
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using AcadGuiApp = Autodesk.AutoCAD.ApplicationServices.Application;
#else
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
using AcadGuiApp = Autodesk.AutoCAD.ApplicationServices.Application;
#endif

namespace BpPlot
{
    // 加载入口：脚本模式下（USERS2 已设）加载即出图，绕开控制台命令注册限制
    public class App : Autodesk.AutoCAD.Runtime.IExtensionApplication
    {
        public void Initialize()
        {
            // 图形界面：挂「BP-批量打印」菜单栏（重复 NETLOAD 自动去重）
            bool isConsole = false;
            try
            {
                isConsole = string.Equals(Process.GetCurrentProcess().ProcessName,
                    "accoreconsole", StringComparison.OrdinalIgnoreCase);
            }
            catch { }

            if (!isConsole)
            {
                BpMenu.Install();
                return;
            }

            try
            {
                // 控制台专属："加载即出图"（USERS2 非空触发）。
                // 完整版 acad 的 USERS2 是通用变量，其他 LISP/插件可能正在用，
                // 静默整图批打属于误伤；GUI 下请手动执行 BPLOTAUTO 或用菜单。
                string dir = "";
                object u2 = AcadApp.GetSystemVariable("USERS2");
                if (u2 != null) dir = u2.ToString().Trim();
                if (dir.Length > 0)
                {
                    int scale = 100;
                    object u1 = AcadApp.GetSystemVariable("USERS1");
                    if (u1 != null)
                    {
                        int v;
                        if (int.TryParse(u1.ToString(), out v) && v >= 1) scale = v;
                    }
                    // 防重复：立即清空触发条件
                    try { AcadApp.SetSystemVariable("USERS2", ""); }
                    catch { }
                    Document doc = AcadApp.DocumentManager.MdiActiveDocument;
                    if (doc != null) new Cmds().Run(doc, true, scale, dir);
                }
            }
            catch (System.Exception ex)
            {
                try
                {
                    Document d = AcadApp.DocumentManager.MdiActiveDocument;
                    if (d != null) d.Editor.WriteMessage("\nBPPLOT Init 异常: " + ex.Message + "\n");
                }
                catch { }
            }
        }

        public void Terminate() { }
    }

    public class Cmds
    {
        // ---------- 交互式入口（对话框） ----------
        [CommandMethod("BPLOT", CommandFlags.Modal)]
        public void BpInteractive()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            BPConfig.Reload();   // 手编 config.json 在下一次命令生效（BPTEACH/导入后磁盘为准）

            List<FrameInfo> frames;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                frames = FrameCollector.Collect(ed, db, tr, false);   // 手选任意实体
                tr.Commit();
            }
            if (frames.Count == 0) { ed.WriteMessage("\nBPLOT: 未选择图框\n"); return; }
            FrameTemplate.SortFrames(frames);   // 对话框按出图顺序展示

            // 全局比例取 USERS1（与 BPLOTAUTO/BP1 一致；图框属性比例仍逐框优先）
            int globalScale = 100;
            try
            {
                object u1 = AcadApp.GetSystemVariable("USERS1");
                int v;
                if (u1 != null && int.TryParse(u1.ToString(), out v) && v >= 1) globalScale = v;
            }
            catch { }

            string outDir = "";
            try
            {
                object u2 = AcadApp.GetSystemVariable("USERS2");
                if (u2 != null) outDir = u2.ToString().Trim();
            }
            catch { }
            // USERS2 是通用变量，其他插件可能存了非路径文本：不像路径就不当输出目录
            if (outDir.Length > 0 && !LooksLikePath(outDir)) outDir = "";
            if (outDir.Length == 0) outDir = PlotRunner.DefaultOutDir(db, "PDF_OUT");

            // 探测纸张表（detached 对象，不动当前布局）；设备缺失时明确报错而非异常弹窗
            List<Media> medias;
            try
            {
                PlotSettingsValidator val = PlotSettingsValidator.Current;
                using (PlotSettings probe = new PlotSettings(true))
                {
                    val.SetPlotConfigurationName(probe, FormatProfiles.PdfDevice, null);
                    medias = PageBuilder.ParseMediaList(val.GetCanonicalMediaNameList(probe));
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("\nBPLOT: 打印设备 " + FormatProfiles.PdfDevice + " 不可用: " + ex.Message + "\n");
                return;
            }
            if (medias.Count == 0) { ed.WriteMessage("\nBPLOT: 打印设备无可用毫米纸张\n"); return; }

            BpForm form = new BpForm(frames, medias, globalScale, outDir, Path.GetFileName(db.Filename), doc);
            AcadGuiApp.ShowModalDialog(form);
            if (form.DialogResult != System.Windows.Forms.DialogResult.OK || form.Selected == null
                || form.Selected.Count == 0) return;

            PlotJob job = new PlotJob();
            job.Frames = form.Selected;
            job.GlobalScale = globalScale;
            job.OutDir = form.OutDir;
            job.Mono = form.Mono;
            job.Margin = form.Margin;
            job.Merge = form.Merge;
            job.Format = form.Format;
            PlotRunner.Plot(doc, job);
        }

        // ---------- 自动化入口（accoreconsole / 脚本） ----------
        [CommandMethod("BPLOTAUTO", CommandFlags.Modal)]
        public void BpAuto()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            BPConfig.Reload();

            int scale = 100;
            string outDir = "";
            try
            {
                object u1 = AcadApp.GetSystemVariable("USERS1");
                if (u1 != null)
                {
                    int v;
                    if (int.TryParse(u1.ToString(), out v) && v >= 1) scale = v;
                }
                object u2 = AcadApp.GetSystemVariable("USERS2");
                if (u2 != null) outDir = u2.ToString().Trim();
            }
            catch { }
            // GUI 下 USERS2 若被其他插件占了存非路径文本，不当输出目录（回退 DWG 所在目录）
            if (!LooksLikePath(outDir)) outDir = "";

            Run(doc, true, scale, outDir);
        }

        // ---------- 图框学习：选一个真实图框块，自动记录块名+属性标签映射 ----------
        [CommandMethod("BPTEACH", CommandFlags.Modal)]
        public void BpTeach()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            BPConfig.Reload();   // 手编内容先入内存，学习结果与其合并后再落盘
            PromptEntityOptions peo = new PromptEntityOptions("\n选择一个图框块: ");
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status != PromptStatus.OK) return;

            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                BlockReference br = tr.GetObject(per.ObjectId, OpenMode.ForRead) as BlockReference;
                if (br == null)
                {
                    ed.WriteMessage("BPTEACH: 选中的不是图块（闭合多段线图框无需学习，自动模式已支持）。\n");
                    return;
                }
                string name = FrameCollector.EffectiveName(tr, br);
                List<string> nums = new List<string>(), ttl = new List<string>(), scl = new List<string>(),
                    rev = new List<string>(), dt = new List<string>();
                foreach (ObjectId id in br.AttributeCollection)
                {
                    AttributeReference ar = tr.GetObject(id, OpenMode.ForRead) as AttributeReference;
                    if (ar == null || ar.Tag == null) continue;
                    string tag = ar.Tag;
                    string u = tag.ToUpperInvariant();
                    // 分类判定与 CollectFrames 共用；图号判定排除 TITLE/NAME，避免 DRAWINGTITLE 被归为图号
                    if (FrameCollector.IsNumberTag(tag, u)) nums.Add(tag);
                    else if (FrameCollector.IsNameTag(tag, u)) ttl.Add(tag);
                    else if (tag.Contains("比例") || u.Contains("SCALE")) scl.Add(tag);
                    else if (tag.Contains("版次") || u.Contains("REV") || u.Contains("VERSION")) rev.Add(tag);
                    else if (tag.Contains("日期") || u.Contains("DATE")) dt.Add(tag);
                }
                BPConfig c = BPConfig.Current;
                if (!FrameCollector.ListContainsI(c.FrameBlocks, name))
                {
                    c.FrameBlocks.Add(name);
                    ed.WriteMessage("BPTEACH: 学习图框块 [" + name + "]\n");
                }
                foreach (string t in nums) if (!FrameCollector.ListContainsI(c.NumberTags, t)) c.NumberTags.Add(t);
                foreach (string t in ttl) if (!FrameCollector.ListContainsI(c.NameTags, t)) c.NameTags.Add(t);
                foreach (string t in scl) if (!FrameCollector.ListContainsI(c.ScaleTags, t)) c.ScaleTags.Add(t);
                foreach (string t in rev) if (!FrameCollector.ListContainsI(c.RevTags, t)) c.RevTags.Add(t);
                foreach (string t in dt) if (!FrameCollector.ListContainsI(c.DateTags, t)) c.DateTags.Add(t);
                c.Save();
                tr.Commit();
            }
            ed.WriteMessage("BPTEACH: 已保存到 " + BPConfig.FilePath() + "，BPLOTAUTO 将自动识别该类图框。\n");
        }

        // ---------- 批量改图框信息（版次/日期） ----------
        [CommandMethod("BPREV", CommandFlags.Modal)]
        public void BpRev()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptSelectionResult psr = ed.GetSelection();
            if (psr.Status != PromptStatus.OK) return;

            PromptStringOptions ro = new PromptStringOptions("\n版次新值 (直接回车 = 自动 +1): ");
            PromptResult rr = ed.GetString(ro);
            if (rr.Status != PromptStatus.OK) return;
            string revNew = rr.StringResult == null ? "" : rr.StringResult.Trim();

            PromptStringOptions dopt = new PromptStringOptions("\n日期新值 (直接回车 = 今天): ");
            PromptResult dr = ed.GetString(dopt);
            if (dr.Status != PromptStatus.OK) return;
            string dateNew = dr.StringResult == null ? "" : dr.StringResult.Trim();
            if (dateNew.Length == 0) dateNew = DateTime.Now.ToString("yyyy.MM.dd");

            int changed = 0, frames = 0, skipped = 0;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null) continue;
                    try
                    {
                        BlockReference br = tr.GetObject(so.ObjectId, OpenMode.ForWrite) as BlockReference;
                        if (br == null) continue;
                        frames++;
                        foreach (ObjectId id in br.AttributeCollection)
                        {
                            AttributeReference ar = tr.GetObject(id, OpenMode.ForWrite) as AttributeReference;
                            if (ar == null || ar.Tag == null) continue;
                            string tag = ar.Tag;
                            string u = tag.ToUpperInvariant();
                            bool isRev = FrameCollector.TagMatch(BPConfig.Current.RevTags, tag) || tag.Contains("版次") || u.Contains("REV");
                            bool isDate = FrameCollector.TagMatch(BPConfig.Current.DateTags, tag) || tag.Contains("日期") || u.Contains("DATE");
                            if (isRev)
                            {
                                string v = revNew;
                                if (v.Length == 0)
                                {
                                    int cur, n;
                                    if (int.TryParse((ar.TextString ?? "").Trim(), out cur)) n = cur + 1;
                                    else n = 1;
                                    v = n.ToString();
                                }
                                ed.WriteMessage("  " + tag + ": " + (ar.TextString ?? "") + " -> " + v + "\n");
                                ar.TextString = v;
                                changed++;
                            }
                            else if (isDate)
                            {
                                ed.WriteMessage("  " + tag + ": " + (ar.TextString ?? "") + " -> " + dateNew + "\n");
                                ar.TextString = dateNew;
                                changed++;
                            }
                        }
                    }
                    catch (System.Exception)
                    {
                        skipped++;   // 图层锁定/实体不可写：跳过该图框，不再拖垮整条命令
                    }
                }
                tr.Commit();
            }
            ed.WriteMessage("BPREV: " + frames + " 个图框，更新 " + changed + " 处属性"
                + (skipped > 0 ? "，跳过 " + skipped + " 个（图层锁定/不可写）" : "")
                + "（U 命令可整体撤销）\n");
        }

        // ---------- 真彩转索引色（M7 质量辅助：黑白打印样式只作用于索引色的前置修复） ----------
        // 遍历选中实体，ColorMethod=ByColor（真彩 RGB）时查最近 ACI 改为索引色；
        // 跳过 ByLayer/ByBlock（随层/随块语义不应打断）
        [CommandMethod("BPCOLOR", CommandFlags.Modal)]
        public void BpColor()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            PromptSelectionResult psr = ed.GetSelection();
            if (psr.Status != PromptStatus.OK) return;

            int scanned = 0, changed = 0, skipped = 0;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                foreach (SelectedObject so in psr.Value)
                {
                    if (so == null) continue;
                    Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                    if (ent == null) continue;
                    scanned++;
                    Color c = ent.Color;
                    if (c.ColorMethod != ColorMethod.ByColor) continue;   // 只处理真彩
                    System.Drawing.Color rgb = c.ColorValue;
                    short aci;
                    try { aci = EntityColor.LookUpAci(rgb.R, rgb.G, rgb.B); }   // 最近邻 ACI（24bit→256）
                    catch { continue; }
                    try
                    {
                        ent.UpgradeOpen();
                        ent.Color = Color.FromColorIndex(ColorMethod.ByAci, aci);
                        changed++;
                    }
                    catch (System.Exception)
                    {
                        skipped++;   // 图层锁定等：跳过该实体，不再回滚整条命令
                    }
                }
                tr.Commit();
            }
            ed.WriteMessage(string.Format(
                "BPCOLOR: 扫描 {0} 个实体，真彩→索引 {1} 个{2}（U 可撤销）；ByLayer/ByBlock 未动\n",
                scanned, changed, skipped > 0 ? "，跳过 " + skipped + " 个（锁定/不可写）" : ""));
        }

        // ---------- 单张快打：默认参数，选完即出 ----------
        [CommandMethod("BP1", CommandFlags.Modal)]
        public void BpOne()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            ed.WriteMessage("\nBP1 单张快打：选择图框（任意实体，空格/回车确认）\n");
            BPConfig.Reload();

            int scale = 100;
            string outDir = "";
            try
            {
                object u1 = AcadApp.GetSystemVariable("USERS1");
                int v;
                if (u1 != null && int.TryParse(u1.ToString(), out v) && v >= 1) scale = v;
            }
            catch { }
            try
            {
                object u2 = AcadApp.GetSystemVariable("USERS2");
                if (u2 != null) outDir = u2.ToString().Trim();
            }
            catch { }
            if (!LooksLikePath(outDir)) outDir = "";   // USERS2 存了非路径文本时回退默认目录

            Database db = doc.Database;
            List<FrameInfo> frames;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                frames = FrameCollector.Collect(ed, db, tr, false);
                tr.Commit();
            }
            if (frames.Count == 0)
            {
                ed.WriteMessage("BP1: 未选择图框\n");
                return;
            }
            PlotJob job = new PlotJob();
            job.Frames = frames;
            job.GlobalScale = scale;
            job.OutDir = outDir;
            job.Mono = ReadMono();
            job.Margin = ReadMargin();
            job.Merge = ReadMerge();
            job.Format = ReadFormat();
            PlotRunner.Plot(doc, job);
        }

        // Lisp 探针：验证 LispFunction 在控制台的注册情况
        [LispFunction("BPVER")]
        public object BpVerLisp(ResultBuffer args)
        {
            return new ResultBuffer(new TypedValue((int)LispDataType.Text, "BPPlot v" + BpVersion.Number));
        }

        // ---------- 部署自检：验证当前环境里 PdfSharp 可加载、裁切管线可用 ----------
        // 非交互、秒级完成；用于 bundle/NETLOAD 等不同部署方式下的依赖排查
        [CommandMethod("BPSELFTEST")]
        public void BpSelfTest()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BPPlot", "selftest.log");
            Action<string> log = delegate(string s)
            {
                try { File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss ") + s + "\r\n", Encoding.UTF8); } catch { }
                if (doc != null) { try { doc.Editor.WriteMessage("\n" + s + "\n"); } catch { } }
            };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath));
                string tmp = Path.Combine(Path.GetTempPath(), "bp_selftest_src.pdf");
                PdfDocument d = new PdfDocument();
                PdfPage pg = d.AddPage();
                pg.Width = XUnit.FromMillimeter(100);
                pg.Height = XUnit.FromMillimeter(100);
                d.Save(tmp);
                d.Close();
                long before = new FileInfo(tmp).Length;
                bool cropped = PdfCrop.Crop(tmp, 60, 60, 100, 100, 0);
                long after = cropped && File.Exists(tmp) ? new FileInfo(tmp).Length : -1;
                if (File.Exists(tmp)) File.Delete(tmp);
                log(cropped
                    ? "BPSELFTEST 通过：PdfSharp 加载/保存/裁切均正常（" + before + "B -> " + after + "B, 60x60mm）"
                    : "BPSELFTEST 失败：CropPdf 未生效（PdfSharp 缺失或写入失败）");
            }
            catch (System.Exception ex)
            {
                log("BPSELFTEST 失败: " + ex.GetType().Name + ": " + ex.Message
                    + "（多为 PdfSharp.dll 未与 BPPlot.dll 同目录）");
            }
        }

        // ---------- 出图预检：识别框红色高亮 + 出图顺序序号，逐框缩放查看，退出即删 ----------
        // P0 交付的"预览最小形态"：出图前人工核对识别结果/顺序/空框，不产生任何输出文件。
        // 覆盖实体画在 BPLOT_CHECK 临时图层（红色、IsPlottable=false），命令结束或中断即删除。
        [CommandMethod("BPCHECK", CommandFlags.Modal)]
        public void BpCheck()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            const string CheckLayer = "BPLOT_CHECK";
            BPConfig.Reload();

            // 图框来源：手选（回车结束）；未选则自动识别（与 BPLOT/BPLOTAUTO 同口径）
            List<FrameInfo> frames;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                frames = FrameCollector.Collect(ed, db, tr, false);
                tr.Commit();
            }
            if (frames.Count == 0)
            {
                ed.WriteMessage("\n未手选图框，自动识别...");
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    frames = FrameCollector.Collect(ed, db, tr, true);
                    tr.Commit();
                }
                FrameCollector.DropContained(frames);
            }
            if (frames.Count == 0) { ed.WriteMessage("\nBPCHECK: 未识别到图框\n"); return; }
            FrameTemplate.SortFrames(frames);   // 预检顺序 = 实际出图顺序
            ed.WriteMessage(string.Format("\nBPCHECK: 共 {0} 框（红色框+序号为预检标记，不打印；顺序=出图顺序）\n",
                frames.Count));

            List<ObjectId> overlay = new List<ObjectId>();
            ObjectId layerId = ObjectId.Null;
            try
            {
                // ① 准备临时图层（沿用者先清上次残留），画覆盖框+序号
                using (DocumentLock dl = doc.LockDocument())
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
                    if (lt.Has(CheckLayer))
                    {
                        layerId = lt[CheckLayer];
                        RemoveOverlay(tr, db, overlay);   // 清残留（layerId 已知，直接按图层扫）
                    }
                    else
                    {
                        LayerTableRecord ltr = new LayerTableRecord();
                        ltr.Name = CheckLayer;
                        ltr.Color = Color.FromColorIndex(ColorMethod.ByAci, 1);   // 红
                        ltr.IsPlottable = false;   // 即使意外残留也不参与打印
                        layerId = lt.Add(ltr);
                        tr.AddNewlyCreatedDBObject(ltr, true);
                    }

                    BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                    BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                    int seq = 0;
                    foreach (FrameInfo f in frames)
                    {
                        seq++;
                        double w = f.MaxX - f.MinX, h = f.MaxY - f.MinY;
                        Polyline pl = new Polyline();
                        pl.AddVertexAt(0, new Point2d(f.MinX, f.MinY), 0, 0, 0);
                        pl.AddVertexAt(1, new Point2d(f.MaxX, f.MinY), 0, 0, 0);
                        pl.AddVertexAt(2, new Point2d(f.MaxX, f.MaxY), 0, 0, 0);
                        pl.AddVertexAt(3, new Point2d(f.MinX, f.MaxY), 0, 0, 0);
                        pl.Closed = true;
                        pl.LayerId = layerId;
                        overlay.Add(ms.AppendEntity(pl));
                        tr.AddNewlyCreatedDBObject(pl, true);

                        DBText txt = new DBText();
                        txt.TextString = seq.ToString();
                        double th = Math.Max(w, h) * 0.03;
                        txt.Height = th;
                        txt.Position = new Point3d(f.MinX + th * 0.3, f.MaxY - th * 1.8, 0);
                        txt.LayerId = layerId;
                        overlay.Add(ms.AppendEntity(txt));
                        tr.AddNewlyCreatedDBObject(txt, true);

                        string label = (f.Number ?? "") + (string.IsNullOrEmpty(f.Title) ? "" :
                            ((f.Number ?? "").Length > 0 ? " " : "") + f.Title);
                        ed.WriteMessage(string.Format("  {0}/{1} {2}（{3:0}x{4:0}，1:{5}）\n",
                            seq, frames.Count, label.Length > 0 ? label : "Sheet" + seq.ToString("000"),
                            w, h, f.Scale > 0 ? f.Scale : 0));
                    }
                    tr.Commit();
                }

                // ② 逐框缩放查看：回车=下一框，X=退出；ESC 中断由 finally 兜底清理
                for (int i = 0; i < frames.Count; i++)
                {
                    FrameInfo f = frames[i];
                    ZoomTo(ed, f);
                    string label = (f.Number ?? "") + (string.IsNullOrEmpty(f.Title) ? "" :
                        ((f.Number ?? "").Length > 0 ? " " : "") + f.Title);
                    PromptStringOptions po = new PromptStringOptions(
                        string.Format("\n第 {0}/{1} 框: {2} —— 回车=下一框，X=结束预检: ",
                            i + 1, frames.Count, label.Length > 0 ? label : "Sheet" + (i + 1).ToString("000")));
                    po.AllowSpaces = true;
                    PromptResult pr = ed.GetString(po);
                    if (pr.Status != PromptStatus.OK) break;               // ESC/右键 = 结束
                    if (pr.StringResult != null &&
                        pr.StringResult.Trim().Equals("X", StringComparison.OrdinalIgnoreCase)) break;
                }
            }
            catch (System.Exception ex)
            {
                ed.WriteMessage("\nBPCHECK 异常: " + ex.Message + "\n");
            }
            finally
            {
                // ③ 退出即删（命令正常结束、X 退出或 ESC 中断均清理）
                try
                {
                    using (DocumentLock dl = doc.LockDocument())
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        RemoveOverlay(tr, db, overlay);
                        LayerTable lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                        if (lt.Has(CheckLayer))
                        {
                            LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(lt[CheckLayer], OpenMode.ForWrite);
                            // 无实体再引用该图层时才删（托管 API 无 IsInUse，按模型空间扫描判断）
                            bool inUse = false;
                            BlockTable bt2 = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                            BlockTableRecord ms2 = (BlockTableRecord)tr.GetObject(bt2[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                            foreach (ObjectId id2 in ms2)
                            {
                                Entity e2 = tr.GetObject(id2, OpenMode.ForRead) as Entity;
                                if (e2 != null && e2.LayerId == ltr.Id) { inUse = true; break; }
                            }
                            if (!inUse) ltr.Erase();
                        }
                        tr.Commit();
                    }
                    ed.WriteMessage("BPCHECK: 预检标记已清除\n");
                }
                catch { }
            }
        }

        // 删除预检覆盖实体：优先按收集的 id；id 失效（重开文件等）时按临时图层全扫兜底
        void RemoveOverlay(Transaction tr, Database db, List<ObjectId> overlay)
        {
            int removed = 0;
            foreach (ObjectId id in overlay)
            {
                if (id == ObjectId.Null || !id.IsValid) continue;
                DBObject obj;
                try { obj = tr.GetObject(id, OpenMode.ForWrite); } catch { continue; }
                if (obj != null && !obj.IsErased) { obj.Erase(); removed++; }
            }
            overlay.Clear();
            if (removed == 0)
            {
                // 兜底：清临时图层上的全部实体（上次异常退出残留）
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null) continue;
                    if (string.Equals(ent.Layer, "BPLOT_CHECK", StringComparison.OrdinalIgnoreCase))
                    {
                        ent.UpgradeOpen();
                        ent.Erase();
                    }
                }
            }
        }

        // 视图居中缩放到图框（不改用户视图方向，仅改中心与高宽）
        static void ZoomTo(Editor ed, FrameInfo f)
        {
            try
            {
                using (ViewTableRecord view = ed.GetCurrentView())
                {
                    double w = f.MaxX - f.MinX, h = f.MaxY - f.MinY;
                    view.CenterPoint = new Point2d((f.MinX + f.MaxX) / 2.0, (f.MinY + f.MaxY) / 2.0);
                    view.Height = h * 1.3;
                    view.Width = w * 1.3;
                    ed.SetCurrentView(view);
                }
            }
            catch { }
        }

        // ---------- 试验命令：单张打印预览（复用 BuildPage + 预览引擎，路线可行性验证） ----------
        // 选择图框后回车（或直接回车=自动识别取最大图框），弹出该图框的打印预览窗口。
        // 每一步骤写入 %APPDATA%\BPPlot\preview_test.log，供自动化验证与排障。
        [CommandMethod("BPPREVIEW", CommandFlags.Modal)]
        public void BpPreviewTest()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BPPlot", "preview_test.log");
            Action<string> log = delegate(string s)
            {
                string line = DateTime.Now.ToString("HH:mm:ss.fff ") + s;
                try { File.AppendAllText(logPath, line + "\r\n", Encoding.UTF8); } catch { }
                try { ed.WriteMessage("\n" + s); } catch { }
            };
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath));
                File.WriteAllText(logPath, "");
            }
            catch { }
            log("BPPREVIEW 开始");

            int scale = 100;
            try
            {
                object u1 = AcadApp.GetSystemVariable("USERS1");
                int v;
                if (u1 != null && int.TryParse(u1.ToString(), out v) && v >= 1) scale = v;
            }
            catch { }

            // 图框来源：手选（回车结束）；未选则自动识别取最大者
            List<FrameInfo> frames;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                frames = FrameCollector.Collect(ed, db, tr, false);
                tr.Commit();
            }
            if (frames.Count == 0)
            {
                ed.WriteMessage("\n未手选图框，自动识别...");
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    frames = FrameCollector.Collect(ed, db, tr, true);
                    tr.Commit();
                }
                FrameCollector.DropContained(frames);
            }
            if (frames.Count == 0) { log("未识别到图框，结束"); return; }
            FrameInfo f = frames[0];
            log(string.Format("图框就绪: {0}x{1} 图形单位（共识别 {2} 框）",
                (f.MaxX - f.MinX).ToString("0"), (f.MaxY - f.MinY).ToString("0"), frames.Count));

            PlotEngine pe = null;
            try
            {
                // 与 BPLOT 相同的参数构建（纸张表/CTB/BuildPage）
                PlotSettingsValidator val = PlotSettingsValidator.Current;
                List<Media> medias;
                using (PlotSettings probe = new PlotSettings(true))
                {
                    val.SetPlotConfigurationName(probe, FormatProfiles.PdfDevice, null);
                    medias = PageBuilder.ParseMediaList(val.GetCanonicalMediaNameList(probe));
                }
                if (medias.Count == 0) { log("打印设备无可用毫米纸张"); return; }
                string ctb = PageBuilder.FindCtb(val);

                PlotInfo pi;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    ObjectId layId = LayoutManager.Current.GetLayoutId("Model");
                    Layout lay = (Layout)tr.GetObject(layId, OpenMode.ForRead);
                    string mediaUsed; double paperW, paperH, trueW, trueH; int rotUsed;
                    pi = PageBuilder.Build(val, lay, f, scale, medias, doc, ctb, 0,
                        FormatProfiles.PdfDevice, false, 0, 0, 0, 0,
                        out mediaUsed, out paperW, out paperH, out trueW, out trueH, out rotUsed);
                    tr.Commit();
                    log(string.Format("BuildPage OK: 纸张={0} 旋转={1}° 比例=1:{2} 图幅={3}x{4}mm 落纸={5}x{6}mm",
                        mediaUsed, rotUsed, scale, trueW.ToString("0.#"), trueH.ToString("0.#"),
                        paperW.ToString("0.#"), paperH.ToString("0.#")));
                }

                log("CreatePreviewEngine((int)PreviewEngineFlags.Plot)...");
                pe = PlotFactory.CreatePreviewEngine((int)PreviewEngineFlags.Plot);
                log("预览引擎创建成功");

                pe.BeginPlot(null, null);
                pe.BeginDocument(pi, Path.GetFileName(doc.Name), null, 1, false, null);
                pe.BeginPage(new PlotPageInfo(), pi, true, null);
                pe.BeginGenerateGraphics(null);
                pe.EndGenerateGraphics(null);
                pe.EndPage(null);
                log("页面渲染完成（预览窗口应已弹出，关闭后继续）");
                pe.EndDocument(null);
                pe.EndPlot(null);
                log("== 预览流程全部成功 ==");
            }
            catch (System.Exception ex)
            {
                log("预览失败 @ " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // ---------- 交互式批量出图并合成单 PDF ----------
        [CommandMethod("BPLOTMERGE", CommandFlags.Modal)]
        public void BpMerge()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;

            int scale;
            string outDir;
            if (!PromptScaleDir(ed, out scale, out outDir)) return;

            Database db = doc.Database;
            List<FrameInfo> frames;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                frames = FrameCollector.Collect(ed, db, tr, false);
                tr.Commit();
            }
            if (frames.Count == 0) { ed.WriteMessage("BPLOTMERGE: 未选择图框\n"); return; }
            PlotJob job = new PlotJob();
            job.Frames = frames;
            job.GlobalScale = scale;
            job.OutDir = outDir;
            job.Mono = ReadMono();
            job.Margin = ReadMargin();
            job.Merge = true;
            PlotRunner.Plot(doc, job);
        }

        bool PromptScaleDir(Editor ed, out int scale, out string outDir)
        {
            scale = 100; outDir = "";
            PromptIntegerOptions po = new PromptIntegerOptions("\n输入打印比例分母 (1:n 的 n): ");
            po.DefaultValue = 100;
            po.UseDefaultValue = true;
            po.LowerLimit = 1;
            po.UpperLimit = 100000;
            PromptIntegerResult pir = ed.GetInteger(po);
            if (pir.Status != PromptStatus.OK) return false;
            scale = pir.Value;

            PromptStringOptions so = new PromptStringOptions("\n输出目录 (直接回车 = DWG所在目录\\PDF_OUT): ");
            PromptResult sr = ed.GetString(so);
            if (sr.Status != PromptStatus.OK) return false;
            outDir = sr.StringResult == null ? "" : sr.StringResult.Trim();
            return true;
        }

        bool ReadMono()
        {
            try
            {
                object u3 = AcadApp.GetSystemVariable("USERS3");
                if (u3 != null && u3.ToString().Trim() == "0") return false;
            }
            catch { }
            return true;
        }

        // ---------- 布局批量出图：逐布局用其自身页面设置出 PDF ----------
        [CommandMethod("BPL", CommandFlags.Modal)]
        public void BpLayouts()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            string outDir = "";
            try { object u2 = AcadApp.GetSystemVariable("USERS2"); if (u2 != null) outDir = u2.ToString().Trim(); } catch { }
            if (outDir.Length == 0) outDir = PlotRunner.DefaultOutDir(db, "PDF_OUT");
            Directory.CreateDirectory(outDir);

            object oldBg = null;
            try { oldBg = AcadApp.GetSystemVariable("BACKGROUNDPLOT"); AcadApp.SetSystemVariable("BACKGROUNDPLOT", 0); } catch { }

            int ok = 0, fail = 0;
            PlotEngine pe = null;
            try
            {
                pe = PlotFactory.CreatePublishEngine();
                pe.BeginPlot(null, null);
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    DBDictionary layDict = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                    foreach (DBDictionaryEntry de in layDict)
                    {
                        Layout lay = (Layout)tr.GetObject(de.Value, OpenMode.ForRead);
                        if (lay.ModelType) continue;   // 模型空间走 BPLOT
                        try
                        {
                            PlotInfo pi = new PlotInfo();
                            pi.Layout = lay.ObjectId;
                            PlotInfoValidator piv = new PlotInfoValidator();
                            piv.MediaMatchingPolicy = MatchingPolicy.MatchEnabled;
                            piv.Validate(pi);
                            string file = Path.Combine(outDir, FrameTemplate.Sanitize(lay.LayoutName) + ".pdf");
                            pe.BeginDocument(pi, Path.GetFileName(doc.Name), null, 1, true, file);
                            PlotRunner.EmitPage(pe, pi, true);
                            pe.EndDocument(null);
                            ok++;
                            ed.WriteMessage("  [OK] " + lay.LayoutName + " -> " + Path.GetFileName(file) + "\n");
                        }
                        catch (System.Exception ex)
                        {
                            fail++;
                            ed.WriteMessage("  [FAIL] " + lay.LayoutName + ": " + ex.Message + "\n");
                        }
                    }
                    tr.Commit();
                }
            }
            catch (System.Exception ex) { ed.WriteMessage("BPL 致命错误: " + ex.Message + "\n"); }
            finally { if (pe != null) { try { pe.EndPlot(null); } catch { } } }
            ed.WriteMessage(string.Format("BPL_SUMMARY OK={0} FAIL={1}\n", ok, fail));
            if (oldBg != null) { try { AcadApp.SetSystemVariable("BACKGROUNDPLOT", oldBg); } catch { } }
        }

        // ---------- 按图框拆分 DWG（WBLOCK，每框一个文件） ----------
        [CommandMethod("BPSPLIT", CommandFlags.Modal)]
        public void BpSplit()
        {
            Document doc = AcadApp.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            string outDir = "";
            try { object u2 = AcadApp.GetSystemVariable("USERS2"); if (u2 != null) outDir = u2.ToString().Trim(); } catch { }
            if (outDir.Length == 0) outDir = PlotRunner.DefaultOutDir(db, "DWG_SPLIT");
            Directory.CreateDirectory(outDir);

            List<FrameInfo> frames;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                frames = FrameCollector.Collect(ed, db, tr, false);   // 手选（任意实体）
                tr.Commit();
            }
            if (frames.Count == 0) { ed.WriteMessage("BPSPLIT: 未选择图框\n"); return; }
            int before = frames.Count;
            FrameCollector.DropContained(frames);
            if (frames.Count < before)
                ed.WriteMessage("BPSPLIT: 剔除包含/重复图框 " + (before - frames.Count) + " 个，实际 " + frames.Count + " 个\n");

            HashSet<string> usedNames = new HashSet<string>();
            int seq = 0, ok = 0, fail = 0;
            using (DocumentLock dl = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead);
                // 外接框一次性缓存，避免逐框全量扫描实体并重算 GeometricExtents（O(F×N) → O(N + F×命中)）
                List<EntBox> boxes = FrameCollector.BuildEntityBoxes(tr, ms);
                foreach (FrameInfo f in frames)
                {
                    seq++;
                    string fname = FrameTemplate.ApplyTemplate(f, f.Scale > 0 ? f.Scale : 100, seq);
                    string baseName = FrameTemplate.Sanitize(fname);
                    string uniq = baseName;
                    int k = 2;
                    while (!usedNames.Add(uniq.ToUpperInvariant()))
                        uniq = baseName + "_" + (k++);
                    try
                    {
                        ObjectIdCollection ids = new ObjectIdCollection();
                        foreach (EntBox b in boxes)
                        {
                            if (b.MinX <= f.MaxX && b.MaxX >= f.MinX &&
                                b.MinY <= f.MaxY && b.MaxY >= f.MinY)
                                ids.Add(b.Id);
                        }
                        if (ids.Count == 0) { fail++; ed.WriteMessage("  [FAIL] " + uniq + ": 无实体\n"); continue; }
                        Database newDb = db.Wblock(ids, new Point3d(f.MinX, f.MinY, 0));
                        string file = Path.Combine(outDir, uniq + ".dwg");
                        newDb.SaveAs(file, DwgVersion.Current);
                        newDb.Dispose();
                        ok++;
                        ed.WriteMessage("  [OK] " + uniq + ".dwg (" + ids.Count + " 实体)\n");
                    }
                    catch (System.Exception ex)
                    {
                        fail++;
                        ed.WriteMessage("  [FAIL] " + uniq + ": " + ex.Message + "\n");
                    }
                }
                tr.Commit();
            }
            ed.WriteMessage(string.Format("BPSPLIT_SUMMARY OK={0} FAIL={1}\n", ok, fail));
        }

        // ---------- 主流程（accoreconsole 加载即出图 / BPLOTAUTO） ----------
        public void Run(Document doc, bool autoMode, int scale, string outDir)
        {
            Editor ed = doc.Editor;
            Database db = doc.Database;

            // 默认目录走 DefaultOutDir：未保存图纸（无路径）回退"我的文档"，
            // 直接 Path.GetDirectoryName 会得到 null 再 Combine 抛异常
            if (outDir == null || outDir.Trim().Length == 0)
                outDir = PlotRunner.DefaultOutDir(db, "PDF_OUT");

            List<FrameInfo> frames;
            using (Transaction tr = db.TransactionManager.StartTransaction())

            {
                frames = FrameCollector.Collect(ed, db, tr, autoMode);
                tr.Commit();
            }

            if (frames.Count == 0)
            {
                ed.WriteMessage("\nBPLOT: 未找到图框（图块名需含 图框/TK/FRAME 或为已学习块名，或多段线为闭合矩形）。\n");
                ed.WriteMessage("BPLOT_SUMMARY OK=0 FAIL=0\n");
                return;
            }

            // 黑白打印默认开（USERS3=0 可关）；留白 USERS4（正=放大纸张保比例，负=固定纸张调比例）
            bool mono = true;
            try
            {
                object u3 = AcadApp.GetSystemVariable("USERS3");
                if (u3 != null && u3.ToString().Trim() == "0") mono = false;
            }
            catch { }

            PlotJob job = new PlotJob();
            job.Frames = frames;
            job.GlobalScale = scale;
            job.OutDir = outDir;
            job.Mono = mono;
            job.Margin = ReadMargin();
            job.Merge = ReadMerge();
            job.Format = ReadFormat();
            PlotRunner.Plot(doc, job);
        }

        // 是否像文件系统路径（含盘符或分隔符）。USERS1-5 是通用变量，GUI 下可能被
        // 其他插件拿来存任意文本；只认"像路径"的值，避免拿一段文字去建输出目录
        static bool LooksLikePath(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return s.IndexOf(':') >= 0 || s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0;
        }

        double ReadMargin()
        {
            try
            {
                object u4 = AcadApp.GetSystemVariable("USERS4");
                if (u4 != null)
                {
                    double m;
                    if (double.TryParse(u4.ToString().Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out m))
                        return m;
                }
            }
            catch { }
            return 0;
        }

        bool ReadMerge()
        {
            // USERS6 不存在（AutoCAD 只有 USERS1-5），合并开关走环境变量
            return Environment.GetEnvironmentVariable("BPPLOT_MERGE") == "1";
        }

        // 输出格式（M3 格式矩阵）：USERS5 = pdf/dwf/jpg/png/plt/eps（大小写不敏感，缺省 pdf）
        OutputFormat ReadFormat()
        {
            try
            {
                object u5 = AcadApp.GetSystemVariable("USERS5");
                if (u5 != null)
                {
                    OutputFormat f;
                    if (FormatProfiles.TryParse(u5.ToString(), out f)) return f;
                }
            }
            catch { }
            return OutputFormat.Pdf;
        }
    }
}
