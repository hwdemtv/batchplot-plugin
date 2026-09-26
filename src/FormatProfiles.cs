// FormatProfiles.cs — M3 设备-格式矩阵（P2）+ Pc3Factory pc3 变体机制
// 格式 → 打印设备（AutoCAD 自带 pc3）+ 裁切能力 + 扩展名。
// "任意尺寸纸张"承诺仅 PDF/DWF 成立（有 MediaBox 可矢量裁切）；光栅/打印机格式页=纸。
using System;
using System.IO;

namespace BpPlot
{
    public enum OutputFormat
    {
        Pdf,    // DWG To PDF.pc3（默认，裁切到真实图幅）
        Dwf,    // DWF6 ePlot.pc3
        Jpg,    // PublishToWeb JPG.pc3（光栅）
        Png,    // PublishToWeb PNG.pc3（光栅）
        Plt,    // HPGL 系 pc3
        Eps     // Generic PostScript.pc3
    }

    public class FormatProfile
    {
        public OutputFormat Format;
        public string Device;      // 打印设备 pc3 名
        public string Ext;         // 输出扩展名（小写，不含点）
        public bool CanCrop;       // 是否可矢量裁切到真实图幅（有 MediaBox）
        public bool Raster;        // 光栅格式（页=像素纸，无 mm MediaBox）
        public bool StockDevice;   // AutoCAD 出厂自带设备（EPS/PLT 需 ADDAPLOTTER 向导自建）
    }

    public static class FormatProfiles
    {
        public const string PdfDevice = "DWG To PDF.pc3";

        public static FormatProfile Get(OutputFormat f)
        {
            FormatProfile p = new FormatProfile();
            p.Format = f;
            switch (f)
            {
                case OutputFormat.Dwf:
                    p.Device = "DWF6 ePlot.pc3"; p.Ext = "dwf"; p.CanCrop = false; p.Raster = false; p.StockDevice = true; break;
                case OutputFormat.Jpg:
                    p.Device = "PublishToWeb JPG.pc3"; p.Ext = "jpg"; p.CanCrop = false; p.Raster = true; p.StockDevice = true; break;
                case OutputFormat.Png:
                    p.Device = "PublishToWeb PNG.pc3"; p.Ext = "png"; p.CanCrop = false; p.Raster = true; p.StockDevice = true; break;
                case OutputFormat.Plt:
                    p.Device = "HPGL2.pc3"; p.Ext = "plt"; p.CanCrop = false; p.Raster = false; p.StockDevice = false; break;
                case OutputFormat.Eps:
                    p.Device = "Generic PostScript.pc3"; p.Ext = "eps"; p.CanCrop = false; p.Raster = false; p.StockDevice = false; break;
                default:
                    p.Device = PdfDevice; p.Ext = "pdf"; p.CanCrop = true; p.Raster = false; p.StockDevice = true; break;
            }
            return p;
        }

        // 名称解析：USERS5/对话框下拉共用（大小写不敏感；pdf 为缺省）
        public static bool TryParse(string name, out OutputFormat f)
        {
            f = OutputFormat.Pdf;
            if (string.IsNullOrEmpty(name)) return false;
            switch (name.Trim().ToLowerInvariant())
            {
                case "pdf": f = OutputFormat.Pdf; return true;
                case "dwf": f = OutputFormat.Dwf; return true;
                case "jpg":
                case "jpeg": f = OutputFormat.Jpg; return true;
                case "png": f = OutputFormat.Png; return true;
                case "plt": f = OutputFormat.Plt; return true;
                case "eps": f = OutputFormat.Eps; return true;
                default: return false;
            }
        }
    }

    // ---------- Pc3Factory：pc3 变体机制（黑底 JPG / 高分辨率 / 直线合并） ----------
    // 背景：这些是 pc3 自定义属性，PlotSettingsValidator 无托管 API，程序化生成 pc3
    //（OLE 复合文档）风险高（DESIGN 风险表）。落地机制 = "预生成变体库随插件分发"：
    //   1. 用 AutoCAD 的 ADDAPLOTTER/PC3 编辑器手工生成变体（如黑底 JPG.pc3），
    //      按 BPPlot_<格式>_<变体>.pc3 命名放进插件同目录 pc3\ 子目录（或 libs\pc3\）
    //   2. 首次使用时 EnsureVariant 把变体拷进用户 Plotters 目录（写一次，长期可用）
    //   3. 变体缺失时返回 null，调用方回落基础设备并在日志说明（本 v0.8 发布不带变体库）
    public static class Pc3Factory
    {
        // 返回可直接用于 SetPlotConfigurationName 的设备名；null = 无变体（用基础设备）
        public static string EnsureVariant(OutputFormat format, string variantKey)
        {
            try
            {
                FormatProfile p = FormatProfiles.Get(format);
                string name = "BPPlot_" + p.Ext.ToUpperInvariant() + "_" + variantKey + ".pc3";
                string userPlotters = UserPlottersDir();
                if (userPlotters == null) return null;
                string installed = Path.Combine(userPlotters, name);
                if (File.Exists(installed)) return name;   // 已安装

                string dllDir = Path.GetDirectoryName(typeof(Pc3Factory).Assembly.Location);
                string[] sources = new string[]
                {
                    Path.Combine(dllDir, "pc3", name),
                    Path.Combine(dllDir, "libs", "pc3", name)
                };
                foreach (string src in sources)
                {
                    if (File.Exists(src))
                    {
                        Directory.CreateDirectory(userPlotters);
                        File.Copy(src, installed, true);
                        return name;
                    }
                }
            }
            catch { }
            return null;
        }

        // 用户 Plotters 目录（%APPDATA%\Autodesk\AutoCAD <版本>\<R*>\<语言>\Plotters）
        static string UserPlottersDir()
        {
            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Autodesk");
            if (!Directory.Exists(root)) return null;
            foreach (string ver in Directory.GetDirectories(root, "AutoCAD 20*"))
                foreach (string rel in Directory.GetDirectories(ver, "R*"))
                    foreach (string lang in Directory.GetDirectories(rel))
                    {
                        string plotters = Path.Combine(lang, "Plotters");
                        if (Directory.Exists(plotters)) return plotters;
                    }
            return null;
        }
    }
}
