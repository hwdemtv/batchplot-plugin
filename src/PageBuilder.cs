// PageBuilder.cs — M3 单页打印设置构建（M0 拆分自 BPPlot.cs）
// 选纸（PickMedia）+ 窗口/比例/旋转/样式（BuildPage）+ 设备纸张表解析。
// 设备名由调用方按格式档案传入（v0.7 固定 DWG To PDF.pc3，P2 起支持格式矩阵）。
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;

namespace BpPlot
{
    public static class PageBuilder
    {
        public const double FitTol = 0.6;        // mm，纸张与图框尺寸的匹配容差

        // ---------- 选纸（静态，对话框预览共用） ----------
        // 能容纳的最小毫米纸张（含旋转判断），精确匹配时优待 full_bleed（无边距）
        // exact=false 时取最大纸张布满；clipRisk=纸张比图框略小需布满防裁切
        public static Media PickMedia(List<Media> medias, double nw, double nh, out int rot, out bool exact, out bool clipRisk)
        {
            Media best = null;
            int bestRot = 0;
            double bestArea = double.MaxValue;
            double tol = FitTol;
            foreach (Media m in medias)
            {
                if (m.W >= nw - tol && m.H >= nh - tol && m.W * m.H <= bestArea + 0.01)
                {
                    bool better = m.W * m.H < bestArea - 0.01 ||
                        (best == null || (!best.CanonicalName.Contains("full_bleed") && m.CanonicalName.Contains("full_bleed")));
                    if (better) { best = m; bestArea = m.W * m.H; bestRot = 0; }
                }
                if (m.W >= nh - tol && m.H >= nw - tol && m.W * m.H <= bestArea + 0.01)
                {
                    bool better = m.W * m.H < bestArea - 0.01 ||
                        (best == null || (!best.CanonicalName.Contains("full_bleed") && m.CanonicalName.Contains("full_bleed")));
                    if (better) { best = m; bestArea = m.W * m.H; bestRot = 90; }
                }
            }
            rot = bestRot;
            exact = best != null;
            clipRisk = false;
            if (!exact)
            {
                double maxA = 0;
                foreach (Media m in medias)
                    if (m.W * m.H > maxA) { maxA = m.W * m.H; best = m; }
                // 回退布满：按图框横竖选旋转（毫米纸型按竖版命名存储，横向长图幅
                // 旋转 90° 后可容纳的图幅约为不旋转的 1.41 倍；旧版固定 0° 会浪费 29% 纸面）
                rot = nw > nh ? 90 : 0;
            }
            else if (rot == 90
                ? (best.H < nw - 0.01 || best.W < nh - 0.01)
                : (best.W < nw - 0.01 || best.H < nh - 0.01))
            {
                exact = false;
                clipRisk = true;
            }
            return best;
        }

