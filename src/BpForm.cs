// BpForm.cs — BPLOT 出图对话框（③）
// 列表勾选、逐框改比例/文件名、纸张预览、黑白/留白/合成单PDF/输出目录/格式
// v0.8（P3/P4/P5）：多选行右键批量改比例/版次/日期（回写属性）；列头点击全表统一比例；
// 图号重编（选行/全表，回写块属性）；config 导入导出；预览列（PNG 试打缩略图）
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Font = System.Drawing.Font;
using Color = System.Drawing.Color;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;

namespace BpPlot
{
    public class BpForm : Form
    {
        readonly List<FrameInfo> _frames;
        readonly List<Media> _medias;
        readonly int _globalScale;
        readonly string _dwgName;
        readonly Document _doc;

        public List<FrameInfo> Selected;   // OK 后：勾选且已应用行内修改的图框
        public string OutDir;
        public bool Mono = true;
        public bool Merge;
        public new double Margin;          // 打印留白 mm（显式隐藏 Form.Margin）
        public OutputFormat Format = OutputFormat.Pdf;

        DataGridView _grid;
        TextBox _txtDir;
        CheckBox _chkMono, _chkMerge;
        NumericUpDown _numMargin;
        ComboBox _cmbFormat;
        PreviewPane _preview;
        ContextMenuStrip _menu;

        public BpForm(List<FrameInfo> frames, List<Media> medias, int globalScale, string outDir,
            string dwgName, Document doc)
        {
            _frames = frames;
            _medias = medias;
            _globalScale = globalScale;
            _dwgName = dwgName;
            _doc = doc;
            OutDir = outDir;
            BuildUi();
            FillGrid(frames);
        }

