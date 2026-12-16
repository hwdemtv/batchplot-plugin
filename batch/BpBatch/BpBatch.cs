// BpBatch.cs — M6 并行批打编排器（独立控制台进程，不依赖 AutoCAD）
// 编译: build_batch.cmd（csc + libs/PdfSharp.dll）
//
// 用法:
//   BpBatch <DWG目录> [选项]
// 选项:
//   /out <目录>     输出根目录（缺省 <DWG目录>\BP_OUT，每个 DWG 一个同名子目录）
//   /scale <n>      全局比例分母（缺省 100，写入 USERS1）
//   /format <名>    输出格式 pdf/dwf/jpg/png/plt/eps（缺省 pdf，写入 USERS5）
//   /parallel <n>   并发数 1-4（缺省 1=串行；>1 时每进程占用一个 AutoCAD 授权）
//   /sample <n>     试跑模式：只出前 n 个 DWG 供人工核验，结束后退出码 42；
//                   核验通过后去掉 /sample 重跑即续全量（已完成的 DWG 自动跳过）
//   /merge          收尾把全部 DWG 的成品拼成总 PDF（两级书签：DWG 名 → 图号_图名）
//   /acad <路径>    accoreconsole.exe 全路径（缺省自动探测）
//   /plugin <路径>  BPPlot.dll 全路径（缺省 %APPDATA%\BPPlot\bin\BPPlot.dll）
//   /timeout <秒>   单个 DWG 超时（缺省 900 秒，超时杀进程记失败）
//   /force          目标子目录已有成品也重打（缺省跳过已完成，配合试跑续跑用）
// 结果:
//   <out>\_logs\<dwg>.log   逐文件日志
//   <out>\失败清单.txt      失败原因汇总
//   <out>\全部合并.pdf      /merge 时的总 PDF
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BpBatch
{
    static class Program
    {
        class Job
        {
            public string Dwg;
            public string Name;
            public string OutSub;      // 最终输出子目录
            public string Tmp;         // 临时输出子目录（防并行互踩）
            public string Reason;      // 失败原因（null=成功）
        }

        static string Acad, Plugin, OutRoot, LogDir, TmpRoot, StatusRoot, Format = "pdf";
        static int Scale = 100, TimeoutSec = 900;

        static int Main(string[] args)
        {
            if (args.Length < 1 || args[0].StartsWith("/"))
            {
                Console.WriteLine("用法: BpBatch <DWG目录> [/out 目录] [/scale n] [/parallel 1-4] [/sample n] [/merge] [/acad 路径] [/plugin 路径] [/timeout 秒] [/force]");
                return 1;
            }
            string dwgDir = Path.GetFullPath(args[0]);
            string acadArg = null, pluginArg = null;
            int parallel = 1, sample = 0;
            bool merge = false, force = false;

            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (a.ToLowerInvariant())
                {
                    case "/out": OutRoot = next; i++; break;
                    case "/scale": int.TryParse(next, out Scale); if (Scale < 1) Scale = 100; i++; break;
                    case "/format": Format = next != null ? next.Trim().ToLowerInvariant() : "pdf"; i++; break;
                    case "/parallel": int.TryParse(next, out parallel); i++; break;
                    case "/sample": int.TryParse(next, out sample); i++; break;
                    case "/merge": merge = true; break;
                    case "/force": force = true; break;
                    case "/acad": acadArg = next; i++; break;
                    case "/plugin": pluginArg = next; i++; break;
                    case "/timeout": int.TryParse(next, out TimeoutSec); if (TimeoutSec < 60) TimeoutSec = 60; i++; break;
                    default: Console.WriteLine("未知选项: " + a); return 1;
                }
            }
            if (parallel < 1) parallel = 1;
            if (parallel > 4) parallel = 4;
            if (string.IsNullOrEmpty(OutRoot)) OutRoot = Path.Combine(dwgDir, "BP_OUT");
            OutRoot = Path.GetFullPath(OutRoot);   // 脚本里传给 accoreconsole 的路径必须绝对（/s 只认绝对路径）
            LogDir = Path.Combine(OutRoot, "_logs");
            TmpRoot = Path.Combine(OutRoot, "_tmp");
            StatusRoot = Path.Combine(OutRoot, "_status");
            Directory.CreateDirectory(OutRoot);
            Directory.CreateDirectory(LogDir);
            Directory.CreateDirectory(TmpRoot);
            Directory.CreateDirectory(StatusRoot);

            // ---------- 插件与 accoreconsole 探测 ----------
            Plugin = pluginArg;
            if (string.IsNullOrEmpty(Plugin) || !File.Exists(Plugin))
                Plugin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"BPPlot\bin\BPPlot.dll");
            if (!File.Exists(Plugin))
                Plugin = Path.Combine(Path.GetDirectoryName(GetExePath()), "BPPlot.dll");
            if (!File.Exists(Plugin)) { Console.WriteLine("未找到 BPPlot.dll（用 /plugin 指定）"); return 1; }

            Acad = acadArg;
            if (string.IsNullOrEmpty(Acad) || !File.Exists(Acad)) Acad = FindAcad();
            if (string.IsNullOrEmpty(Acad) || !File.Exists(Acad)) { Console.WriteLine("未找到 accoreconsole.exe（用 /acad 指定）"); return 1; }

            // ---------- 任务清单 ----------
            List<Job> jobs = new List<Job>();
            foreach (string dwg in Directory.GetFiles(dwgDir, "*.dwg"))
                jobs.Add(MakeJob(dwg));
            if (jobs.Count == 0) { Console.WriteLine(dwgDir + " 内没有 DWG"); return 1; }
            jobs.Sort(delegate(Job a, Job b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });

            // 已完成跳过（试跑→续跑 的衔接点）；/force 全量重打。成品扩展名按输出格式判断
            //（旧版写死 *.pdf，/format jpg 等格式下跳过逻辑失效）
            List<Job> todo = new List<Job>();
            string prodExt = FormatExt();
            foreach (Job j in jobs)
            {
                if (!force && Directory.Exists(j.OutSub) && Directory.GetFiles(j.OutSub, "*." + prodExt).Length > 0)
                {
                    Console.WriteLine("[跳过] " + j.Name + "（已有成品，/force 重打）");
                }
                else todo.Add(j);
            }
            if (todo.Count == 0) { Console.WriteLine("全部已完成（/force 可重打）"); return 0; }
            if (sample > 0 && todo.Count > sample) todo.RemoveRange(sample, todo.Count - sample);

            Console.WriteLine("BPPlot 并行批打: {0} 个 DWG（待打 {1}），并发 {2}，比例 1:{3}{4}{5}",
                jobs.Count, todo.Count, parallel, Scale,
                sample > 0 ? "，试跑模式(样本 " + sample + ")" : "",
                merge ? "，收尾全局合并" : "");
            if (parallel > 1)
                Console.WriteLine("  注意: 并发 " + parallel + " 进程将占用 " + parallel + " 个 AutoCAD 授权");

            string failList = Path.Combine(OutRoot, "失败清单.txt");
            File.WriteAllText(failList, "", new UTF8Encoding(true));
            Stopwatch sw = Stopwatch.StartNew();
            int done = 0;

            foreach (Job j in todo) Directory.CreateDirectory(j.Tmp);
            Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = parallel }, delegate(Job j)
            {
                RunOne(j);
                lock (failList)
                {
                    done++;
                    if (j.Reason == null)
                        Console.WriteLine("[{0}/{1}] [成功] {2}", done, todo.Count, j.Name);
                    else
                    {
                        Console.WriteLine("[{0}/{1}] [失败] {2}: {3}", done, todo.Count, j.Name, j.Reason);
                        AppendFail(failList, j.Name + "\t" + j.Reason);
                    }
                }
            });

            // ---------- 收尾：临时目录归并到最终子目录 ----------
            // 先把旧成品挪到旁路名，新结果移入成功后再删；移动失败回滚旧成品
            //（旧版先删旧目录再 Move，目录被占用时新旧一起丢，且 _tmp 随后被整目录清掉）
            bool anyMoveFail = false;
            foreach (Job j in todo)
            {
                if (j.Reason != null) continue;
                try
                {
                    if (Directory.Exists(j.OutSub))
                    {
                        string old = j.OutSub + ".old_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        Directory.Move(j.OutSub, old);
                        try { Directory.Move(j.Tmp, j.OutSub); }
                        catch { Directory.Move(old, j.OutSub); throw; }   // 回滚旧成品后抛出
                        Directory.Delete(old, true);
                    }
                    else Directory.Move(j.Tmp, j.OutSub);
                }
                catch (Exception ex)
                {
                    j.Reason = "输出归并失败: " + ex.Message;
                    anyMoveFail = true;   // 临时目录保留，人工可捞回
                }
            }
            if (anyMoveFail)
                Console.WriteLine("注意: 有 DWG 归并失败，其临时输出保留在 " + TmpRoot + " 供人工捞回");
            else
                try { Directory.Delete(TmpRoot, true); } catch { }
            try { Directory.Delete(StatusRoot, true); } catch { }

            // ---------- 全局合并（PdfSharp，两级书签；仅 PDF 格式） ----------
            if (merge && Format != "pdf")
            {
                Console.WriteLine("[note] /merge 仅 PDF 格式支持，本次 " + Format.ToUpperInvariant() + " 按逐页输出");
                merge = false;
            }
            if (merge)
            {
                string mergedPath = Path.Combine(OutRoot, "全部合并.pdf");
                string err;
                if (MergeAll(jobs, mergedPath, out err))
                    Console.WriteLine("全局合并({0} 个 DWG): {1}", jobs.Count, mergedPath);
                else
                    Console.WriteLine("全局合并失败: " + err);
            }

            sw.Stop();
            int ok = 0, bad = 0;
            foreach (Job j in todo) { if (j.Reason == null) ok++; else bad++; }
            Console.WriteLine();
            Console.WriteLine("===== 批打完成: 待打 {0}，成功 {1}，失败 {2}，用时 {3:hh\\:mm\\:ss} =====", todo.Count, ok, bad, sw.Elapsed);
            Console.WriteLine("输出: " + OutRoot);
            if (sample > 0)
            {
                Console.WriteLine(">> 试跑样本已出，请人工核验后去掉 /sample 重跑（已完成的自动跳过，继续剩余全量）");
                return 42;
            }
            return bad > 0 ? 2 : 0;
        }

        // /format 的值 → 成品扩展名（非法值按 pdf；与插件 FormatProfiles 的取值口径一致）
        static string FormatExt()
        {
            switch (Format)
            {
                case "dwf": return "dwf";
                case "jpg":
                case "jpeg": return "jpg";
                case "png": return "png";
                case "plt": return "plt";
                case "eps": return "eps";
                default: return "pdf";
            }
        }

        static Job MakeJob(string dwg)
        {
            Job j = new Job();
            j.Dwg = dwg;
            j.Name = Path.GetFileNameWithoutExtension(dwg);
            j.OutSub = Path.Combine(OutRoot, j.Name);
            j.Tmp = Path.Combine(TmpRoot, j.Name + "_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            return j;
        }

        // ---------- 单个 DWG：生成脚本 → accoreconsole → 状态判定 ----------
        static void RunOne(Job j)
        {
            string scr = Path.Combine(TmpRoot, j.Name + "_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".scr");
            string u2 = j.Tmp.Replace('\\', '/');
            string dll = Plugin.Replace('\\', '/');
            // 脚本必须按系统 ANSI 代码页写出（accoreconsole 按 ANSI 读 .scr）：
            // UTF-8 会被读成乱码路径（2023 实测输出写进乱码目录不报错），ASCII 把中文变 ?。
            // 尾部把改过的会话级系统变量恢复原值：accoreconsole 退出时会把 profile 变量持久化
            // 到 HKCU 用户配置（GUI 共用），不恢复等于长期替用户改配置（secureload/filedia 实测持久化）
            File.WriteAllText(scr,
                "(setq bp_fd (getvar \"filedia\") bp_sl (getvar \"secureload\"))\r\n" +
                "(setvar \"filedia\" 0)\r\n" +
                "(setvar \"secureload\" 0)\r\n" +
                "(setvar \"users1\" \"" + Scale + "\")\r\n" +
                "(setvar \"users5\" \"" + Format + "\")\r\n" +
                "(setvar \"users2\" \"" + u2 + "\")\r\n" +
                "(command \"_.netload\" \"" + dll + "\")\r\n" +
                "(setvar \"users1\" \"\")\r\n" +
                "(setvar \"users5\" \"\")\r\n" +
                "(setvar \"users2\" \"\")\r\n" +
                "(setvar \"filedia\" bp_fd)\r\n" +
                "(setvar \"secureload\" bp_sl)\r\n" +
                "_.quit _y\r\n", Encoding.Default);

            string stf = Path.Combine(StatusRoot, j.Name + ".status");
            string log = Path.Combine(LogDir, j.Name + ".log");
            try { File.Delete(stf); } catch { }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = Acad;
            psi.Arguments = "/i \"" + j.Dwg + "\" /s \"" + scr + "\"";
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = Encoding.Unicode;
            psi.StandardErrorEncoding = Encoding.Unicode;
            psi.EnvironmentVariables["BPPLOT_STATUS_FILE"] = stf;
            psi.EnvironmentVariables["BPPLOT_MERGE"] = "1";   // 每 DWG 各自成册（全局合并的书签素材）

            string stdout = null, stderr = null;
            try
            {
                using (Process p = Process.Start(psi))
                {
                    // 管道在子进程输出超管道缓冲时会写阻塞，必须在旁路线程持续读，
                    // 否则主线程 WaitForExit(超时) 永远等不到（net40 无 ReadToEndAsync）
                    Thread outT = new Thread(delegate() { stdout = p.StandardOutput.ReadToEnd(); });
                    Thread errT = new Thread(delegate() { stderr = p.StandardError.ReadToEnd(); });
                    outT.Start(); errT.Start();
                    if (!p.WaitForExit(TimeoutSec * 1000))
                    {
                        try { p.Kill(); } catch { }
                        j.Reason = "超时（>" + TimeoutSec + "s），已强制结束";
                    }
                    outT.Join(5000); errT.Join(5000);
                    File.WriteAllText(log, (stdout ?? "") + (stderr ?? ""), Encoding.UTF8);
                }
            }
            catch (Exception ex)
            {
                j.Reason = "无法启动 accoreconsole: " + ex.Message;
                return;
            }
            finally { try { File.Delete(scr); } catch { } }

            if (j.Reason != null) return;
            if (!File.Exists(stf)) { j.Reason = "进程异常退出，无状态输出（详见 _logs/" + j.Name + ".log）"; return; }
            string line = "";
            try { line = File.ReadAllText(stf); } catch { }
            int ok = 0, bad = 0;
            if (!ParseStatus(line, ref ok, ref bad)) { j.Reason = "状态文件不完整（详见 _logs/" + j.Name + ".log）"; return; }
            if (bad > 0) j.Reason = "有失败页（" + bad + " 页 FAIL）";
            else if (ok == 0) j.Reason = "出图 0 页（未识别到图框或全部空窗跳过）";
        }

        // 状态行格式（PlotRunner 写出）: DWG=<名>\tOK=<n>\tFAIL=<m>\tTIME=...
        static bool ParseStatus(string text, ref int ok, ref int bad)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string seg in text.Split('\t'))
            {
                if (seg.StartsWith("OK=", StringComparison.Ordinal))
                {
                    if (!int.TryParse(seg.Substring(3), out ok)) return false;
                }
                else if (seg.StartsWith("FAIL=", StringComparison.Ordinal))
                {
                    if (!int.TryParse(seg.Substring(5), out bad)) return false;
                }
            }
            return ok >= 0 && bad >= 0;
        }

        static void AppendFail(string file, string line)
        {
            try { File.AppendAllText(file, line + "\r\n", new UTF8Encoding(true)); } catch { }
        }

        // ---------- 全局合并：两级书签 DWG 名 → 图号_图名 ----------
        static bool MergeAll(List<Job> jobs, string mergedPath, out string error)
        {
            error = null;
            PdfSharp.Pdf.PdfDocument outDoc = null;
            List<PdfSharp.Pdf.PdfDocument> opened = new List<PdfSharp.Pdf.PdfDocument>();
            try
            {
                outDoc = new PdfSharp.Pdf.PdfDocument();
                outDoc.Info.Title = "BPPlot 全部合并";
                outDoc.Info.Author = "BPPlot";
                int added = 0;
                foreach (Job j in jobs)
                {
                    // 成品在最终子目录（归并后）；失败 DWG 的临时残页已清理，自动跳过
                    string dwgPdf = Path.Combine(j.OutSub, j.Name + "_合并.pdf");
                    string csv = Path.Combine(j.OutSub, "图纸目录.csv");
                    if (!File.Exists(dwgPdf)) continue;
                    PdfSharp.Pdf.PdfDocument src = PdfSharp.Pdf.IO.PdfReader.Open(
                        dwgPdf, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
                    opened.Add(src);
                    PdfSharp.Pdf.PdfOutline grp = null;
                    List<string> titles = ReadCsvTitles(csv, src.Pages.Count);
                    for (int i = 0; i < src.Pages.Count; i++)
                    {
                        PdfSharp.Pdf.PdfPage pg = outDoc.AddPage(src.Pages[i]);
                        if (grp == null) grp = outDoc.Outlines.Add(j.Name, pg, true);   // 一级书签落在该 DWG 首页
                        string title = i < titles.Count ? titles[i] : "第" + (i + 1) + "页";
                        grp.Outlines.Add(title, pg, true);
                    }
                    added++;
                }
                if (added == 0) { error = "无可合并成品"; return false; }
                outDoc.Save(mergedPath);
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally
            {
                foreach (PdfSharp.Pdf.PdfDocument d in opened) { try { d.Close(); } catch { } }
                if (outDoc != null) { try { outDoc.Close(); } catch { } }
            }
        }

        // 从图纸目录.csv 取 OK 页的 "图号_图名"（顺序=出图顺序）
        static List<string> ReadCsvTitles(string csv, int pageCount)
        {
            List<string> titles = new List<string>();
            try
            {
                if (!File.Exists(csv)) return titles;
                string[] lines = File.ReadAllLines(csv, Encoding.UTF8);
                for (int i = 1; i < lines.Length; i++)   // 跳表头
                {
                    string[] f = SplitCsvLine(lines[i]);
                    if (f.Length >= 7 && f[6] == "OK")
                    {
                        string t = (f[2] + "_" + f[3]).Trim('_');
                        if (t.Length == 0) t = f[1];
                        titles.Add(t);
                    }
                }
            }
            catch { }
            return titles;
        }

        static string[] SplitCsvLine(string line)
        {
            List<string> fields = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool inQ = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQ)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else inQ = false;
                    }
                    else cur.Append(c);
                }
                else if (c == '"') inQ = true;
                else if (c == ',') { fields.Add(cur.ToString()); cur.Length = 0; }
                else cur.Append(c);
            }
            fields.Add(cur.ToString());
            return fields.ToArray();
        }

        // ---------- accoreconsole 探测：注册表 AcadLocation → 常见路径 ----------
        static string FindAcad()
        {
            try
            {
                foreach (string hive in new string[] { "SOFTWARE\\Autodesk\\AutoCAD" })
                {
                    foreach (Microsoft.Win32.RegistryKey root in new Microsoft.Win32.RegistryKey[] {
                        Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                    {
                        using (Microsoft.Win32.RegistryKey r = root.OpenSubKey(hive))
                        {
                            if (r == null) continue;
                            foreach (string rel in r.GetSubKeyNames())
                            {
                                using (Microsoft.Win32.RegistryKey rk = r.OpenSubKey(rel))
                                {
                                    if (rk == null) continue;
                                    foreach (string prod in rk.GetSubKeyNames())
                                    {
                                        using (Microsoft.Win32.RegistryKey k = rk.OpenSubKey(prod))
                                        {
                                            if (k == null) continue;
                                            string loc = k.GetValue("AcadLocation") as string;
                                            if (!string.IsNullOrEmpty(loc))
                                            {
                                                string exe = Path.Combine(loc, "accoreconsole.exe");
                                                if (File.Exists(exe)) return exe;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            try
            {
                foreach (string dir in Directory.GetDirectories("C:\\Program Files\\Autodesk", "AutoCAD*"))
                {
                    string exe = Path.Combine(dir, "accoreconsole.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch { }
            return null;
        }

        static string GetExePath()
        {
            return System.Reflection.Assembly.GetExecutingAssembly().Location;
        }
    }
}
