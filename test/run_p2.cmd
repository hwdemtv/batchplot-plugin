@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
set BASE=C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
for %%f in (dwf jpg png eps) do (
  if exist "%BASE%\test\out_p2_%%f" rmdir /s /q "%BASE%\test\out_p2_%%f"
  "D:\Program Files\AutoCAD 2023\AutoCAD 2023\accoreconsole.exe" /i "%BASE%\test\test_dwg.dwg" /s "%BASE%\test\p2_%%f.scr" > "%BASE%\test\p2_%%f.log" 2>&1
)
exit /b 0
