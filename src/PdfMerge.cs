// PdfMerge.cs — M4 PDF 合并（M0 拆分自 BPPlot.cs）
// 合并逐页 PDF 为单文件并加书签；单页缺失只跳过不整体失败。
using System;
using System.Collections.Generic;
using System.IO;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace BpPlot
{
    public class MergeItem
    {
        public string File;       // 单页 PDF 路径
        public string Bookmark;   // 书签标题（图号_图名 / DWG 名 → 图号_图名）
        public string Group;      // 两级书签的一级标题（DWG 文件名）；单 DWG 合并传 null
    }

    public static class PdfMerge
    {
        // 两级书签：hasGroup 时按 group 字段先建 DWG 名一级书签（BpBatch 全局合并用）
        public static bool Merge(List<MergeItem> items, string mergedPath, string docTitle,
            bool groupByDwg, out string error)
        {
            error = null;
            PdfDocument outDoc = null;
            List<PdfDocument> opened = new List<PdfDocument>();
            try
            {
                outDoc = new PdfDocument();
                outDoc.Info.Title = docTitle;
                outDoc.Info.Author = "BPPlot";
                PdfOutline lastGroup = null;
                string lastGroupName = null;
                foreach (MergeItem t in items)
                {
                    if (!File.Exists(t.File))
                    {
                        error = "缺页 " + System.IO.Path.GetFileNameWithoutExtension(t.File)
                            + "（该页可能出图失败），已跳过";
                        continue;
                    }
                    // 单页损坏（写入中断等）只跳过该页，不拖垮整本合并
                    PdfDocument src;
                    PdfPage pg;
                    try
                    {
                        src = PdfReader.Open(t.File, PdfDocumentOpenMode.Import);
                        opened.Add(src);
                        pg = outDoc.AddPage(src.Pages[0]);
                    }
                    catch (System.Exception ex)
                    {
                        error = (error == null ? "" : error + "；") + "损坏页已跳过 "
                            + System.IO.Path.GetFileNameWithoutExtension(t.File) + ": " + ex.Message;
                        continue;
                    }
                    if (groupByDwg)
                    {
                        string grp = t.Group ?? "";
                        if (grp != lastGroupName)
                        {
                            lastGroup = outDoc.Outlines.Add(grp, pg, true);
                            lastGroupName = grp;
                        }
                        if (lastGroup != null) lastGroup.Outlines.Add(t.Bookmark, pg, true);
                        else outDoc.Outlines.Add(t.Bookmark, pg, true);
                    }
                    else
                    {
                        outDoc.Outlines.Add(t.Bookmark, pg, true);
                    }
                }
                if (outDoc.PageCount == 0) { error = error ?? "无可用页面"; return false; }
                outDoc.Save(mergedPath);
                return true;
            }
            catch (System.Exception ex)
            {
                error = (error == null ? "" : error + "；") + ex.Message;
                return false;
            }
            finally
            {
                foreach (PdfDocument d in opened) { try { d.Close(); } catch { } }
                if (outDoc != null) { try { outDoc.Close(); } catch { } }
            }
        }
    }
}
