@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
call batch\runall.bat "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\gen03" "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\test\gen03_out" 100 "D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\BPPlot.dll"
exit /b %ERRORLEVEL%
