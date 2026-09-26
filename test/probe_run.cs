// probe_run.cs — 复现生产路径：Initialize 里直接调 Cmds.Run（与 accoreconsole 加载即出图一致），验证 DWF/JPG 落盘
using System;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using BpPlot;

namespace P0Unit
{
    public class ProbeRunApp : IExtensionApplication
    {
        public void Initialize()
        {
            string dir = Environment.GetEnvironmentVariable("BPPLOT_UNIT_OUT");
            if (string.IsNullOrEmpty(dir)) dir = Path.GetTempPath();
            StringBuilder sb = new StringBuilder();
            Document doc = Application.DocumentManager.MdiActiveDocument;
            try
            {
                string fmt = Environment.GetEnvironmentVariable("BPPLOT_PROBE_FMT");
                if (string.IsNullOrEmpty(fmt)) fmt = "dwf";
                Application.SetSystemVariable("USERS1", "100");
                Application.SetSystemVariable("USERS5", fmt);
                string outDir = Path.Combine(dir, "probe_out_" + fmt);
                new Cmds().Run(doc, true, 100, outDir);
                sb.AppendLine("=== format=" + fmt + " out=" + outDir);
                foreach (string f in Directory.GetFiles(outDir))
                    sb.AppendLine("  " + Path.GetFileName(f) + "  " + new FileInfo(f).Length + "B");
            }
            catch (System.Exception ex)
            {
                sb.AppendLine("FAIL " + ex.GetType().Name + ": " + ex.Message);
            }
            File.WriteAllText(Path.Combine(dir, "run_probe.txt"), sb.ToString(), Encoding.UTF8);
        }

        public void Terminate() { }
    }
}
