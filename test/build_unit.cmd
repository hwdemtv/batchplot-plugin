@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
set "BPPLOT_UNIT_OUT=C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:library /out:test\p0_unit.dll /r:BPPlot.dll /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\acdbmgd.dll" /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\acmgd.dll" /r:"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoremgd.dll" test\p0_unit.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
copy /y BPPlot.dll test\ >nul
echo UNIT BUILD OK
del test\p0_unit_result.txt 2>nul
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\p0_unit.scr" > test\p0_unit_run.log 2>&1
type test\p0_unit_result.txt
findstr /C:"ALL PASS" test\p0_unit_result.txt >nul
exit /b %ERRORLEVEL%
