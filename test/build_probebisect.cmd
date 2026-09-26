@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
set "BPPLOT_UNIT_OUT=C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test"
set "ACAD=D:\Program Files\AutoCAD 2023\AutoCAD 2023"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:library /out:test\probe_bisect.dll /r:BPPlot.dll /r:"%ACAD%\acdbmgd.dll" /r:"%ACAD%\acmgd.dll" /r:"%ACAD%\accoremgd.dll" test\probe_bisect.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
copy /y BPPlot.dll test\ >nul
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\probe_bisect.scr" > test\probe_bisect_run.log 2>&1
type test\bisect_probe.txt
exit /b %ERRORLEVEL%
