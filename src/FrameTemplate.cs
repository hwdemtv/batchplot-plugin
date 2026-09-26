// FrameTemplate.cs — M2 模板匹配/排序/文件命名（M0 拆分自 BPPlot.cs）
// 出图顺序 = 模板 sortPriority → 图号自然排序（A2 < A10）→ 原始顺序（稳定）
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace BpPlot
{
    public static class FrameTemplate
    {
        // ---------- 出图顺序 ----------
        // 排序键：① 块模板 sortPriority（大者先出；0=未指定，排在设置了优先级者之后）
        // ② 图号自然排序（A2 < A10；空图号垫底）③ 原始顺序兜底（显式携带序号比较，
        // 保证同键者保持收集顺序——List.Sort/Array.Sort 不稳定）
        public static void SortFrames(List<FrameInfo> frames)
        {
            int n = frames.Count;
            if (n < 2) return;
            FrameInfo[] arr = frames.ToArray();
            int[] ord = new int[n];
            for (int i = 0; i < n; i++) ord[i] = i;
            Array.Sort(ord, delegate(int a, int b)
            {
                FrameInfo fa = arr[a], fb = arr[b];
                int c = fb.SortPriority.CompareTo(fa.SortPriority);   // 大者先
                if (c != 0) return c;
                c = NaturalCompare(fa.Number, fb.Number);
                if (c != 0) return c;
                return a.CompareTo(b);
            });
            FrameInfo[] result = new FrameInfo[n];
            for (int i = 0; i < n; i++) result[i] = arr[ord[i]];
            frames.Clear();
            frames.AddRange(result);
        }

        // 自然排序：数字段按数值比较（A2 < A10），字母段忽略大小写；空串排最后
        public static int NaturalCompare(string s1, string s2)
        {
            bool e1 = string.IsNullOrEmpty(s1), e2 = string.IsNullOrEmpty(s2);
            if (e1 && e2) return 0;
            if (e1) return 1;
            if (e2) return -1;
            int i1 = 0, i2 = 0;
            while (i1 < s1.Length && i2 < s2.Length)
            {
                char c1 = s1[i1], c2 = s2[i2];
                if (char.IsDigit(c1) && char.IsDigit(c2))
                {
                    long n1 = 0, n2 = 0;
                    while (i1 < s1.Length && char.IsDigit(s1[i1]))
                    {
                        if (n1 < 1000000000000000000L / 10) n1 = n1 * 10 + (s1[i1] - '0');
                        i1++;
                    }
                    while (i2 < s2.Length && char.IsDigit(s2[i2]))
                    {
                        if (n2 < 1000000000000000000L / 10) n2 = n2 * 10 + (s2[i2] - '0');
                        i2++;
                    }
                    if (n1 != n2) return n1 < n2 ? -1 : 1;
                }
                else
                {
                    int c = char.ToUpperInvariant(c1).CompareTo(char.ToUpperInvariant(c2));
                    if (c != 0) return c;
                    i1++; i2++;
                }
            }
            bool rest1 = i1 >= s1.Length, rest2 = i2 >= s2.Length;
            if (rest1 && rest2) return 0;
            if (rest1) return -1;
            if (rest2) return 1;
            return 0;
        }

        // ---------- 文件名规则模板 ----------
        // {图号}{图名}{比例}{日期}{序号}；对话框可逐框指定 NameOverride
        public static string ApplyTemplate(FrameInfo f, int scale, int seq)
        {
            if (f.NameOverride != null && f.NameOverride.Trim().Length > 0)
                return f.NameOverride.Trim();

            bool hasInfo = (f.Number != null && f.Number.Length > 0) || (f.Title != null && f.Title.Length > 0);
            if (!hasInfo) return "Sheet" + seq.ToString("000");

            BPConfig cfg = BPConfig.Current;
            string t = cfg.HasTemplate ? cfg.FileTemplate : "{图号}_{图名}";
            string r = t.Replace("{图号}", f.Number == null ? "" : f.Number)
                        .Replace("{图名}", f.Title == null ? "" : f.Title)
                        .Replace("{比例}", "1:" + scale)
                        .Replace("{日期}", DateTime.Now.ToString("yyyyMMdd"))
                        .Replace("{序号}", seq.ToString("000"));
            while (r.Contains("__")) r = r.Replace("__", "_");
            r = r.Trim('_', '-', '.', ' ');
            if (r.Length == 0)
            {
                if (f.Number != null && f.Number.Length > 0) r = f.Number;
                else r = f.Title;
            }
            return r;
        }

        // ---------- 输出文件名清洗 ----------
        const int MaxNameLen = 80;        // 输出文件名最大长度

        static readonly HashSet<string> ReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        public static string Sanitize(string s)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string r = s.Trim();
            foreach (char c in bad) r = r.Replace(c, '_');
            r = r.TrimEnd('.', ' ');   // Windows 文件名不允许以点/空格结尾
            string stem = r.Split('.')[0];
            if (ReservedNames.Contains(stem)) r = "_" + r;   // CON/NUL 等保留名前加下划线
            if (r.Length > MaxNameLen) r = r.Substring(0, MaxNameLen).TrimEnd('.', ' ');
            return r.Length == 0 ? "Sheet" : r;
        }
    }
}
