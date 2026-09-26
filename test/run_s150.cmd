@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
rm /q 2>nul
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\test_dwg.dwg" /s "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\scaletest150.scr" > test\p0_s150.log 2>&1
exit /b %ERRORLEVEL%
