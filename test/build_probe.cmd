@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
set "BPPLOT_UNIT_OUT=C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:library /out:test\probe_media.dll /r:BPPlot.dll /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\acdbmgd.dll" /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\acmgd.dll" /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoremgd.dll" /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\AcCui.dll" /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\Autodesk.AutoCAD.Interop.dll" /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\Autodesk.AutoCAD.Interop.Common.dll" /r:System.Windows.Forms.dll /r:System.Drawing.dll test\probe_media.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
copy /y BPPlot.dll test\ >nul
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\probe_media.scr" > test\probe_media_run.log 2>&1
type test\media_probe.txt
exit /b %ERRORLEVEL%
