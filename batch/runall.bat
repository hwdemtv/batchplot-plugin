@echo off
rem ===== BPPlot serial batch plot (M6 v1) =====
rem Usage: runall.bat ^<DWG_dir^> [out_dir] [scale] [accoreconsole_full_path]
rem   out_dir default: ^<DWG_dir^>\BP_OUT  (one sub-dir per DWG)
rem   scale  default: 100 (USERS1; per-frame attribute scale still wins)
rem   plugin default: %%APPDATA%%\BPPlot\bin\BPPlot.dll (installer path), falls back to repo BPPlot.dll
rem   5th arg (optional): BPPlot.dll full path override
if "%~1"=="" (
  echo Usage: runall.bat ^<DWG_dir^> [out_dir] [scale] [accoreconsole_full_path] [BPPlot.dll_full_path]
  exit /b 1
)
where powershell >nul 2>nul
if errorlevel 1 (
  echo powershell not found
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0runall.ps1" -DwgDir "%~f1" -Out "%~f2" -Scale "%~3" -Acad "%~f4" -Plugin "%~f5"
exit /b %ERRORLEVEL%
