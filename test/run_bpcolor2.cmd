@echo off
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\bpcolor_test.scr" /loadmodule "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\BPPlot.dll" > "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\bpcolor_test.log" 2>&1
exit /b 0
