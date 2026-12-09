#Requires -Version 5.1
<#
仓库里住着两个产品，tag 发版时必须先弄清这个 tag 是谁的：

    v1 = 一条龙管家 / Dragon Butler，`Dragon Butler/Dragon Butler.csproj`，1.x
    v2 = J的简单工具，`src/DragonButler.App/DragonButler.App.csproj`，0.x

两个 csproj 的 <Version> 各读一遍，去掉补位的 .0 之后与 tag 比对：
对上哪个就是哪个，都对不上就抛错——宁可红，也不要发错产品的包。

用法
    .\scripts\product-for-tag.ps1 -Tag v0.3        # 输出 v2
    .\scripts\product-for-tag.ps1 -Tag v1.47.1 -Verbose   # 输出 v1

预发布写法形如 v1.5.2-rc1：比版本号时只比 - 之前的部分。
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Tag
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot

$base = $Tag
if ($base -match '^(.+?)-') { $base = $matches[1] }

$candidates = [ordered]@{
    'v1' = 'Dragon Butler/Dragon Butler.csproj'
    'v2' = 'src/DragonButler.App/DragonButler.App.csproj'
}

$hits = @()
foreach ($key in $candidates.Keys) {
    $proj = Join-Path $repo $candidates[$key]
    if (-not (Test-Path -LiteralPath $proj)) { throw "找不到工程文件：$proj" }
    # 必须显式 -Encoding UTF8：csproj 是 UTF-8 无 BOM，PS 5.1 默认按 ANSI 读会把中文注释读成乱码
    $node = ([xml](Get-Content -LiteralPath $proj -Raw -Encoding UTF8)).SelectSingleNode('//*[local-name()="Version"]')
    if ($null -eq $node) { throw "$proj 里没有 <Version>" }
    $ver = $node.InnerText.Trim()
    $parts = $ver.Split('.')
    if ($parts.Count -ge 3 -and $parts[-1] -eq '0') { $parts = $parts[0..($parts.Count - 2)] }
    $expect = 'v' + ($parts -join '.')
    Write-Host "$key · $ver → $expect"
    if ($expect -eq $base) { $hits += $key }
}

if ($hits.Count -eq 0) { throw "版本对不上：tag 是 $Tag（基准 $base），v1 与 v2 的 csproj 都不是这个版本" }
if ($hits.Count -gt 1) { throw "tag $Tag 同时对上两个产品（$($hits -join '、')），无法判断该发哪个" }

Write-Output $hits[0]
