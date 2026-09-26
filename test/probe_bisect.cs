// probe_bisect.cs — 二分定位：BuildPage 的哪个成分让 DWF6 不落盘
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using BpPlot;

namespace P0Unit
{
    public class ProbeBisectApp : IExtensionApplication
    {
        public void Initialize()
        {
            string dir = Environment.GetEnvironmentVariable("BPPLOT_UNIT_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
            StringBuilder sb = new StringBuilder();
            Document doc = Application.DocumentManager.MdiActiveDocument;
            Database db = doc.Database;
            try { Application.SetSystemVariable("BACKGROUNDPLOT", 0); } catch { }

            string dev = "DWF6 ePlot.pc3";
            PlotSettingsValidator val = PlotSettingsValidator.Current;
            List<Media> medias;
            using (PlotSettings probe = new PlotSettings(true))
            {
                val.SetPlotConfigurationName(probe, dev, null);
                medias = PageBuilder.ParseMediaList(val.GetCanonicalMediaNameList(probe));
            }
            Media mA0 = medias[0];
            Media mA1fb = medias.Find(delegate(Media m) { return m.CanonicalName.Contains("full_bleed_A1"); }) ?? mA0;

            // 每次会话只跑一个变体（BPPLOT_BISECT 选v1..v5）——同会话第二个 publish 引擎会 ePlotAlreadyStarted
            string variant = Environment.GetEnvironmentVariable("BPPLOT_BISECT");
            if (string.IsNullOrEmpty(variant)) variant = "v1";
            switch (variant)
            {
                case "v2": Try(sb, "v2_paperunits", doc, db, val, dev, mA0, true, false, false, false); break;
                case "v3": Try(sb, "v3_rotation_misc", doc, db, val, dev, mA0, true, true, false, false); break;
                case "v4": Try(sb, "v4_a1fb_std100", doc, db, val, dev, mA1fb, true, true, true, false); break;
                case "v5": Try(sb, "v5_a1fb_fit", doc, db, val, dev, mA1fb, true, true, false, false); break;
                case "v6": Try(sb, "v6_forwrite", doc, db, val, dev, mA1fb, true, true, false, true); break;
                case "v7":
                {
                    // 直接调生产管线 PlotRunner.Plot（DWF，单框）
                    FrameInfo f = new FrameInfo();
                    f.MinX = 0; f.MinY = 0; f.MaxX = 59400; f.MaxY = 84100;
                    f.FromAuto = true;
                    PlotJob job = new PlotJob();
                    job.Frames = new List<FrameInfo> { f };
                    job.GlobalScale = 100;
                    job.OutDir = dir2();
                    job.Mono = true;
                    job.Format = OutputFormat.Dwf;
                    PlotRunner.Plot(doc, job);
                    sb.AppendLine("v7_plotrunner: exists=" + File.Exists(Path.Combine(dir2(), "Sheet001.dwf")));
                    break;
                }
                case "v9":
                {
                    // v7 + 全新空输出目录（复现 p2 场景：目录由 Run 创建且无既有文件）
                    FrameInfo f = new FrameInfo();
                    f.MinX = 0; f.MinY = 0; f.MaxX = 59400; f.MaxY = 84100;
                    f.FromAuto = true;
                    string od = Path.Combine(dir2(), "fresh_" + DateTime.Now.Ticks % 100000);
                    PlotJob job = new PlotJob();
                    job.Frames = new List<FrameInfo> { f };
                    job.GlobalScale = 100;
                    job.OutDir = od;
                    job.Mono = true;
                    job.Format = OutputFormat.Dwf;
                    PlotRunner.Plot(doc, job);
                    sb.AppendLine("v9_freshdir: exists=" + File.Exists(Path.Combine(od, "Sheet001.dwf"))
                        + " dir=" + od);
                    break;
                }
                case "v13":
                {
                    // P6 BPCOLOR 核心换算：真彩 RGB → 最近 ACI
                    byte r1 = Autodesk.AutoCAD.Colors.EntityColor.LookUpAci(255, 0, 0);
                    byte g1 = Autodesk.AutoCAD.Colors.EntityColor.LookUpAci(0, 255, 0);
                    byte b1 = Autodesk.AutoCAD.Colors.EntityColor.LookUpAci(0, 0, 255);
                    byte w = Autodesk.AutoCAD.Colors.EntityColor.LookUpAci(255, 255, 255);
                    byte k = Autodesk.AutoCAD.Colors.EntityColor.LookUpAci(0, 0, 0);
                    sb.AppendLine("v13_lookupaci: R=" + r1 + "(期望1) G=" + g1 + "(期望3) B=" + b1 + "(期望5) W=" + w + "(期望7) K=" + k + "(期望0)");
                    break;
                }
                case "v12":
                {
                    // P5 inset 数学验证：注入模板 inset(10mm 四边) → Build → 窗口应为 574x821mm
                    TemplateDef t = new TemplateDef();
                    t.Block = "TK-TEST";
                    t.InsetLeft = 10; t.InsetRight = 10; t.InsetTop = 10; t.InsetBottom = 10;
                    BPConfig.Current.Templates.Add(t);
                    FrameInfo f = new FrameInfo();
                    f.MinX = 0; f.MinY = 0; f.MaxX = 59400; f.MaxY = 84100;
                    f.BlockName = "TK-TEST";
                    string mu; double pw, ph, tw, th; int ru;
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        ObjectId layId = LayoutManager.Current.GetLayoutId("Model");
                        Layout lay = (Layout)tr.GetObject(layId, OpenMode.ForRead);
                        PageBuilder.Build(val, lay, f, 100, medias, doc, null, 0,
                            "DWG To PDF.pc3", false, 1000, 1000, 1000, 1000,
                            out mu, out pw, out ph, out tw, out th, out ru);
                        tr.Commit();
                    }
                    sb.AppendLine("v12_inset: trueW=" + tw.ToString("0.#") + " trueH=" + th.ToString("0.#")
                        + "（期望 574x821）");
                    break;
                }
                case "v10":
                {
                    // 复现 p2 场景全路径：会话内画框 → USERS2 正斜杠 → Run() → 检查落盘
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        Polyline pl = new Polyline();
                        pl.AddVertexAt(0, new Point2d(0, 0), 0, 0, 0);
                        pl.AddVertexAt(1, new Point2d(59400, 0), 0, 0, 0);
                        pl.AddVertexAt(2, new Point2d(59400, 84100), 0, 0, 0);
                        pl.AddVertexAt(3, new Point2d(0, 84100), 0, 0, 0);
                        pl.Closed = true;
                        ms.AppendEntity(pl);
                        tr.AddNewlyCreatedDBObject(pl, true);
                        tr.Commit();
                    }
                    Application.SetSystemVariable("USERS5", "dwf");
                    string od = Path.Combine(dir2(), "out_v10");
                    new Cmds().Run(doc, true, 100, od);
                    sb.AppendLine("v10_run_drawn: exists=" + File.Exists(Path.Combine(od, "Sheet001.dwf"))
                        + " dir=" + od);
                    break;
                }
                case "v11":
                {
                    // 完整复刻 p2 场景：画框 → USERS2(正斜杠)/USERS5 → Run()
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord ms = (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
                        Polyline pl = new Polyline();
                        pl.AddVertexAt(0, new Point2d(0, 0), 0, 0, 0);
                        pl.AddVertexAt(1, new Point2d(59400, 0), 0, 0, 0);
                        pl.AddVertexAt(2, new Point2d(59400, 84100), 0, 0, 0);
                        pl.AddVertexAt(3, new Point2d(0, 84100), 0, 0, 0);
                        pl.Closed = true;
                        ms.AppendEntity(pl);
                        tr.AddNewlyCreatedDBObject(pl, true);
                        tr.Commit();
                    }
                    Application.SetSystemVariable("USERS5", "dwf");
                    string od = "C:/Users/hwdem/.zcode/workspace/default/batchplot-plugin/test/out_v11";   // 正斜杠，同脚本
                    new Cmds().Run(doc, true, 100, od);
                    string odBack = Path.GetFullPath(od);
                    sb.AppendLine("v11_users_run: exists=" + File.Exists(Path.Combine(odBack, "Sheet001.dwf")));
                    break;
                }
                case "v8":
                {
                    // Run() 完整路径（与加载即出图一致）：USERS5=dwf + 手动 outDir
                    Application.SetSystemVariable("USERS5", "dwf");
                    string od = Path.Combine(dir2(), "out_run_dwf");
                    new Cmds().Run(doc, true, 100, od);
                    sb.AppendLine("v8_run: exists=" + File.Exists(Path.Combine(od, "Sheet001.dwf")));
                    break;
                }
                default: Try(sb, "v1_baseline", doc, db, val, dev, mA0, false, false, false, false); break;
            }

