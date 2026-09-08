<#
.SYNOPSIS
  构建 GeneralFilterForACAD 并打包为 AutoCAD Application Bundle，可选自动安装到
  AutoCAD 的 ApplicationPlugins 目录，实现开机自动加载。

.DESCRIPTION
  1. (重新)编译项目（多目标框架 net35/net40/net45/net48）。项目的 CopyToBundle
     MSBuild 目标会自动生成 GeneralFilterForACAD.bundle/。
  2. 校验清单 GeneralFilterForACAD.bundle/PackageContents.xml 是否存在。
  3. 将整个 bundle 打成 dist/GeneralFilterForACAD.bundle.zip。
  4. -Install 时，把 GeneralFilterForACAD.bundle 复制到 AutoCAD 官方扫描的
     ApplicationPlugins 目录。

  部署到 AutoCAD 的两种方式：
    - 手动：把 GeneralFilterForACAD.bundle 文件夹复制到
         %ProgramFiles%\Autodesk\ApplicationPlugins\        （所有用户，需管理员）
         %ProgramData%\Autodesk\ApplicationPlugins\         （所有用户，需管理员）
         或 %AppData%\Autodesk\ApplicationPlugins\          （当前用户，无需管理员）
    - 脚本：.\build-installer.ps1 -Install
  之后重启 AutoCAD 即自动加载，无需 NETLOAD / 启动组 / 注册表。

.PARAMETER Configuration
  编译配置：Debug（默认）或 Release。

.PARAMETER OutputDir
  产物输出目录（默认 <repo>\dist）。

.PARAMETER SkipBuild
  跳过编译，仅重新打包现有 bundle。

.PARAMETER Install
  同时把 bundle 复制到 AutoCAD ApplicationPlugins 目录。

.PARAMETER OpenOutput
  完成后在资源管理器中打开输出目录。

.EXAMPLE
  .\build-installer.ps1                         # 编译 + 打包 zip
  .\build-installer.ps1 -Configuration Release
  .\build-installer.ps1 -Install                # 编译 + 打包 + 部署到 AutoCAD
  .\build-installer.ps1 -SkipBuild              # 仅重新打包
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    [string]$OutputDir = '',
    [switch]$SkipBuild,
    [switch]$Install,
    [switch]$OpenOutput
)

$ErrorActionPreference = 'Stop'
$repoRoot = $PSScriptRoot
$proj     = Join-Path $repoRoot 'GeneralFilterForACAD.csproj'
$bundle   = Join-Path $repoRoot 'GeneralFilterForACAD.bundle'
$manifest = Join-Path $bundle 'PackageContents.xml'
if (-not $OutputDir) { $OutputDir = Join-Path $repoRoot 'dist' }
$zip = Join-Path $OutputDir 'GeneralFilterForACAD.bundle.zip'

Write-Host '===== GeneralFilterForACAD 打包 =====' -ForegroundColor Cyan
Write-Host "  bundle : $bundle"
Write-Host "  output : $OutputDir"

# ---------------- 1. build ----------------
if ($SkipBuild) {
    Write-Host '  [skip] 编译（使用现有输出）' -ForegroundColor Yellow
}
else {
    Write-Host '==> 编译项目（net35/net40/net45/net48）...'
    & dotnet build $proj -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw '编译失败 — 中止打包。' }
}

# ---------------- 2. sanity check ----------------
if (-not (Test-Path $manifest)) {
    throw "Bundle 清单不存在：$manifest`n请先编译项目（CopyToBundle 目标会生成它）。"
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

# 插件版本取自生成的程序集（与 csproj 中 <Version> 对应）
$dllPath = Join-Path $bundle 'Contents\net48\GeneralFilterForACAD.dll'
$version = '1.0.0'
if (Test-Path $dllPath) {
    $version = [System.Reflection.AssemblyName]::GetAssemblyName($dllPath).Version.ToString()
}
Write-Host "  version: $version"

# ---------------- 3. zip the bundle ----------------
if (Test-Path $zip) { Remove-Item $zip -Force }
Write-Host '==> 打包 bundle 为 zip ...'
Compress-Archive -Path $bundle -DestinationPath $zip -CompressionLevel Optimal
$kb = [math]::Round((Get-Item $zip).Length / 1KB)
Write-Host "  zip -> $zip ($kb KB)" -ForegroundColor Green

# ---------------- 4. optional auto-install ----------------
if ($Install) {
    Write-Host '==> 安装到 AutoCAD ApplicationPlugins 目录 ...'
    $installCandidates = @(
        (Join-Path ${env:ProgramFiles} 'Autodesk\ApplicationPlugins'),
        (Join-Path ${env:ProgramData} 'Autodesk\ApplicationPlugins'),
        (Join-Path ${env:APPDATA} 'Autodesk\ApplicationPlugins')
    ) | Where-Object { $_ }

    $installed = $false
    foreach ($pluginDir in $installCandidates) {
        try {
            New-Item -ItemType Directory -Force -Path $pluginDir -ErrorAction Stop | Out-Null
            $dest = Join-Path $pluginDir 'GeneralFilterForACAD.bundle'
            if (Test-Path $dest) { Remove-Item $dest -Recurse -Force -ErrorAction Stop }
            Copy-Item -Path $bundle -Destination $dest -Recurse -ErrorAction Stop
            Write-Host "  已安装 -> $dest" -ForegroundColor Green
            $installed = $true
            break
        }
        catch {
            Write-Warning "无法写入 $pluginDir：$($_.Exception.Message)"
        }
    }

    if (-not $installed) {
        throw '无法写入任何 AutoCAD ApplicationPlugins 目录 — 请手动复制 bundle。'
    }
    Write-Host '  请重启 AutoCAD 以自动加载。' -ForegroundColor Yellow
}

# ---------------- 5. summary ----------------
Write-Host ''
Write-Host '===== 完成 =====' -ForegroundColor Cyan
Write-Host "  Bundle 目录 : $bundle   (复制到 ApplicationPlugins 目录即可自动加载)"
Write-Host "  Bundle zip  : $zip      (手动：解压到 AutoCAD 的 ApplicationPlugins 目录)"
Write-Host '  部署位置    : %ProgramFiles%\Autodesk\ApplicationPlugins\  (所有用户，需管理员)'
Write-Host '                或 %ProgramData%\Autodesk\ApplicationPlugins\   (所有用户，需管理员)'
Write-Host '                或 %AppData%\Autodesk\ApplicationPlugins\     (当前用户，无需管理员)'

if ($OpenOutput -and (Test-Path $OutputDir)) { Start-Process explorer.exe $OutputDir }
