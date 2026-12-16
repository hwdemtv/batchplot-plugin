# BPPlot 串行批打 v1（M6）—— runall.bat 的实现体
# 逐 DWG 调 accoreconsole（串行；并行/试跑/全局合并见 BpBatch.exe），逐文件日志 + 失败清单.txt
# 失败判定：无状态文件（进程崩溃）或状态文件 FAIL>0（部分页失败）——状态行由插件
# PlotRunner 在 BPPLOT_STATUS_FILE 指定的文件中写出（DWG=..\tOK=..\tFAIL=..）
param(
    [Parameter(Mandatory = $true)][string]$DwgDir,
    [string]$Out,
    [int]$Scale = 100,
    [string]$Acad,
    [string]$Plugin,
    [string]$Format = 'pdf'
)
$ErrorActionPreference = 'Continue'
$sw = [System.Diagnostics.Stopwatch]::StartNew()

if (-not $Out) { $Out = Join-Path $DwgDir 'BP_OUT' }
$logDir  = Join-Path $Out '_logs'
$tmpDir  = Join-Path $Out '_tmp'
New-Item -ItemType Directory -Force -Path $Out, $logDir, $tmpDir | Out-Null

# ---------- 插件路径：参数 → 安装器路径 → 仓库根 ----------
if (-not ($Plugin -and (Test-Path $Plugin))) {
    $installed = Join-Path $env:APPDATA 'BPPlot\bin\BPPlot.dll'
    if (Test-Path $installed) { $Plugin = $installed }
    else {
        $local = Join-Path (Split-Path -Parent $PSScriptRoot) 'BPPlot.dll'
        if (Test-Path $local) { $Plugin = $local }
    }
}
if (-not ($Plugin -and (Test-Path $Plugin))) { Write-Output "未找到 BPPlot.dll（安装后重试，或用 -Plugin 指定）"; exit 1 }

# ---------- accoreconsole：参数 → 注册表 AcadLocation → 常见路径 ----------
if (-not ($Acad -and (Test-Path $Acad))) {
    $roots = 'HKLM:\SOFTWARE\Autodesk\AutoCAD', 'HKCU:\SOFTWARE\Autodesk\AutoCAD'
    foreach ($r in $roots) {
        if (-not (Test-Path $r)) { continue }
        foreach ($rel in Get-ChildItem $r -ErrorAction SilentlyContinue) {
            foreach ($prod in Get-ChildItem $rel.PSPath -ErrorAction SilentlyContinue) {
                $loc = (Get-ItemProperty $prod.PSPath -ErrorAction SilentlyContinue).AcadLocation
                if ($loc) {
                    $exe = Join-Path $loc 'accoreconsole.exe'
                    if (Test-Path $exe) { $Acad = $exe; break }
                }
            }
            if ($Acad) { break }
        }
        if ($Acad) { break }
    }
}
if (-not ($Acad -and (Test-Path $Acad))) {
    $Acad = Get-ChildItem 'C:\Program Files\Autodesk', 'D:\Program Files', 'C:\Program Files' -Filter 'accoreconsole.exe' -Recurse -Depth 3 -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not ($Acad -and (Test-Path $Acad))) { Write-Output '未找到 accoreconsole.exe，请用 -Acad 指定全路径'; exit 1 }

# ---------- 逐 DWG 串行批打 ----------
$dwgs = Get-ChildItem -Path (Join-Path $DwgDir '*.dwg') -File
if ($dwgs.Count -eq 0) { Write-Output "$DwgDir 内没有 DWG"; exit 1 }
$failList = Join-Path $Out '失败清单.txt'
Remove-Item $failList -ErrorAction SilentlyContinue
$total = 0; $ok = 0; $fail = 0
foreach ($dwg in $dwgs) {
    $total++
    $name = $dwg.BaseName
    $outSub = Join-Path $Out $name
    New-Item -ItemType Directory -Force -Path $outSub | Out-Null
    Write-Output ("[{0}] ({1}/{2}) {3} ..." -f (Get-Date -Format 'HH:mm:ss'), $total, $dwgs.Count, $name)

    $scr = Join-Path $tmpDir ('bpplot_' + $name + '.scr')
    $u2  = ($outSub -replace '\\', '/')
    $dll = ($Plugin  -replace '\\', '/')
    # 脚本按系统 ANSI 代码页写出（accoreconsole 按 ANSI 读 .scr）：ASCII 会把中文路径写成 ?（实测报
    # "路径中具有非法字符"），UTF-8 会被读成乱码目录。尾部恢复改过的系统变量（accoreconsole 退出时
    # 会把 secureload/filedia 等 profile 变量持久化到 HKCU，GUI 共用，不恢复等于长期替用户改配置）
    @(
        '(setq bp_fd (getvar "filedia") bp_sl (getvar "secureload"))'
        '(setvar "filedia" 0)'
        '(setvar "secureload" 0)'
        "(setvar `"users1`" `"$Scale`")"
        "(setvar `"users5`" `"$Format`")"
        "(setvar `"users2`" `"$u2`")"
        "(command `"_.netload`" `"$dll`")"
        '(setvar "users1" "")'
        '(setvar "users5" "")'
        '(setvar "users2" "")'
        '(setvar "filedia" bp_fd)'
        '(setvar "secureload" bp_sl)'
        '_.quit _y'
    ) | Set-Content -Path $scr -Encoding Default

    $stf = Join-Path $tmpDir ($name + '.status')
    Remove-Item $stf -ErrorAction SilentlyContinue
    $env:BPPLOT_STATUS_FILE = $stf
    $log = Join-Path $logDir ($name + '.log')
    & $Acad /i $dwg.FullName /s $scr > $log 2>&1
    $rc = $LASTEXITCODE
    Remove-Item Env:\BPPLOT_STATUS_FILE -ErrorAction SilentlyContinue

    $reason = $null
    if (-not (Test-Path $stf)) { $reason = "进程异常退出 (exit $rc)，无状态输出" }
    else {
        $line = Get-Content $stf -First 1
        if ($line -match 'FAIL=(\d+)' -and [int]$Matches[1] -gt 0) { $reason = "有失败页（$($Matches[1]) 页 FAIL，详见 _logs/$name.log）" }
        elseif ($line -match 'OK=(\d+)' -and [int]$Matches[1] -eq 0) { $reason = '出图 0 页（未识别到图框或全部跳过）' }
    }
    if ($reason) { $fail++; Add-Content -Path $failList -Value "$name`t$reason" -Encoding UTF8; Write-Output "  [失败] $reason" }
    else { $ok++; Write-Output "  [成功] $name" }
}
Remove-Item $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
$sw.Stop()
Write-Output ''
Write-Output ("===== 批打完成: 共 {0}，成功 {1}，失败 {2}，用时 {3:hh\:mm\:ss}，输出 {4} =====" -f $total, $ok, $fail, $sw.Elapsed, $Out)
if (Test-Path $failList) { Write-Output "失败清单: $failList" }
if ($fail -gt 0) { exit 2 } else { exit 0 }
