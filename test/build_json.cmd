@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /out:test\json_unit.exe /r:BPPlot.dll test\json_unit.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
copy /y BPPlot.dll test\ >nul
test\json_unit.exe
exit /b %ERRORLEVEL%
