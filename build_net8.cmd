@echo off
rem Build BPPlot-net8.dll (P7; AutoCAD 2025-2027 product)
rem Requirements on this machine (dev box does NOT have them; run on a release box):
rem   1. .NET 8 SDK
rem   2. ObjectARX 2025 SDK + env var ARX2025 = SDK inc dir
rem Output: bin\Release\net8.0-windows\BPPlot.dll (with PdfSharp 6.x)
where dotnet >nul 2>nul
if errorlevel 1 (
  echo [SKIP] dotnet SDK not found - net8 product cannot be built here
  exit /b 1
)
if "%ARX2025%"=="" (
  echo [SKIP] env var ARX2025 not set - point it to ObjectARX 2025 SDK inc dir
  exit /b 1
)
dotnet build "%~dp0BPPlot-net8.csproj" -c Release
exit /b %ERRORLEVEL%
