// probe_media.cs — P2 探针：各格式设备的纸型名清单（决定 ParseMedia 扩展口径）
using System;
using System.Collections.Specialized;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using BpPlot;

namespace P0Unit
{
    public class ProbeApp : IExtensionApplication
    {
        public void Initialize()
        {
            string dir = Environment.GetEnvironmentVariable("BPPLOT_UNIT_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
            StringBuilder sb = new StringBuilder();
            string[] devices = new string[]
            {
                "DWG To PDF.pc3",
                "DWF6 ePlot.pc3",
                "DWFx ePlot (XPS compatible).pc3",
                "PublishToWeb JPG.pc3",
                "PublishToWeb PNG.pc3",
                "Generic PostScript.pc3",
                "HPGL2.pc3",
                "Default Windows System Printer.pc3"
            };
            PlotSettingsValidator val = PlotSettingsValidator.Current;
            foreach (string dev in devices)
            {
                sb.AppendLine("=== " + dev + " ===");
                try
                {
                    using (PlotSettings probe = new PlotSettings(true))
                    {
                        val.SetPlotConfigurationName(probe, dev, null);
                        StringCollection names = val.GetCanonicalMediaNameList(probe);
                        int i = 0;
                        foreach (string n in names)
                        {
                            sb.Append("  ").Append(n);
                            Media md = PageBuilder.ParseMedia(n);
                            if (md != null) sb.Append("   [mm " + md.W + "x" + md.H + "]");
                            sb.AppendLine();
                            if (++i > 40) { sb.AppendLine("  ...(截断)"); break; }
                        }
                    }
                }
                catch (System.Exception ex) { sb.AppendLine("  [不可用] " + ex.Message); }
            }
            // 本机 pc3 文件清单（Plotters 目录）
            sb.AppendLine("=== Plotters dirs ===");
            try
            {
                string acadDir = Path.GetDirectoryName(typeof(ProbeApp).Assembly.Location);
                string[] cand = new string[]
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Autodesk\AutoCAD 2023\R24.0\chs\Plotters"),
                    @"D:\Program Files\AutoCAD 2023\AutoCAD 2023\Plotters",
                    @"C:\Program Files\Autodesk\AutoCAD 2023\Plotters"
                };
                foreach (string d in cand)
                    if (Directory.Exists(d))
                        foreach (string f in Directory.GetFiles(d, "*.pc3"))
                            sb.AppendLine("  " + f);
            }
            catch (System.Exception ex) { sb.AppendLine("  " + ex.Message); }

            File.WriteAllText(Path.Combine(dir, "media_probe.txt"), sb.ToString(), Encoding.UTF8);
        }

        public void Terminate() { }
    }
}