        // ---------- 单页设置构建（选纸+窗口+比例+校验；不含引擎提交） ----------
        // rasterMedia：光栅设备（像素纸型）——纸型单位必须用 Pixels 且走布满
        //（像素纸型下 SetPlotPaperUnits(Millimeters) 会 eInvalidInput，实测）
        // insetL/R/T/B：打印范围四边微调（图形单位，已由调用方按 inset(mm)×scale 折算；正值=向内剔除）
        public static PlotInfo Build(PlotSettingsValidator val,
            Layout lay, FrameInfo f, int scale, List<Media> medias, Document doc, string ctb, double margin,
            string device, bool rasterMedia,
            double insetL, double insetR, double insetT, double insetB,
            out string mediaUsed, out double paperW, out double paperH, out double trueW, out double trueH,
            out int rotUsed)
        {
            string step = "start";
            mediaUsed = "";
            paperW = paperH = trueW = trueH = 0;
            rotUsed = 0;
            try
            {
                double nw = (f.MaxX - f.MinX) / scale;
                double nh = (f.MaxY - f.MinY) / scale;
                double wMinX = f.MinX, wMinY = f.MinY, wMaxX = f.MaxX, wMaxY = f.MaxY;
                // inset：四边向内收缩（M5 打印范围微调，剔除图框角落不需打印的部分）
                if (insetL != 0 || insetR != 0 || insetT != 0 || insetB != 0)
                {
                    wMinX += insetL; wMinY += insetB;
                    wMaxX -= insetR; wMaxY -= insetT;
                    if (wMaxX <= wMinX || wMaxY <= wMinY)
                        throw new System.Exception("inset 过大：打印范围为空（左" + (insetL / scale)
                            + " 右" + (insetR / scale) + " 上" + (insetT / scale) + " 下" + (insetB / scale) + " mm）");
                    nw = (wMaxX - wMinX) / scale;
                    nh = (wMaxY - wMinY) / scale;
                }
                if (margin < 0)
                {
                    // 负留白：图面向外扩，比例微调（纸张按扩后尺寸选）
                    double ring = (-margin) * scale;
                    wMinX -= ring; wMinY -= ring; wMaxX += ring; wMaxY += ring;
                    nw = (wMaxX - wMinX) / scale;
                    nh = (wMaxY - wMinY) / scale;
                }
                else if (margin > 0)
                {
                    // 正留白：放大纸张保持比例
                    nw += 2 * margin;
                    nh += 2 * margin;
                }

                int rot;
                bool exact, clipRisk;
                Media best = PickMedia(medias, nw, nh, out rot, out exact, out clipRisk);
                if (clipRisk)
                    doc.Editor.WriteMessage("  [note] 图框略大于所选纸张(" + best.CanonicalName + ")，改按布满防裁切\n");
                else if (!exact)
                    doc.Editor.WriteMessage("  [note] 图框超出最大纸张(" + best.CanonicalName + ")，按布满缩小输出\n");
                if (margin < 0) exact = false;   // 负留白语义=固定纸张调比例
                if (rasterMedia) exact = false;  // 光栅：像素纸无精确 1:n 物理比例语义，统一布满

                paperW = best.W; paperH = best.H; trueW = nw; trueH = nh;
                rotUsed = rot;

                // detached 覆盖设置（官方窗口打印范式），Validate 的匹配不会覆盖显式媒体
                step = "new PlotSettings";
                PlotSettings po = new PlotSettings(lay.ModelType);
                step = "SetPlotConfigurationName";
                val.SetPlotConfigurationName(po, device, null);
                step = "SetCanonicalMediaName(" + best.CanonicalName + ")";
                val.SetCanonicalMediaName(po, best.CanonicalName);
                step = "SetPlotWindowArea";
                val.SetPlotWindowArea(po, new Extents2d(wMinX, wMinY, wMaxX, wMaxY));
                step = "SetPlotType";
                val.SetPlotType(po, Autodesk.AutoCAD.DatabaseServices.PlotType.Window);
                step = "SetPlotOrigin";
                val.SetPlotOrigin(po, new Point2d(0, 0));
                step = "SetPlotRotation";
                val.SetPlotRotation(po, rot == 90 ? PlotRotation.Degrees090 : PlotRotation.Degrees000);
                step = "SetPlotCentered";
                val.SetPlotCentered(po, true);
                step = "SetPlotPaperUnits";
                val.SetPlotPaperUnits(po, rasterMedia ? PlotPaperUnit.Pixels : PlotPaperUnit.Millimeters);
                if (exact)
                {
                    StdScaleType sst;
                    if (TryStdScaleType(scale, out sst))
                    {
                        step = "SetUseStandardScale";
                        val.SetUseStandardScale(po, true);
                        step = "SetStdScaleType";
                        val.SetStdScaleType(po, sst);
                        step = "SetStdScale";
                        val.SetStdScale(po, 1.0 / scale);
                    }
                    else
                    {
                        // 非标准比例（1:150/250/500/1000 等）：走自定义比例，
                        // 不再借道 StdScale1To1/1000To1 枚举（原 1000 映射方向相反，靠数值纠正，存在风险）
                        step = "SetCustomPrintScale";
                        val.SetUseStandardScale(po, false);
                        val.SetCustomPrintScale(po, new CustomScale(1.0, scale));   // 1 纸mm : n 图mm
                    }
                }
                else
                {
                    step = "SetUseStandardScale(fit)";
                    val.SetUseStandardScale(po, false);   // 布满纸张
                    step = "SetStdScaleType(fit)";
                    val.SetStdScaleType(po, StdScaleType.ScaleToFit);
                }
                step = "misc-props";
                po.PlotHidden = false;
                po.PlotPlotStyles = true;
                po.PrintLineweights = true;

                if (ctb != null)
                {
                    step = "StyleSheet(" + ctb + ")";
                    val.SetCurrentStyleSheet(po, ctb);
                }

                step = "PlotInfo";
                PlotInfo pi = new PlotInfo();
                pi.Layout = lay.ObjectId;
                pi.OverrideSettings = po;
                step = "Validate";
                PlotInfoValidator piv = new PlotInfoValidator();
                piv.MediaMatchingPolicy = MatchingPolicy.MatchEnabled;
                piv.Validate(pi);
                mediaUsed = best.CanonicalName;
                return pi;
            }
            catch (System.Exception ex)
            {
                throw new System.Exception("[" + step + "] " + ex.Message, ex);
            }
        }

