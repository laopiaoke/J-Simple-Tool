#Requires -Version 5.1
<#
把某个 tag 的发布产物收拢到 Releases：判定产品 → 校验产物 → 记 SHA256 → 上传资产。

流水线里由 `.github/workflows/build.yml` 的 release job 调用，本地也能跑一次干跑
（GH_TOKEN 没设就只做校验与记哈希，不碰远端）。

    .\scripts\release-tag.ps1 -Tag v0.3 -Product v2 -DryRun
    .\scripts\release-tag.ps1 -Tag v0.3 -Product v2

产品必须是 product-for-tag.ps1 判出来的那个，这里不重新猜——猜两遍就会有两套答案。
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Tag,

    [Parameter(Mandatory)]
    [ValidateSet('v1', 'v2')]
    [string] $Product,

    # 干跑：只校验产物与记哈希，不建 Release、不上传
    [switch] $DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$outV1 = Join-Path $repo '发布'
$outV2 = Join-Path $repo '发布/v2'

# ---- 1. 校验产物并记 SHA256 ----
if ($Product -eq 'v1') {
    $files = @(Get-ChildItem -Path $outV1 -Filter *.zip -File)
    if ($files.Count -ne 2) { throw "应产出 2 个 zip，实际 $($files.Count)" }
    $sums = Join-Path $outV1 'SHA256SUMS.txt'
    if (Test-Path -LiteralPath $sums) { Remove-Item -LiteralPath $sums -Force }
    foreach ($f in $files) {
        $hash = (Get-FileHash $f.FullName -Algorithm SHA256).Hash
        $mb = '{0:N2}' -f ($f.Length / 1MB)
        Write-Host "$($f.Name)  $mb MB  sha256=$hash"
        "$hash  $($f.Name)" | Out-File -FilePath $sums -Append -Encoding ascii
    }
}
else {
    # 「打包不完整导致用户打不开」必须在这里挡住，不能等下载完双击没反应才反过来说
    $dirs = @(Get-ChildItem -Path $outV2 -Directory)
    if ($dirs.Count -ne 1) { throw "应产出一个目录，实际 $($dirs.Count)" }
    $exe = Join-Path $dirs[0].FullName 'JSimpleTool.exe'
    if (-not (Test-Path -LiteralPath $exe)) { throw "包里没有 JSimpleTool.exe：$($dirs[0].FullName)" }
    $guide = Join-Path $dirs[0].FullName '怎么用.txt'
    if (-not (Test-Path -LiteralPath $guide)) { throw "包里没有 怎么用.txt" }

    $zips = @(Get-ChildItem -Path $outV2 -Filter *.zip -File)
    if ($zips.Count -ne 1) { throw "应产出一个 zip，实际 $($zips.Count)" }
    $sums = Join-Path $outV2 'SHA256SUMS.txt'
    if (Test-Path -LiteralPath $sums) { Remove-Item -LiteralPath $sums -Force }
    foreach ($f in $zips) {
        $hash = (Get-FileHash $f.FullName -Algorithm SHA256).Hash
        $mb = '{0:N2}' -f ($f.Length / 1MB)
        $exeMb = '{0:N1}' -f ((Get-Item $exe).Length / 1MB)
        Write-Host "$($f.Name)  $mb MB  sha256=$hash"
        Write-Host "目录 $($dirs[0].Name)：exe $exeMb MB，怎么用.txt $((Get-Item $guide).Length) 字节"
        "$hash  $($f.Name)" | Out-File -FilePath $sums -Append -Encoding ascii
    }
}

if ($DryRun) {
    Write-Host '干跑结束：产物校验通过，没有碰远端。'
    return
}

if ([string]::IsNullOrWhiteSpace($env:GH_TOKEN)) { throw 'GH_TOKEN 没设：建 Release 与上传都需要它' }

# ---- 2. 建 Release ----
# RUNNER_TEMP 只在 Actions 里有；本地跑要用 TEMP。先判空再拼，StrictMode 下 Join-Path 拿到 null 会直接抛
$tempRoot = $env:RUNNER_TEMP
if ([string]::IsNullOrWhiteSpace($tempRoot)) { $tempRoot = $env:TEMP }
$notes = Join-Path $tempRoot ("notes-$Tag.md")

# 发布说明来自 RELEASE_NOTES.md 的同名小节，不另写一份
& (Join-Path $PSScriptRoot 'release-notes.ps1') -Version $Tag -Out $notes
$title = (& (Join-Path $PSScriptRoot 'release-notes.ps1') -Version $Tag -TitleOnly).Trim()

# 资产清单按产品走：v1 是 portable + runtime-dependent 两个 zip，v2 只有一个自包含 zip
if ($Product -eq 'v1') {
    $zips = @(Get-ChildItem -Path $outV1 -Filter *.zip -File)
    $portable = ($zips | Where-Object { $_.Name -like '*portable*' }).FullName
    $dep = ($zips | Where-Object { $_.Name -like '*runtime-dependent*' }).FullName
    $assets = @("$portable#免安装便携版（自带运行时，推荐）", "$dep#需 .NET 8 运行时")
}
else {
    $zip = (Get-ChildItem -Path $outV2 -Filter *.zip -File | Select-Object -First 1).FullName
    if (-not $zip) { throw '发布\v2 下没有 zip' }
    $assets = @("$zip#自包含单文件（不用装 .NET，解开双击 JSimpleTool.exe）")
}

$ghArgs = @('release', 'create', $Tag, '--title', $title, '--notes-file', $notes)
if ($Tag -like '*-*') { $ghArgs += '--prerelease' } else { $ghArgs += '--latest' }

# 变量特意不叫 $args：那是 PowerShell 的自动变量，在脚本作用域里赋值可能被静默忽略
gh @ghArgs
if ($LASTEXITCODE -ne 0) { Write-Host 'Release 可能已存在，改为覆盖资产' }

gh release upload $Tag @assets --clobber
if ($LASTEXITCODE -ne 0) { throw '上传 Release 资产失败' }
Write-Host "已发布：https://github.com/$env:GITHUB_REPOSITORY/releases/tag/$Tag"
