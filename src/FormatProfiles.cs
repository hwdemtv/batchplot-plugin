// FormatProfiles.cs — M3 设备-格式矩阵（P2 起启用；P0 先承载 PDF 档案与设备名）
// 格式 → 打印设备（AutoCAD 自带 pc3）+ 裁切能力 + 扩展名。
// "任意尺寸纸张"承诺仅 PDF/DWF 成立（有 MediaBox 可矢量裁切）；光栅/打印机格式页=纸。
using System;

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
                    p.Device = "DWF6 ePlot.pc3"; p.Ext = "dwf"; p.CanCrop = false; p.Raster = false; break;
                case OutputFormat.Jpg:
                    p.Device = "PublishToWeb JPG.pc3"; p.Ext = "jpg"; p.CanCrop = false; p.Raster = true; break;
                case OutputFormat.Png:
                    p.Device = "PublishToWeb PNG.pc3"; p.Ext = "png"; p.CanCrop = false; p.Raster = true; break;
                case OutputFormat.Plt:
                    p.Device = "HPGL2.pc3"; p.Ext = "plt"; p.CanCrop = false; p.Raster = false; break;
                case OutputFormat.Eps:
                    p.Device = "Generic PostScript.pc3"; p.Ext = "eps"; p.CanCrop = false; p.Raster = false; break;
                default:
                    p.Device = PdfDevice; p.Ext = "pdf"; p.CanCrop = true; p.Raster = false; break;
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
}
