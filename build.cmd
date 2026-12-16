@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set ACAD=D:\Program Files\AutoCAD 2023\AutoCAD 2023
"%CSC%" /nologo /codepage:65001 /target:library /optimize+ /warn:4 /out:"%~dp0BPPlot.dll" /r:"%ACAD%\acmgd.dll" /r:"%ACAD%\acdbmgd.dll" /r:"%ACAD%\accoremgd.dll" /r:"%ACAD%\AcCui.dll" /r:"%ACAD%\Autodesk.AutoCAD.Interop.dll" /r:"%ACAD%\Autodesk.AutoCAD.Interop.Common.dll" /r:"%~dp0libs\PdfSharp.dll" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%~dp0src\BPPlot.cs" "%~dp0src\Config.cs" "%~dp0src\FrameInfo.cs" "%~dp0src\FrameCollector.cs" "%~dp0src\FrameTemplate.cs" "%~dp0src\PageBuilder.cs" "%~dp0src\PlotRunner.cs" "%~dp0src\FormatProfiles.cs" "%~dp0src\PdfCrop.cs" "%~dp0src\PdfMerge.cs" "%~dp0src\SheetIndex.cs" "%~dp0src\PreviewPane.cs" "%~dp0src\BpForm.cs" "%~dp0src\BpMenu.cs" "%~dp0src\AssemblyInfo.cs"
if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)
echo BUILD OK: %~dp0BPPlot.dll
