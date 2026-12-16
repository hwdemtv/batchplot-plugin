// PreviewPane.cs — M5 出图预览（P4：PNG 试打缩略图，兜底路线）
// DESIGN 预览首选 CreatePreviewEngine 每框阻塞弹窗（BPPREVIEW 已实测）不适合缩略图列；
// GS 离屏渲染需按版本适配图形内核；本实现走兜底路线——同一 PlotEngine 管线低分辨率
// PNG 试打（布满、彩色、不留白），内存缓存 + 磁盘缓存（%TEMP%\BPPlotPreview）懒加载。
// 仅界面模式有效；无图形环境（accoreconsole）下抛错由调用方吞掉显示占位文字。
using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using Image = System.Drawing.Image;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.PlottingServices;
#if ACAD_NET8
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
#else
using AcadApp = Autodesk.AutoCAD.ApplicationServices.Application;
#endif

namespace BpPlot
{
    public class PreviewPane : Panel
    {
        readonly PictureBox _pic;
        readonly Label _status;
        readonly Document _doc;
        readonly System.Collections.Generic.Dictionary<string, Image> _cache =
            new System.Collections.Generic.Dictionary<string, Image>();

        public PreviewPane(Document doc)
        {
            _doc = doc;
            Dock = DockStyle.Fill;
            BackColor = Color.FromArgb(43, 43, 43);

            _pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            _status = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.Gainsboro,
                Text = "单击行预览出图效果\r\n（彩色、布满，仅供核对；与最终黑白设置无关）"
            };
            Controls.Add(_pic);
            Controls.Add(_status);
        }

        // 行点击入口：先查缓存，未命中即低分辨率试打
        public void Show(FrameInfo f, int scale, string dwgName)
        {
            try
            {
                string key = dwgName + "|" + f.MinX.ToString("0") + "_" + f.MinY.ToString("0")
                    + "_" + f.MaxX.ToString("0") + "_" + f.MaxY.ToString("0") + "|" + scale;
                Image img;
                if (!_cache.TryGetValue(key, out img))
                {
                    img = Render(f);
                    if (img != null) _cache[key] = img;
                }
                if (img == null)
                {
                    _status.Visible = true;
                    _status.Text = "预览生成失败\r\n（仅界面模式可用）";
                    _pic.Image = null;
                    return;
                }
                _status.Visible = false;
                _pic.Image = img;
            }
            catch (System.Exception ex)
            {
                _status.Visible = true;
                _status.Text = "预览失败: " + ex.Message;
                _pic.Image = null;
            }
        }

        // 低分辨率 PNG 试打：复用 BuildPage 同口径参数（窗口/居中/布满），彩色不留白
        Image Render(FrameInfo f)
        {
            string dir = Path.Combine(Path.GetTempPath(), "BPPlotPreview");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "pv_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
            // BACKGROUNDPLOT 默认 1 时引擎异步落盘，PNG 试打可能拿不到文件（与 PlotRunner 同口径置 0，用后恢复）
            object oldBg = null;
            try { oldBg = AcadApp.GetSystemVariable("BACKGROUNDPLOT"); AcadApp.SetSystemVariable("BACKGROUNDPLOT", 0); }
            catch { }
            try
            {
                PlotSettingsValidator val = PlotSettingsValidator.Current;
                List<Media> medias;
                using (PlotSettings probe = new PlotSettings(true))
                {
                    val.SetPlotConfigurationName(probe, FormatProfiles.Get(OutputFormat.Png).Device, null);
                    medias = PageBuilder.ParseMediaList(val.GetCanonicalMediaNameList(probe));
                }
                if (medias.Count == 0) return null;

                PlotEngine pe = PlotFactory.CreatePublishEngine();   // 静默出文件（CreatePreviewEngine 会弹阻塞预览窗）
                try
                {
                    pe.BeginPlot(null, null);
                    using (Transaction tr = _doc.Database.TransactionManager.StartTransaction())
                    {
                        ObjectId layId = LayoutManager.Current.GetLayoutId("Model");
                        Layout lay = (Layout)tr.GetObject(layId, OpenMode.ForRead);
                        string mu; double pw, ph, tw, th; int ru;
                        PlotInfo pi = PageBuilder.Build(val, lay, f, 100, medias, _doc, null, 0,
                            FormatProfiles.Get(OutputFormat.Png).Device, true, 0, 0, 0, 0,
                            out mu, out pw, out ph, out tw, out th, out ru);
                        pe.BeginDocument(pi, Path.GetFileName(_doc.Name), null, 1, true, file);
                        pe.BeginPage(new PlotPageInfo(), pi, true, null);
                        pe.BeginGenerateGraphics(null);
                        pe.EndGenerateGraphics(null);
                        pe.EndPage(null);
                        pe.EndDocument(null);
                        tr.Commit();
                    }
                }
                finally { try { pe.EndPlot(null); } catch { } }

                if (!File.Exists(file)) return null;
                // 复制成独立 Bitmap：GDI+ 的 Image 与底层流生命周期耦合，先复制再关流/删文件最稳
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read))
                using (Image tmp = Image.FromStream(fs))
                    return new Bitmap(tmp);
            }
            finally
            {
                try { if (oldBg != null) AcadApp.SetSystemVariable("BACKGROUNDPLOT", oldBg); } catch { }
                try { if (File.Exists(file)) File.Delete(file); } catch { }
            }
        }
    }
}
