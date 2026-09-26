@echo off
rem usage: run_case.cmd <dwg> <scr> <log>
"D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "%~1" /s "%~2" > "%~3" 2>&1
exit /b %ERRORLEVEL%
