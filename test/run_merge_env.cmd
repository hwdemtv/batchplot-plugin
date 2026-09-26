@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
set "BPPLOT_MERGE=1"
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\fixtest_merge.scr" > test\p0_merge_env.log 2>&1
exit /b %ERRORLEVEL%
