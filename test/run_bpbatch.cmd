@echo off
cd /d C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin
batch\BpBatch\BpBatch.exe test\gen20 /out test\gen20_out /parallel 2 /sample 2 /merge /plugin "C:\Users\hwdem\.zcode\workspace\default\batchplot-plugin\BPPlot.dll"
exit /b %ERRORLEVEL%