        void BuildUi()
        {
            Text = "BPPlot 批量出图 v" + BpVersion.Number + " — " + _dwgName;
            Width = 1280; Height = 680;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;   // 高 DPI 屏不再整体偏小
            Font = new Font("Microsoft YaHei UI", 9F);

            var top = new Panel { Dock = DockStyle.Top, Height = 64, Padding = new Padding(8) };
            var lblDir = new Label { Text = "输出目录:", Location = new Point(8, 10), AutoSize = true };
            _txtDir = new TextBox { Location = new Point(75, 7), Width = 780, Text = OutDir ?? "" };
            var btnDir = new Button { Text = "浏览...", Location = new Point(862, 5), Width = 70 };
            btnDir.Click += delegate
            {
                using (var fb = new FolderBrowserDialog { SelectedPath = _txtDir.Text })
                    if (fb.ShowDialog(this) == DialogResult.OK) _txtDir.Text = fb.SelectedPath;
            };
            _chkMono = new CheckBox { Text = "黑白 (monochrome.ctb)", Location = new Point(8, 36), AutoSize = true, Checked = true };
            _chkMerge = new CheckBox { Text = "合成单个 PDF（含图号书签）", Location = new Point(180, 36), AutoSize = true };
            var lblMargin = new Label { Text = "留白 mm(±):", Location = new Point(360, 36), AutoSize = true };
            _numMargin = new NumericUpDown { Location = new Point(448, 33), Width = 70, Minimum = -50, Maximum = 50, DecimalPlaces = 1, Value = 0 };
            var lblFormat = new Label { Text = "格式:", Location = new Point(530, 36), AutoSize = true };
            _cmbFormat = new ComboBox { Location = new Point(575, 33), Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbFormat.Items.AddRange(new object[] { "PDF", "DWF", "JPG", "PNG", "PLT", "EPS" });
            _cmbFormat.SelectedIndex = 0;
            var lblFmtTip = new Label { Text = "任意尺寸纸张仅 PDF", Location = new Point(672, 36), AutoSize = true, ForeColor = Color.Gray };
            var btnCfgOut = new Button { Text = "导出配置", Location = new Point(940, 5), Width = 76 };
            btnCfgOut.Click += delegate { ExportConfig(); };
            var btnCfgIn = new Button { Text = "导入配置", Location = new Point(1022, 5), Width = 76 };
            btnCfgIn.Click += delegate { ImportConfig(); };
            var lblCfg = new Label { Text = "配置: %APPDATA%\\BPPlot\\config.json（模板/标签/文件名规则）", Location = new Point(940, 36), AutoSize = true, ForeColor = Color.Gray };

            top.Controls.AddRange(new Control[] { lblDir, _txtDir, btnDir, _chkMono, _chkMerge, lblMargin,
                _numMargin, lblFormat, _cmbFormat, lblFmtTip, btnCfgOut, btnCfgIn, lblCfg });

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                MultiSelect = true,
                EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2
            };
            // 全列禁排序（NotSortable）：点击列头自动排序会把 _grid.Rows[i] 与 _frames[i] 错位，
            // 比例/文件名/勾选/批量回写都会落到错误的图框上（点「比例」「图号」列头触发的是
            // 统一比例/重编功能，更不允许排序吞掉点击）
            var cSel = new DataGridViewCheckBoxColumn { HeaderText = "出图", Name = "sel", Width = 46, SortMode = DataGridViewColumnSortMode.NotSortable };
            var cSeq = new DataGridViewTextBoxColumn { HeaderText = "序号", Name = "seq", ReadOnly = true, Width = 44, FillWeight = 6, SortMode = DataGridViewColumnSortMode.NotSortable, DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter } };
            var cNum = new DataGridViewTextBoxColumn { HeaderText = "图号▼重编", Name = "num", ReadOnly = true, FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable, ToolTipText = "点击列头：全表图号重编" };
            var cTitle = new DataGridViewTextBoxColumn { HeaderText = "图名", Name = "title", ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable };
            var cScale = new DataGridViewTextBoxColumn { HeaderText = "比例▼统一", Name = "scale", FillWeight = 9, SortMode = DataGridViewColumnSortMode.NotSortable, ToolTipText = "点击列头：全表统一比例", DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter } };
            var cName = new DataGridViewTextBoxColumn { HeaderText = "输出文件名(可改)", Name = "fname", FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable };
            var cPaper = new DataGridViewTextBoxColumn { HeaderText = "纸张预览", Name = "paper", ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable };
            _grid.Columns.AddRange(new DataGridViewColumn[] { cSel, cSeq, cNum, cTitle, cScale, cName, cPaper });
            _grid.CellValueChanged += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0) return;
                if (e.ColumnIndex == _grid.Columns["scale"].Index)
                    UpdatePaper(e.RowIndex);
                if (e.ColumnIndex == _grid.Columns["fname"].Index ||
                    e.ColumnIndex == _grid.Columns["scale"].Index ||
                    e.ColumnIndex == _grid.Columns["num"].Index)
                    MarkDuplicates();   // 文件名/图号改动可能引入或消除重名，实时刷新标红
            };
            // 勾选列单击即切换（EditOnKeystrokeOrF2 下单击默认只选中不勾选，用户易"以为勾上了"）
            int selIdx = _grid.Columns["sel"].Index;
            _grid.CellContentClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0) return;
                if (e.ColumnIndex == selIdx)
                {
                    object v = _grid.Rows[e.RowIndex].Cells[selIdx].Value;
                    _grid.Rows[e.RowIndex].Cells[selIdx].Value = !(v is bool && (bool)v);
                }
                else if (e.ColumnIndex == _grid.Columns["seq"].Index)
                {
                    // 借序号列做行多选（P3 批量编辑的选行入口）
                    DataGridViewRow r = _grid.Rows[e.RowIndex];
                    r.Selected = !r.Selected;
                }
                else
                {
                    // 单击行 → 预览（P4）
                    ShowPreview(e.RowIndex);
                }
            };
            // 留白改变联动纸张预览
            _numMargin.ValueChanged += delegate { RefreshAllPapers(); };
            // 列头点击：全表统一比例 / 全表图号重编
            _grid.ColumnHeaderMouseClick += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.RowIndex != -1) return;
                string name = _grid.Columns[e.ColumnIndex].Name;
                if (name == "scale") UnifyScale();
                else if (name == "num") Renumber(false);
            };
            // 右键菜单（P3 批量编辑）
            BuildMenu();
            _grid.ContextMenuStrip = _menu;

            _preview = new PreviewPane(_doc);
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 880,
                SplitterWidth = 4
            };
            split.Panel1.Controls.Add(_grid);
            split.Panel2.Controls.Add(_preview);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8) };
            var btnAll = new Button { Text = "全选", Location = new Point(8, 8), Width = 60 };
            btnAll.Click += delegate { SetAll(true); };
            var btnNone = new Button { Text = "全不选", Location = new Point(74, 8), Width = 70 };
            btnNone.Click += delegate { SetAll(false); };
            var btnSel = new Button { Text = "勾选选中行", Location = new Point(150, 8), Width = 96 };
            btnSel.Click += delegate
            {
                foreach (DataGridViewRow r in _grid.SelectedRows) r.Cells["sel"].Value = true;
            };
            var btnCancel = new Button { Text = "取消", Location = new Point(980, 8), Width = 60 };
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            var btnOk = new Button { Text = "出 图", Location = new Point(1080, 8), Width = 120, Height = 28, BackColor = Color.FromArgb(0, 120, 215), ForeColor = Color.White };
            btnOk.Click += delegate( object s, EventArgs e)
            {
                OutDir = _txtDir.Text.Trim();
                if (OutDir.Length == 0) { MessageBox.Show(this, "请填写输出目录"); return; }
                Mono = _chkMono.Checked;
                Merge = _chkMerge.Checked;
                Margin = decimal.ToDouble(_numMargin.Value);
                OutputFormat f;
                if (FormatProfiles.TryParse("" + _cmbFormat.SelectedItem, out f)) Format = f;
                ApplyAndClose();
            };
            var gridTip = new ToolTip();
            gridTip.SetToolTip(btnSel, "把当前选中的行打勾（配合序号列多选）");
            bottom.Controls.AddRange(new Control[] { btnAll, btnNone, btnSel, btnCancel, btnOk });

            Controls.Add(split);
            Controls.Add(top);
            Controls.Add(bottom);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        void BuildMenu()
        {
            _menu = new ContextMenuStrip();
            _menu.Items.Add("改比例（选中行）...", null, delegate { BatchEditScale(); });
            _menu.Items.Add("改版次（选中行，回写属性）...", null, delegate { BatchWriteAttr("rev"); });
            _menu.Items.Add("改日期（选中行，回写属性）...", null, delegate { BatchWriteAttr("date"); });
            _menu.Items.Add("图号重编（选中行）...", null, delegate { Renumber(true); });
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add("全选行", null, delegate { foreach (DataGridViewRow r in _grid.Rows) r.Selected = true; });
        }

        void FillGrid(List<FrameInfo> frames)
        {
            _grid.Rows.Clear();
            int seq = 1;
            foreach (FrameInfo f in frames)
            {
                int sc = f.Scale > 0 ? f.Scale : _globalScale;
                string fname = FrameTemplate.ApplyTemplate(f, sc, seq);
                _grid.Rows.Add(true, seq.ToString(), f.Number ?? "", f.Title ?? "", sc.ToString(), fname, PaperPreview(f, sc));
                seq++;
            }
            MarkDuplicates();   // 出图时同名会自动加 _2/_3；此处提前整行红字提示
        }

        // 重复标红：图号或输出文件名重复（大小写不敏感）的行整行红字，实时刷新。
        // 与 PlotRunner 的 usedNames 去重同口径——红字行出图时文件名会被改写为 xxx_2.pdf。
        void MarkDuplicates()
        {
            try
            {
                Dictionary<string, int> numCnt = new Dictionary<string, int>();
                Dictionary<string, int> fnCnt = new Dictionary<string, int>();
                foreach (DataGridViewRow r in _grid.Rows)
                {
                    string num = ("" + r.Cells["num"].Value).Trim();
                    string fn = ("" + r.Cells["fname"].Value).Trim();
                    if (num.Length > 0) { if (!numCnt.ContainsKey(num)) numCnt[num] = 0; numCnt[num]++; }
                    if (fn.Length > 0)
                    {
                        string key = fn.ToUpperInvariant();
                        if (!fnCnt.ContainsKey(key)) fnCnt[key] = 0;
                        fnCnt[key]++;
                    }
                }
                foreach (DataGridViewRow r in _grid.Rows)
                {
                    string num = ("" + r.Cells["num"].Value).Trim();
                    string fn = ("" + r.Cells["fname"].Value).Trim().ToUpperInvariant();
                    bool dup = (num.Length > 0 && numCnt.ContainsKey(num) && numCnt[num] > 1)
                        || (fn.Length > 0 && fnCnt.ContainsKey(fn) && fnCnt[fn] > 1);
                    r.DefaultCellStyle.ForeColor = dup ? Color.Red : Color.Empty;
                    r.DefaultCellStyle.SelectionForeColor = dup ? Color.Red : Color.Empty;
                    r.Cells["paper"].ToolTipText = dup ? "图号/文件名重复：出图时将自动加序号（如 xxx_2.pdf）" : null;
                }
            }
            catch { }
        }

        // ---------- P3 批量编辑 ----------
        List<int> SelectedRowIdx()
        {
            List<int> idx = new List<int>();
            foreach (DataGridViewRow r in _grid.SelectedRows) idx.Add(r.Index);
            idx.Sort();
            return idx;
        }

        // 全表统一比例（点比例列头）或选中行改比例（右键）
        void UnifyScale() { BatchEditScale(true); }

        void BatchEditScale() { BatchEditScale(false); }

        void BatchEditScale(bool all)
        {
            string tip = all ? "全表统一比例分母 1:n（n）: " : "选中行比例分母 1:n（n）: ";
            string s = InputBox("批量改比例", tip, _globalScale.ToString());
            if (s == null) return;
            int sc;
            if (!int.TryParse(s, out sc) || sc < 1 || sc > 100000) { MessageBox.Show(this, "比例无效（1~100000）"); return; }
            foreach (DataGridViewRow r in _grid.Rows)
            {
                if (!all && !r.Selected) continue;
                r.Cells["scale"].Value = sc.ToString();
            }
            _grid.EndEdit();
            RefreshAllPapers();
            MarkDuplicates();
        }

        // 版次/日期批量改并回写块属性（BPREV 同款事务范式）
        void BatchWriteAttr(string role)
        {
            List<int> rows = SelectedRowIdx();
            if (rows.Count == 0) { MessageBox.Show(this, "请先借序号列选中行（Ctrl/Shift 多选）"); return; }
            bool isDate = role == "date";
            string val = InputBox("批量改" + (isDate ? "日期" : "版次"),
                (isDate ? "日期新值（回车=今天）: " : "版次新值（回车=自动+1）: "), isDate ? DateTime.Now.ToString("yyyy.MM.dd") : "");
            if (val == null) return;
            if (isDate && val.Trim().Length == 0) val = DateTime.Now.ToString("yyyy.MM.dd");

            int changed = 0;
            try
            {
                using (DocumentLock dl = _doc.LockDocument())
                using (Transaction tr = _doc.Database.TransactionManager.StartTransaction())
                {
                    foreach (int i in rows)
                    {
                        FrameInfo f = _frames[i];
                        if (f.SourceId == ObjectId.Null) continue;
                        BlockReference br = tr.GetObject(f.SourceId, OpenMode.ForWrite) as BlockReference;
                        if (br == null) continue;
                        foreach (ObjectId id in br.AttributeCollection)
                        {
                            AttributeReference ar = tr.GetObject(id, OpenMode.ForWrite) as AttributeReference;
                            if (ar == null || ar.Tag == null) continue;
                            string tag = ar.Tag, u = tag.ToUpperInvariant();
                            bool hit = isDate
                                ? (FrameCollector.TagMatch(BPConfig.Current.TagsFor(f.BlockName, "date"), tag) || tag.Contains("日期") || u.Contains("DATE"))
                                : (FrameCollector.TagMatch(BPConfig.Current.TagsFor(f.BlockName, "rev"), tag) || tag.Contains("版次") || u.Contains("REV") || u.Contains("VERSION"));
                            if (!hit) continue;
                            string v = val;
                            if (!isDate && v.Length == 0)
                            {
                                int cur, n;
                                if (int.TryParse((ar.TextString ?? "").Trim(), out cur)) n = cur + 1;
                                else n = 1;
                                v = n.ToString();
                            }
                            ar.TextString = v;
                            changed++;
                        }
                    }
                    tr.Commit();
                }
                foreach (int i in rows)
                {
                    if (isDate) _frames[i].Date = val;
                    else _frames[i].Rev = val;
                }
                MessageBox.Show(this, "已更新 " + changed + " 处属性（U 可撤销）");
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(this, "属性回写失败: " + ex.Message);
            }
        }

        // 图号重编：列头=全表，右键=选中行。前缀+起始号+位数（如 A-、1、2 → A-01,A-02...），
        // 回写块属性（模板图号标签优先，缺省走启发式）并刷新单元格/标红
        void Renumber(bool onlySelected)
        {
            List<int> rows = onlySelected ? SelectedRowIdx() : null;
            if (onlySelected && rows.Count == 0) { MessageBox.Show(this, "请先借序号列选中行"); return; }
            string prefix = InputBox("图号重编", "图号前缀（可空，如 A-）: ", "");
            if (prefix == null) return;
            string s = InputBox("图号重编", "起始序号与位数（如 1,2 → 01,02…）: ", "1,2");
            if (s == null) return;
            string[] pp = s.Split(',');
            int start, width;
            if (!int.TryParse(pp[0], out start) || pp.Length < 2 || !int.TryParse(pp[1], out width) || width < 1 || width > 6)
            { MessageBox.Show(this, "格式：起始序号,位数（如 1,2）"); return; }

            List<int> target = onlySelected ? rows : new List<int>();
            if (!onlySelected)
                foreach (DataGridViewRow r in _grid.Rows) target.Add(r.Index);

            int no = start, writeErr = 0;
            foreach (int i in target)
            {
                string num = prefix + no.ToString().PadLeft(width, '0');
                no++;
                FrameInfo f = _frames[i];
                DataGridViewRow r = _grid.Rows[i];
                int seq;
                if (!int.TryParse("" + r.Cells["seq"].Value, out seq)) seq = i + 1;
                int sc;
                if (!int.TryParse("" + r.Cells["scale"].Value, out sc) || sc < 1) sc = _globalScale;
                // 文件名列联动：仅当当前值仍是按旧图号自动生成的名字时刷新（手改过的不动）
                string oldAuto = FrameTemplate.ApplyTemplate(f, sc, seq);
                f.Number = num;   // 重编后的图号参与文件名/书签/属性回写
                string newAuto = FrameTemplate.ApplyTemplate(f, sc, seq);
                r.Cells["num"].Value = num;
                string curFn = ("" + r.Cells["fname"].Value).Trim();
                if (curFn.Length == 0 || curFn == oldAuto) r.Cells["fname"].Value = newAuto;
                // 回写块属性（图号标签）
                if (WriteNumberAttribute(f, num) < 0) writeErr++;
            }
            _grid.EndEdit();
            if (writeErr > 0)
                MessageBox.Show(this, "图号已重编，但有 " + writeErr + " 个图框回写块属性失败（图层锁定或实体不可写）。");
            MarkDuplicates();
        }

        // 返回：1=已写入 0=无命中标签 -1=异常（图层锁定/实体不可写）
        int WriteNumberAttribute(FrameInfo f, string num)
        {
            try
            {
                if (f.SourceId == ObjectId.Null) return 0;
                using (DocumentLock dl = _doc.LockDocument())
                using (Transaction tr = _doc.Database.TransactionManager.StartTransaction())
                {
                    int wrote = 0;
                    BlockReference br = tr.GetObject(f.SourceId, OpenMode.ForWrite) as BlockReference;
                    if (br != null)
                    {
                        foreach (ObjectId id in br.AttributeCollection)
                        {
                            AttributeReference ar = tr.GetObject(id, OpenMode.ForWrite) as AttributeReference;
                            if (ar == null || ar.Tag == null) continue;
                            string tag = ar.Tag, u = tag.ToUpperInvariant();
                            bool isNum = FrameCollector.TagMatch(BPConfig.Current.TagsFor(f.BlockName, "number"), tag)
                                || FrameCollector.IsNumberTag(tag, u);
                            if (!isNum) continue;
                            ar.TextString = num;
                            wrote = 1;
                            break;   // 只写第一个命中的图号标签
                        }
                    }
                    tr.Commit();
                    return wrote;
                }
            }
            catch { return -1; }
        }

        // ---------- config 导入导出（P5） ----------
        void ExportConfig()
        {
            try
            {
                using (var sd = new SaveFileDialog
                {
                    Filter = "BPPlot 配置 (*.json)|*.json",
                    FileName = "BPPlot-config.json"
                })
                {
                    if (sd.ShowDialog(this) != DialogResult.OK) return;
                    File.Copy(BPConfig.FilePath(), sd.FileName, true);
                    MessageBox.Show(this, "已导出: " + sd.FileName + "\n\n可拷给同事或入库做团队模板。");
                }
            }
            catch (System.Exception ex) { MessageBox.Show(this, "导出失败: " + ex.Message); }
        }

        void ImportConfig()
        {
            try
            {
                using (var od = new OpenFileDialog { Filter = "BPPlot 配置 (*.json)|*.json" })
                {
                    if (od.ShowDialog(this) != DialogResult.OK) return;
                    string text = File.ReadAllText(od.FileName);
                    Dictionary<string, object> map;
                    if (!BPConfig.JsonParseObject(text, out map)) { MessageBox.Show(this, "JSON 解析失败，已放弃导入"); return; }
                    // 覆盖前备份现有配置（手编内容可在 config.json.bak 找回）
                    if (File.Exists(BPConfig.FilePath()))
                        File.Copy(BPConfig.FilePath(), BPConfig.FilePath() + ".bak", true);
                    File.Copy(od.FileName, BPConfig.FilePath(), true);
                    BPConfig.Reload();
                    MessageBox.Show(this, "已导入并生效（模板/标签/文件名规则）。\n原配置备份为 config.json.bak。\n图框列表按新标签将在下次收集时刷新。");
                }
            }
            catch (System.Exception ex) { MessageBox.Show(this, "导入失败: " + ex.Message); }
        }

        // ---------- P4 预览 ----------
        void ShowPreview(int row)
        {
            try
            {
                int sc;
                if (!int.TryParse("" + _grid.Rows[row].Cells["scale"].Value, out sc) || sc < 1) sc = _globalScale;
                _preview.Show(_frames[row], sc, _dwgName);
            }
            catch { }
        }

        // ---------- 通用 ----------
        // 轻量输入框（OK=返回内容；取消=null）
        string InputBox(string title, string label, string def)
        {
            Form f = new Form
            {
                Width = 380, Height = 150, Text = title,
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false, MaximizeBox = false,
                Font = this.Font
            };
            var lbl = new Label { Text = label, Location = new Point(12, 12), AutoSize = true };
            var txt = new TextBox { Location = new Point(12, 38), Width = 330, Text = def ?? "" };
            var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Location = new Point(180, 70), Width = 75 };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(267, 70), Width = 75 };
            f.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            return f.ShowDialog(this) == DialogResult.OK ? txt.Text : null;
        }

        // 纸张预览：与 BuildPage 同口径（正留白放大纸张、负留白=布满）
        string PaperPreview(FrameInfo f, int sc)
        {
            double mg = decimal.ToDouble(_numMargin.Value);
            double nw = (f.MaxX - f.MinX) / sc, nh = (f.MaxY - f.MinY) / sc;
            if (mg > 0) { nw += 2 * mg; nh += 2 * mg; }
            int rot; bool ex, cr;
            Media m = PageBuilder.PickMedia(_medias, nw, nh, out rot, out ex, out cr);
            if (m == null) return "-";
            if (mg < 0) ex = false;
            return PrettyMedia(m.CanonicalName) + (ex ? "" : "(布满)");
        }

        void UpdatePaper(int row)
        {
            try
            {
                FrameInfo probe = _frames[_grid.Rows[row].Index];
                int sc;
                if (!int.TryParse("" + _grid.Rows[row].Cells["scale"].Value, out sc) || sc < 1) return;
                _grid.Rows[row].Cells["paper"].Value = PaperPreview(probe, sc);
            }
            catch { }
        }

        void RefreshAllPapers()
        {
            try
            {
                for (int i = 0; i < _grid.Rows.Count; i++) UpdatePaper(i);
            }
            catch { }
        }

        static string PrettyMedia(string canonical)
        {
            if (canonical == null) return "-";
            string s = canonical;
            int i = s.IndexOf('(');
            if (i >= 0) s = s.Substring(i + 1).Replace("_", " ").Replace("MM)", "mm").Replace("毫米", "mm");
            return s.Replace("  ", " ");
        }

        void SetAll(bool v)
        {
            foreach (DataGridViewRow r in _grid.Rows) r.Cells["sel"].Value = v;
        }

        void ApplyAndClose()
        {
            // 提交正在编辑的单元格：AcceptButton（回车）触发时编辑值尚未写回，直接读会丢最后一次修改
            try { _grid.EndEdit(); _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); } catch { }
            _grid.CurrentCell = null;
            Selected = new List<FrameInfo>();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                if (!(bool)(r.Cells["sel"].Value ?? false)) continue;
                FrameInfo f = _frames[r.Index];
                int sc;
                if (int.TryParse("" + r.Cells["scale"].Value, out sc) && sc >= 1)
                    f.Scale = sc;   // 对话框逐框比例覆盖（0 语义消除）
                f.NameOverride = ("" + r.Cells["fname"].Value).Trim();
                f.Number = ("" + r.Cells["num"].Value).Trim();   // 重编后的图号参与文件名与书签
                Selected.Add(f);
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
