@echo off
rem Build BPPlot-2013.dll (P7 baseline: AutoCAD 2013-2024 forward-compatible product)
rem References ObjectARX 2013 SDK (C:\ObjectARX 2013) so the binary loads on 2013+.
rem COM interop PIAs come from the 2013 SDK; PdfSharp stays 1.x (libs).
setlocal
set SDK13=C:\ObjectARX 2013\inc
set PIA13=C:\ObjectARX 2013\inc-x64
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 /target:library /optimize+ /warn:4 /out:"%~dp0BPPlot-2013.dll" /r:"%SDK13%\AcMgd.dll" /r:"%SDK13%\AcDbMgd.dll" /r:"%SDK13%\AcCoreMgd.dll" /r:"%SDK13%\AcCui.dll" /r:"%PIA13%\Autodesk.AutoCAD.Interop.dll" /r:"%PIA13%\Autodesk.AutoCAD.Interop.Common.dll" /r:"%~dp0libs\PdfSharp.dll" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%~dp0src\BPPlot.cs" "%~dp0src\Config.cs" "%~dp0src\FrameInfo.cs" "%~dp0src\FrameCollector.cs" "%~dp0src\FrameTemplate.cs" "%~dp0src\PageBuilder.cs" "%~dp0src\PlotRunner.cs" "%~dp0src\FormatProfiles.cs" "%~dp0src\PdfCrop.cs" "%~dp0src\PdfMerge.cs" "%~dp0src\SheetIndex.cs" "%~dp0src\PreviewPane.cs" "%~dp0src\BpForm.cs" "%~dp0src\BpMenu.cs" "%~dp0src\AssemblyInfo.cs"
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)
echo BUILD OK: %~dp0BPPlot-2013.dll
