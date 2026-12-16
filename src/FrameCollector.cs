// FrameCollector.cs — M1 图框识别与收集（M0 拆分自 BPPlot.cs）
// 模型空间图框收集（图块/闭合多段线）、去重/包含剔除、空窗判定、属性标签读取。
// 属性标签解析走 BPConfig（块模板优先，缺省回退扁平键）。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace BpPlot
{
    public static class FrameCollector
    {
        // ---------- 图框收集 ----------
        // autoMode：true=SelectAll 过滤（图块名白名单/近似矩形多段线）；false=手选任意实体取外接框
        public static List<FrameInfo> Collect(Editor ed, Database db, Transaction tr, bool autoMode)
        {
            BPConfig cfg = BPConfig.Current;
            List<FrameInfo> frames = new List<FrameInfo>();
            // 只认模型空间实体：SelectAll/GetSelection 会跨布局拿到图纸空间实体，
            // 其外接框是纸面坐标，当成模型窗口打印会产出错位/空白页
            BlockTable bt0 = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            ObjectId msId = bt0[BlockTableRecord.ModelSpace];

            PromptSelectionResult res;
            if (autoMode)
            {
                SelectionFilter filter = new SelectionFilter(new TypedValue[] {
                    new TypedValue((int)DxfCode.Start, "INSERT,LWPOLYLINE")
                });
                res = ed.SelectAll(filter);
            }
            else
            {
                res = ed.GetSelection();   // 手选：任意实体，取其外接框为图幅
            }
            if (res.Status != PromptStatus.OK) return frames;

            foreach (SelectedObject so in res.Value)
            {
                if (so == null) continue;
                Entity ent = tr.GetObject(so.ObjectId, OpenMode.ForRead) as Entity;
                if (ent == null) continue;
                if (ent.OwnerId != msId) continue;   // 跳过图纸空间实体

                string fnum = null, ftitle = null, frev = null, fdate = null;
                int frameScale = 0;
                BlockReference br = ent as BlockReference;
                if (br != null)
                {
                    string bn = EffectiveName(tr, br);
                    if (autoMode && !IsFrameName(bn) && !ListContainsI(cfg.FrameBlocks, bn)) continue;
                    fnum = AttrByTags(tr, br, cfg.TagsFor(bn, "number"));
                    if (fnum == null)
                        fnum = AttrFind(tr, br, delegate(string tag)
                        {
                            return IsNumberTag(tag, tag.ToUpperInvariant());
                        });
                    ftitle = AttrByTags(tr, br, cfg.TagsFor(bn, "name"));
                    if (ftitle == null)
                        ftitle = AttrFind(tr, br, delegate(string tag)
                        {
                            return IsNameTag(tag, tag.ToUpperInvariant());
                        });
                    string sval = AttrByTags(tr, br, cfg.TagsFor(bn, "scale"));
                    if (sval == null)
                        sval = AttrFind(tr, br, delegate(string tag)
                        {
                            string u = tag.ToUpperInvariant();
                            return tag.Contains("比例") || u.Contains("SCALE");
                        });
                    frameScale = ParseScaleText(sval);
                    frev = AttrByTags(tr, br, cfg.TagsFor(bn, "rev"));
                    fdate = AttrByTags(tr, br, cfg.TagsFor(bn, "date"));
                }
                else
                {
                    Polyline pl = ent as Polyline;
                    if (pl != null)
                    {
                        if (!pl.Closed || pl.NumberOfVertices < 4) continue;
                        if (autoMode)
                        {
                            // 自动模式要求近似矩形（面积/外接框面积>0.95），排除圆和弧形轮廓
                            Extents3d tx = pl.GeometricExtents;
                            double bb = (tx.MaxPoint.X - tx.MinPoint.X) * (tx.MaxPoint.Y - tx.MinPoint.Y);
                            if (bb <= 0 || pl.Area / bb < 0.95) continue;
                            // 最短边阈值：过滤小房间/设备矩形等伪图框
                            double shortSide = Math.Min(tx.MaxPoint.X - tx.MinPoint.X, tx.MaxPoint.Y - tx.MinPoint.Y);
                            if (cfg.MinPolylineSide > 0 && shortSide < cfg.MinPolylineSide) continue;
                        }
                    }
                    else if (autoMode)
                    {
                        continue;   // 自动模式只认图块和多段线
                    }
                }

                Extents3d ex;
                try { ex = ent.GeometricExtents; }
                catch { continue; }   // 无外接框的实体（构造线等）
                if (ex.MaxPoint.X - ex.MinPoint.X <= 0 || ex.MaxPoint.Y - ex.MinPoint.Y <= 0) continue;

                FrameInfo fi = new FrameInfo();
                fi.MinX = ex.MinPoint.X; fi.MinY = ex.MinPoint.Y;
                fi.MaxX = ex.MaxPoint.X; fi.MaxY = ex.MaxPoint.Y;
                fi.Number = fnum;
                fi.Title = ftitle;
                fi.Rev = frev;
                fi.Date = fdate;
                fi.Scale = frameScale;
                fi.BlockName = br != null ? EffectiveName(tr, br) : null;
                fi.SortPriority = br != null ? cfg.SortPriorityFor(fi.BlockName) : 0;
                fi.SourceId = ent.Id;
                fi.FromAuto = autoMode;
                frames.Add(fi);
            }
            return frames;
        }

        // ---------- 去重/包含剔除（大框保留，被完全包含的小框剔除） ----------
        public static void DropContained(List<FrameInfo> frames)
        {
            frames.Sort(delegate(FrameInfo a, FrameInfo b) { return b.AreaX.CompareTo(a.AreaX); });
            List<FrameInfo> kept = new List<FrameInfo>();
            foreach (FrameInfo f in frames)
            {
                double eps = Math.Max(f.MaxX - f.MinX, f.MaxY - f.MinY) * 1e-4;
                bool inside = false;
                foreach (FrameInfo k in kept)
                {
                    if (f.MinX >= k.MinX - eps && f.MaxX <= k.MaxX + eps &&
                        f.MinY >= k.MinY - eps && f.MaxY <= k.MaxY + eps)
                    { inside = true; break; }
                }
                if (!inside) kept.Add(f);
            }
            frames.Clear();
            frames.AddRange(kept);
        }

        public static string EffectiveName(Transaction tr, BlockReference br)
        {
            // 动态块取原始块名（匿名 *U 名称不含关键字，会漏识别）
            ObjectId id = br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord;
            BlockTableRecord btr = tr.GetObject(id, OpenMode.ForRead) as BlockTableRecord;
            return btr == null ? "" : btr.Name;
        }

        // "TK" 需左侧为词边界（TK_A1/TK841 命中；STACK/OUTKIT 等子串不再误伤）
        static readonly Regex TkRx = new Regex(@"(?:^|[^A-Za-z])TK", RegexOptions.IgnoreCase);

        public static bool IsFrameName(string name)
        {
            if (name == null || name.Length == 0) return false;
            string u = name.ToUpperInvariant();
            return name.Contains("图框") || TkRx.IsMatch(name)
                || u.Contains("FRAME") || u.Contains("TITLEBLOCK") || name.Contains("标题栏");
        }

        // 图号/图名标签判定（CollectFrames 兜底扫描与 BPTEACH 分类共用）
        // 图号排除 TITLE/NAME（DRAWINGTITLE 不再被误归为图号）；"NO" 仅匹配词尾（NOTES 不再误归，DWGNO/SHEETNO 仍命中）；
        // 图号排除版次/日期/比例类（REVNO/REV_NO/DWG_DATE/SCALENO 不再误归为图号）
        public static bool IsNumberTag(string tag, string u)
        {
            if (tag.Contains("图号")) return true;
            if (u.Contains("TITLE") || u.Contains("NAME") || tag.Contains("图名")) return false;
            if (u.Contains("REV") || u.Contains("VERSION") || u.Contains("DATE") || u.Contains("SCALE")) return false;
            return u.Contains("DWG") || u.EndsWith("NO", StringComparison.Ordinal);
        }

        // 图名排除计数/序号类（SHEET_NO/SHEETS/SHEET_COUNT 不再被当成图名）
        public static bool IsNameTag(string tag, string u)
        {
            if (tag.Contains("图名")) return true;
            if (u.EndsWith("NO", StringComparison.Ordinal) || u.EndsWith("NOS", StringComparison.Ordinal)
                || u.EndsWith("NUM", StringComparison.Ordinal) || u.EndsWith("NUMBER", StringComparison.Ordinal)
                || u.EndsWith("COUNT", StringComparison.Ordinal) || u.EndsWith("TOTAL", StringComparison.Ordinal)
                || u == "SHEETS")   // 复数 = 张数计数，不是图名
                return false;
            return u.Contains("SHEET") || u.Contains("TITLE");
        }

        // 从图框属性取值：按配置标签精确匹配（大小写不敏感）
        public static string AttrByTags(Transaction tr, BlockReference br, List<string> tags)
        {
            if (tags == null) return null;
            foreach (string want in tags)
            {
                foreach (ObjectId id in br.AttributeCollection)
                {
                    AttributeReference ar = tr.GetObject(id, OpenMode.ForRead) as AttributeReference;
                    if (ar == null) continue;
                    if (string.Equals(ar.Tag, want, StringComparison.OrdinalIgnoreCase))
                    {
                        string v = ar.TextString == null ? "" : ar.TextString.Trim();
                        if (v.Length > 0) return v;
                    }
                }
            }
            return null;
        }

        // 按谓词扫描属性标签，取第一个非空值
        public static string AttrFind(Transaction tr, BlockReference br, Predicate<string> match)
        {
            foreach (ObjectId id in br.AttributeCollection)
            {
                AttributeReference ar = tr.GetObject(id, OpenMode.ForRead) as AttributeReference;
                if (ar == null || ar.Tag == null) continue;
                if (!match(ar.Tag)) continue;
                string v = ar.TextString == null ? "" : ar.TextString.Trim();
                if (v.Length > 0) return v;
            }
            return null;
        }

        // 解析比例分母：接受 1:100 / 1：100 / 1/100 / 100；无效返回 0（用全局）
        static readonly Regex ScaleRx = new Regex(@"^1\s*[:：/]\s*(\d+)$");

        public static int ParseScaleText(string v)
        {
            if (v == null) return 0;
            v = v.Trim();
            if (v.Length == 0) return 0;
            Match m = ScaleRx.Match(v);
            int n;
            if (m.Success)
            {
                // TryParse：属性值异常（如超长数字）不再抛 OverflowException 中断整批
                if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                    && n >= 1 && n <= 100000) return n;
            }
            else if (int.TryParse(v, out n) && n >= 1 && n <= 100000) return n;
            return 0;
        }

        public static bool ListContainsI(List<string> list, string s)
        {
            if (list == null) return false;
            foreach (string t in list)
                if (string.Equals(t, s, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool TagMatch(List<string> tags, string tag)
        {
            return ListContainsI(tags, tag);
        }

        // ---------- 空窗判定 ----------
        // 实体所在图层是否可见（未冻结且未关闭）
        static bool LayerVisible(Transaction tr, Entity ent)
        {
            try
            {
                LayerTableRecord ltr = (LayerTableRecord)tr.GetObject(ent.LayerId, OpenMode.ForRead);
                return !ltr.IsFrozen && !ltr.IsOff;
            }
            catch { return true; }
        }

        static readonly Dictionary<ObjectId, bool> _visCache = new Dictionary<ObjectId, bool>();

        public static void ResetVisCache() { _visCache.Clear(); }

        // 实体是否真实可见：图层可见；块引用递归检查内部图形是否至少有一个可见元素
        static bool IsActuallyVisible(Transaction tr, Entity ent)
        {
            try
            {
                if (!LayerVisible(tr, ent)) return false;
                BlockReference br = ent as BlockReference;
                if (br == null) return true;
                bool cached;
                if (_visCache.TryGetValue(br.BlockTableRecord, out cached)) return cached;
                _visCache[br.BlockTableRecord] = true;   // 防循环引用
                bool vis = false;
                BlockTableRecord btr = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                foreach (ObjectId id in btr)
                {
                    Entity e2 = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e2 == null || e2 is AttributeDefinition) continue;
                    Extents3d ex; try { ex = e2.GeometricExtents; } catch { continue; }
                    if (IsActuallyVisible(tr, e2)) { vis = true; break; }
                }
                _visCache[br.BlockTableRecord] = vis;
                return vis;
            }
            catch { return true; }
        }

        // 模型空间实体外接框清单（一次遍历；可见性检查/BPSPLIT 复用，避免 O(图框×实体) 反复取 extents）
        public static List<EntBox> BuildEntityBoxes(Transaction tr, BlockTableRecord ms)
        {
            List<EntBox> list = new List<EntBox>();
            foreach (ObjectId id in ms)
            {
                Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (ent == null) continue;
                Extents3d ex;
                try { ex = ent.GeometricExtents; } catch { continue; }
                EntBox b = new EntBox();
                b.Id = id;
                b.MinX = ex.MinPoint.X; b.MinY = ex.MinPoint.Y;
                b.MaxX = ex.MaxPoint.X; b.MaxY = ex.MaxPoint.Y;
                list.Add(b);
            }
            return list;
        }

        // 窗口内可见实体计数（≥1 即有内容；0 = 空窗跳过）
        // 自动识别的图框排除图框实体自身（否则可见的空图框永远算"有内容"，
        // 会输出只有标题栏的近空页）；手选图框不排除（用户选它就是要打它）
        public static int CountVisibleInWindow(Transaction tr, List<EntBox> boxes, FrameInfo f)
        {
            foreach (EntBox b in boxes)
            {
                if (f.FromAuto && b.Id == f.SourceId) continue;
                if (b.MinX > f.MaxX || b.MaxX < f.MinX ||
                    b.MinY > f.MaxY || b.MaxY < f.MinY) continue;
                Entity ent = tr.GetObject(b.Id, OpenMode.ForRead) as Entity;
                if (ent == null) continue;
                if (IsActuallyVisible(tr, ent)) return 1;
            }
            return 0;
        }
    }
}