            File.WriteAllText(Path.Combine(dir, "bisect_probe.txt"), sb.ToString(), Encoding.UTF8);
        }

        void Try(StringBuilder sb, string tag, Document doc, Database db, PlotSettingsValidator val,
            string dev, Media media, bool paperUnits, bool rotMisc, bool stdScale, bool forWrite)
        {
            string file = Path.Combine(dir2(), tag + ".dwf");
            try
            {
                PlotEngine pe = PlotFactory.CreatePublishEngine();
                try
                {
                    pe.BeginPlot(null, null);
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        ObjectId layId = LayoutManager.Current.GetLayoutId("Model");
                        Layout lay = (Layout)tr.GetObject(layId, forWrite ? OpenMode.ForWrite : OpenMode.ForRead);
                        PlotInfo pi = new PlotInfo();
                        pi.Layout = lay.ObjectId;
                        PlotSettings po = new PlotSettings(lay.ModelType);
                        val.SetPlotConfigurationName(po, dev, null);
                        val.SetCanonicalMediaName(po, media.CanonicalName);
                        val.SetPlotWindowArea(po, new Extents2d(0, 0, 59400, 84100));
                        val.SetPlotType(po, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                        val.SetPlotOrigin(po, new Point2d(0, 0));
                        val.SetPlotCentered(po, true);
                        if (paperUnits) val.SetPlotPaperUnits(po, PlotPaperUnit.Millimeters);
                        if (rotMisc)
                        {
                            val.SetPlotRotation(po, PlotRotation.Degrees000);
                            po.PlotHidden = false;
                            po.PlotPlotStyles = true;
                            po.PrintLineweights = true;
                        }
                        if (stdScale)
                        {
                            val.SetUseStandardScale(po, true);
                            val.SetStdScaleType(po, StdScaleType.StdScale1To100);
                            val.SetStdScale(po, 1.0 / 100);
                        }
                        else
                        {
                            val.SetUseStandardScale(po, false);
                            val.SetStdScaleType(po, StdScaleType.ScaleToFit);
                        }
                        val.SetCurrentStyleSheet(po, "monochrome.ctb");
                        pi.OverrideSettings = po;
                        PlotInfoValidator piv = new PlotInfoValidator();
                        piv.MediaMatchingPolicy = MatchingPolicy.MatchEnabled;
                        piv.Validate(pi);
                        pe.BeginDocument(pi, Path.GetFileName(doc.Name), null, 1, true, file);
                        pe.BeginPage(new PlotPageInfo(), pi, true, null);
                        pe.BeginGenerateGraphics(null);
                        pe.EndGenerateGraphics(null);
                        pe.EndPage(null);
                        pe.EndDocument(null);
                        tr.Commit();
                    }
                }
                finally { try { pe.EndPlot(null); } catch (System.Exception ex) { sb.AppendLine("  EndPlot FAIL " + ex.Message); } }
                sb.AppendLine(tag + ": media=" + media.CanonicalName + " exists=" + File.Exists(file)
                    + (File.Exists(file) ? " size=" + new FileInfo(file).Length : ""));
            }
            catch (System.Exception ex) { sb.AppendLine(tag + ": FAIL " + ex.Message); }
        }

        string _dir;
        string dir2()
        {
            if (_dir == null)
            {
                _dir = Environment.GetEnvironmentVariable("BPPLOT_UNIT_OUT");
                if (string.IsNullOrEmpty(_dir)) _dir = Path.GetTempPath();
            }
            return _dir;
        }

        public void Terminate() { }
    }
}
