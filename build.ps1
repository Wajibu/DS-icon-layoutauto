#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
if (-not $root) { $root = Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $OutputDir) { $OutputDir = Join-Path $root '_build' }

$candidates = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
$csc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) {
    throw '未找到 .NET Framework 4.x 的 csc.exe（需要 Windows 自带 .NET Framework 4.x）。'
}

if (-not (Test-Path -LiteralPath $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

$src = Join-Path $root 'src'

& $csc /nologo /codepage:65001 /target:exe /platform:anycpu /optimize+ `
    "/out:$(Join-Path $OutputDir '桌面图标布局.exe')" `
    /r:System.dll `
    (Join-Path $src 'IconLayout.cs') (Join-Path $src 'Diagnostics.cs')
if ($LASTEXITCODE -ne 0) { throw "编译 桌面图标布局.exe 失败（退出码 $LASTEXITCODE）" }

& $csc /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ `
    "/out:$(Join-Path $OutputDir '一键重启资源管理器.exe')" `
    /r:System.dll /r:System.Windows.Forms.dll `
    (Join-Path $src 'RestartExplorer.cs')
if ($LASTEXITCODE -ne 0) { throw "编译 一键重启资源管理器.exe 失败（退出码 $LASTEXITCODE）" }

Write-Host "构建完成，输出目录：$OutputDir"
Get-ChildItem -LiteralPath $OutputDir -Filter '*.exe' | Select-Object Name, Length
