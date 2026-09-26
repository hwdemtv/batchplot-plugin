@echo off
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\gen20.scr" > "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\gen20.log" 2>&1
exit /b %ERRORLEVEL%
