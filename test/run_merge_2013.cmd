@echo off
set "BPPLOT_MERGE=1"
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\fixtest_merge_2013.scr" > "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\merge_2013.log" 2>&1
exit /b 0
