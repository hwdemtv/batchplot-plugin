@echo off
rem Build BpBatch.exe (M6 parallel batch orchestrator; standalone, no AutoCAD deps, PdfSharp only)
setlocal
cd /d "%~dp0.."
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:exe /optimize+ /warn:4 /out:batch\BpBatch\BpBatch.exe /r:"%~dp0..\libs\PdfSharp.dll" "%~dp0..\batch\BpBatch\BpBatch.cs"
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)
copy /y "%~dp0..\libs\PdfSharp.dll" "%~dp0BpBatch\" >nul
echo BUILD OK: batch\BpBatch\BpBatch.exe
