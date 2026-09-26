@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
set "BPPLOT_UNIT_OUT=C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test"
set "BPPLOT_BISECT=v11"
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\probe_bisect.scr" > test\bisect_v11.log 2>&1
exit /b 0