        // 标准比例分母 → StdScaleType 枚举；返回 false = 无标准枚举（1:150/250/500/1000 等，
        // 由 BuildPage 走 SetCustomPrintScale 自定义比例。原 1000 → StdScale1000To1 映射方向相反，已移除）
        public static bool TryStdScaleType(int n, out StdScaleType t)
        {
            switch (n)
            {
                case 1: t = StdScaleType.StdScale1To1; return true;
                case 2: t = StdScaleType.StdScale1To2; return true;
                case 4: t = StdScaleType.StdScale1To4; return true;
                case 5: t = StdScaleType.StdScale1To5; return true;
                case 8: t = StdScaleType.StdScale1To8; return true;
                case 10: t = StdScaleType.StdScale1To10; return true;
                case 16: t = StdScaleType.StdScale1To16; return true;
                case 20: t = StdScaleType.StdScale1To20; return true;
                case 30: t = StdScaleType.StdScale1To30; return true;
                case 40: t = StdScaleType.StdScale1To40; return true;
                case 50: t = StdScaleType.StdScale1To50; return true;
                case 100: t = StdScaleType.StdScale1To100; return true;
                default: t = StdScaleType.StdScale1To1; return false;
            }
        }

        // 黑白样式查找（只查一次）
        public static string FindCtb(PlotSettingsValidator val)
        {
            try
            {
                foreach (string s in val.GetPlotStyleSheetList())
                    if (string.Equals(s, "monochrome.ctb", StringComparison.OrdinalIgnoreCase)) return s;
            }
            catch { }
            return null;
        }

        // ---------- 纸张表 ----------
        static readonly Regex MediaRx = new Regex(@"(\d+(?:\.\d+)?)_x_(\d+(?:\.\d+)?)");

        // 毫米纸型名 → Media（形如 "...(594.00_x_841.00MM)"）。
        // 光栅设备（PublishToWeb JPG/PNG）纸型是像素名 "...(800.00_x_600.00_Pixels)"：
        // 按 96dpi 折算成虚拟 mm 参与"最小可容纸张"选择（只影响相对尺寸/横竖，
        // 不影响输出像素量；光栅不裁切，"任意尺寸纸张"对光栅不成立）。
        public static Media ParseMedia(string name)
        {
            if (name == null) return null;
            string upper = name.ToUpperInvariant();
            Match m = MediaRx.Match(name);
            if (!m.Success) return null;
            double w = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            double h = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (upper.Contains("_PIXELS)"))
            {
                const double DpiVirtual = 96.0;
                w = w / DpiVirtual * 25.4;
                h = h / DpiVirtual * 25.4;
            }
            else if (!upper.EndsWith("MM)"))
            {
                return null;   // 英寸等其它口径纸型不参与（毫米口径保证精确比例语义）
            }
            Media md = new Media();
            md.CanonicalName = name;
            md.W = w;
            md.H = h;
            return md;
        }

        public static List<Media> ParseMediaList(StringCollection names)
        {
            List<Media> list = new List<Media>();
            if (names == null) return list;
            foreach (string n in names)
            {
                Media md = ParseMedia(n);
                if (md != null) list.Add(md);
            }
            return list;
        }
    }
}
