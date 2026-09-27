@echo off
rem Build BPPlot-net8.dll (P7; AutoCAD 2025-2027 product)
rem Requirements:
rem   1. .NET 8 SDK - installed at C:\dotnet (zip layout) or on PATH
rem   2. ObjectARX 2025 SDK + env var ARX2025 = SDK inc dir (contains acmgd.dll)
rem Output: bin\Release\net8.0-windows\BPPlot.dll (with PdfSharp 6.x)
setlocal
set "DOTNET=C:\dotnet\dotnet.exe"
if not exist "%DOTNET%" set "DOTNET=dotnet"
if not exist "C:\dotnet\dotnet.exe" where dotnet >nul 2>nul
if not exist "%DOTNET%" if errorlevel 1 (
  echo [SKIP] .NET 8 SDK not found - install zip to C:\dotnet or machine-wide
  exit /b 1
)
if "%ARX2025%"=="" (
  echo [SKIP] env var ARX2025 not set - point it to ObjectARX 2025 SDK inc dir
  exit /b 1
)
"%DOTNET%" build "%~dp0BPPlot-net8.csproj" -c Release
exit /b %ERRORLEVEL%
