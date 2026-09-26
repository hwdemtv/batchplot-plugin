// PdfCrop.cs — M4 PDF 矢量裁切（M0 拆分自 BPPlot.cs，核心资产：旋转变换标定）
using System;
using System.IO;
using PdfSharp.Pdf;
using PdfSharp.Drawing;

namespace BpPlot
{
    public static class PdfCrop
    {
        // PdfSharp 裁切：把打印页（内容精确比例居中）裁成真实图幅 —— ① 任意尺寸纸张的实现
        // rot：该页打印旋转角（0/90）。设置环境变量 BPPLOT_KEEP_ORIG=1 可保留裁切前的
        // 中间 PDF（*.orig.pdf），用于核对打印引擎在旋转页上的实际页面/内容形态
        public static bool Crop(string file, double trueW, double trueH, double paperW, double paperH, int rot)
        {
            try
            {
                if (Environment.GetEnvironmentVariable("BPPLOT_KEEP_ORIG") == "1")
                {
                    try { File.Copy(file, file + ".orig.pdf", true); } catch { }
                }
                double pt = 72.0 / 25.4;   // mm → point
                PdfDocument doc = new PdfDocument();
                PdfPage page = doc.AddPage();
                page.Width = XUnit.FromMillimeter(trueW);
                page.Height = XUnit.FromMillimeter(trueH);
                XPdfForm form = XPdfForm.FromFile(file);
                XGraphics g = XGraphics.FromPdfPage(page);
                if (rot == 90)
                {
                    // 旋转页（accoreconsole 实测标定）：打印引擎在名义纸（paperW×paperH）上把
                    // 图面按 90° 转置居中放置——图面 X 轴 → 纸面 Y 轴(向下)，图面 Y 轴 → 纸面 X 轴(向右)，
                    // 占位为 trueH(宽) × trueW(高)。此处反转置回正：图面 (u,v) → 页面 (u, trueH−v)，
                    // 即先 RotateTransform(-90) 再平移。文字方向与位置已按实测校验（误差 <1pt）
                    double fx = (paperW - trueH) / 2.0 * pt;   // 占位区左上角（纸面坐标）
                    double fy = (paperH - trueW) / 2.0 * pt;
                    g.TranslateTransform(-fy, trueH * pt + fx);
                    g.RotateTransform(-90);
                    g.DrawImage(form, new XRect(0, 0, paperW * pt, paperH * pt));
                }
                else
                {
                    // 内容在原纸上居中：反向平移半个差值，MediaBox 裁掉余量（矢量无损）
                    double dx = -(paperW - trueW) / 2.0 * pt;
                    double dy = -(paperH - trueH) / 2.0 * pt;
                    g.DrawImage(form, new XRect(dx, dy, paperW * pt, paperH * pt));
                }
                g.Dispose();
                string tmp = file + ".crop.pdf";
                doc.Save(tmp);
                doc.Close();
                File.Delete(file);
                File.Move(tmp, file);
                return true;
            }
            catch { return false; }
        }
    }
}
