# BPPlot uninstaller: remove demand-load registry keys + files.
$ErrorActionPreference = 'Continue'
Write-Output "1/2 移除按需加载注册表 ..."
$root = 'HKCU:\Software\Autodesk\AutoCAD'
if (Test-Path $root) {
  foreach ($rel in Get-ChildItem $root) {
    foreach ($prod in Get-ChildItem $rel.PSPath) {
      $appKey = $prod.PSPath + '\Applications\BPPlot'
      if (Test-Path $appKey) { Remove-Item $appKey -Recurse -Force; Write-Output ("  removed " + $prod.PSChildName) }
    }
  }
}
Write-Output "2/2 删除程序文件 ..."
Remove-Item "$env:APPDATA\BPPlot\bin" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "$env:APPDATA\BPPlot\BPPlot.cui" -Force -ErrorAction SilentlyContinue
Remove-Item "$env:APPDATA\Autodesk\ApplicationPlugins\BPPlot.bundle" -Recurse -Force -ErrorAction SilentlyContinue
Write-Output "卸载完成。重启 AutoCAD 后生效（配置文件 %APPDATA%\BPPlot\config.json 保留）。"
Write-Output "提示: 菜单「BP-批量打印」是 AutoCAD 部分菜单（持久化），本脚本无法删除；"
Write-Output "      如需移除菜单，请在 AutoCAD 命令行执行 CUIUNLOAD 卸载 BPPlot 组，"
Write-Output "      或在菜单栏空白处右键删除该菜单。"
