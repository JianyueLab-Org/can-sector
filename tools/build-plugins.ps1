# 编译扇区插件，放进每个配置包的 CanPlugins\<插件>\（客户端载入配置包后从这里加载）。
#   pwsh tools/build-plugins.ps1                      # 用同级仓库 can-controller-client 的 Debug 输出编译
#   pwsh tools/build-plugins.ps1 -ClientDir <目录>    # 指定客户端输出目录（含 RadarClient.dll、vatSys.dll）
#   pwsh tools/build-plugins.ps1 -Package 2612.1      # 另外打包 dist/can-sector-2612.1.zip（Profiles 整个目录，含插件，不含说明文档）
# 发布：版本为 <AIRAC 周期>.<序号>，标签 v2612.1，附件用打包出的文件名（can-api 按 can-sector-<版本>.zip 查找）。
param(
    [string]$ClientDir = "",
    [string]$Configuration = "Release",
    [ValidatePattern('^(\d{4}\.\d+)?$')][string]$Package = ""
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$plugins = Get-ChildItem (Join-Path $root "plugins") -Directory | Where-Object { Test-Path (Join-Path $_.FullName "plugin.json") }
$profiles = Get-ChildItem (Join-Path $root "Profiles") -Directory | Where-Object { Test-Path (Join-Path $_.FullName "Profile.xml") }
$stage = Join-Path $root "plugins\bin"

$props = @("-c", $Configuration, "-p:EnableSourceLink=false")
if ($ClientDir) { $props += "-p:CanClientDir=$((Resolve-Path $ClientDir).Path.TrimEnd('\'))\" }

foreach ($p in $plugins) {
    $out = Join-Path $stage $p.Name
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet build (Join-Path $p.FullName "$($p.Name).csproj") @props -o $out
    if ($LASTEXITCODE -ne 0) { throw "编译失败：$($p.Name)" }
    Get-ChildItem $out -Filter *.pdb | Remove-Item
}

foreach ($fir in $profiles) {
    $target = Join-Path $fir.FullName "CanPlugins"
    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    foreach ($p in $plugins) {
        $dest = Join-Path $target $p.Name
        New-Item -ItemType Directory -Force $dest | Out-Null
        Copy-Item (Join-Path $stage "$($p.Name)\*") $dest -Recurse
    }
}
Write-Host "插件 $($plugins.Count) 个，已放进 $($profiles.Count) 个配置包的 CanPlugins"

if ($Package) {
    $dist = Join-Path $root "dist"
    New-Item -ItemType Directory -Force $dist | Out-Null
    $zip = Join-Path $dist "can-sector-$Package.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::Open($zip, "Create")
    try {
        foreach ($f in $profiles | Get-ChildItem -Recurse -File | Where-Object Name -ne "README.md") {
            $entry = [System.IO.Path]::GetRelativePath($root, $f.FullName).Replace("\", "/")
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, "Optimal")
        }
    }
    finally { $archive.Dispose() }
    Write-Host "已打包 $zip"
}
