// probe_fmt.cs — P2 探针：用与 PlotRunner 相同的引擎路径逐设备出一张图，验证落盘
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using BpPlot;

namespace P0Unit
{
    public class ProbeFmtApp : IExtensionApplication
    {
        public void Initialize()
        {
            string dir = Environment.GetEnvironmentVariable("BPPLOT_UNIT_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
            StringBuilder sb = new StringBuilder();
            Document doc = Application.DocumentManager.MdiActiveDocument;
            Database db = doc.Database;

            try { Application.SetSystemVariable("BACKGROUNDPLOT", 0); } catch { }

            string[] devices = new string[]
            {
                "DWF6 ePlot.pc3",
                "DWFx ePlot (XPS Compatible).pc3",
                "AutoCAD PDF (General Documentation).pc3",
                "PublishToWeb JPG.pc3"
            };
            PlotSettingsValidator val = PlotSettingsValidator.Current;

            foreach (string dev in devices)
            {
                string ext = dev.ToLower().Contains("dwf6") ? "dwf6.dwf" :
                    dev.ToLower().Contains("dwfx") ? "dwfx.xps" : ".bin";
                string file = Path.Combine(dir, "probe_" + dev.Split(' ')[0] + ext);
                sb.AppendLine("=== " + dev + " -> " + file);
                try
                {
                    List<Media> medias;
                    using (PlotSettings probe = new PlotSettings(true))
                    {
                        val.SetPlotConfigurationName(probe, dev, null);
                        medias = PageBuilder.ParseMediaList(val.GetCanonicalMediaNameList(probe));
                    }
                    sb.AppendLine("  medias=" + medias.Count + " first=" + (medias.Count > 0 ? medias[0].CanonicalName : "-"));
                    if (medias.Count == 0) { sb.AppendLine("  SKIP no media"); continue; }

                    PlotEngine pe = PlotFactory.CreatePublishEngine();
                    try
                    {
                        pe.BeginPlot(null, null);
                        using (Transaction tr = db.TransactionManager.StartTransaction())
                        {
                            ObjectId layId = ((LayoutManager)LayoutManager.Current).GetLayoutId("Model");
                            Layout lay = (Layout)tr.GetObject(layId, OpenMode.ForRead);
                            PlotInfo pi = new PlotInfo();
                            pi.Layout = lay.ObjectId;
                            PlotSettings po = new PlotSettings(lay.ModelType);
                            val.SetPlotConfigurationName(po, dev, null);
                            val.SetCanonicalMediaName(po, medias[0].CanonicalName);
                            val.SetPlotWindowArea(po, new Autodesk.AutoCAD.DatabaseServices.Extents2d(0, 0, 59400, 84100));
                            val.SetPlotType(po, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                            val.SetPlotOrigin(po, new Autodesk.AutoCAD.Geometry.Point2d(0, 0));
                            val.SetPlotCentered(po, true);
                            val.SetUseStandardScale(po, false);
                            val.SetStdScaleType(po, StdScaleType.ScaleToFit);
                            po.PlotPlotStyles = true;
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
                    finally { try { pe.EndPlot(null); } catch { } }
                    sb.AppendLine("  exists=" + File.Exists(file) + (File.Exists(file) ? " size=" + new FileInfo(file).Length : ""));
                }
                catch (System.Exception ex) { sb.AppendLine("  FAIL " + ex.Message); }
            }
            File.WriteAllText(Path.Combine(dir, "fmt_probe.txt"), sb.ToString(), Encoding.UTF8);
        }

        public void Terminate() { }
    }
}
