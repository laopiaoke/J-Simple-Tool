# 下载 GitHub Actions 产物 / Release 资源的标准做法（v2 / U1-补 定案）
#
# 为什么要有这个脚本：这条链路原来实测只有 30–45 KB/s，一个 66 MB 的包要下半个多小时。
#
# v2 / U1-补 把原因查清了，也把速度提上去了（2026-12-07 实测，同一台机器同一个包）：
#   单连接直连 API（跟着 302 走）              452 / 483 / 25 KB/s   ← 极不稳定
#   单连接直连真实 IP（--resolve 绕 hosts）     301 / 333 / 40 KB/s
#   8 路分段并行（-r 范围切片，本脚本的做法）  2,006 / 1,682 / 1,733 KB/s  ← 稳，快 50 倍
#   12 路分段并行                              3,198 / 2,919 / 609 KB/s  ← 峰值更高但不稳
#   Azure 节点换子域名（sa1/sa6/sa11）          403，签名绑定在 sa4 上，换不了
#
# 结论：CI 产物重定向到 productionresultssa4.blob.core.windows.net（Azure），
# 这条路 Steam++ 不接管（它只加速 *.githubusercontent.com），单连接被限得很死；
# 但服务端支持 Range，切成 8 段并行下就能吃满带宽。这就是本脚本的做法。
#
# 用法：
#   powershell -NoProfile -File scripts\download-ci-artifact.ps1 -ArtifactId 15930944387 -Out C:\tmp\ci.zip
#   powershell -NoProfile -File scripts\download-ci-artifact.ps1 -ReleaseTag v1.47.1 -AssetName '*portable*' -Out C:\tmp\x.zip

param(
    [string]$ArtifactId = "",
    [string]$ReleaseTag = "",
    [string]$AssetName = "*",
    [Parameter(Mandatory = $true)][string]$Out,
    [int]$Parts = 8,
    [int]$PartSeconds = 300,
    [int]$MaxRounds = 20
)

$ErrorActionPreference = "Stop"
$parent = Split-Path -Parent $Out
if ($parent -and -not (Test-Path $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }

$token = (& gh auth token).Trim()

# ---- 解析出真正要下的 URL 与期望字节数 ----
$url = $null
$expect = [int64]0
$authHeader = @()
$octet = @()

if ($ArtifactId) {
    $meta = & curl.exe -s --ssl-no-revoke -H "Accept: application/vnd.github+json" `
        -H "Authorization: Bearer $token" `
        "https://api.github.com/repos/laopiaoke/J-Simple-Tool/actions/artifacts/$ArtifactId" 2>$null
    $node = ($meta -join '') | ConvertFrom-Json
    $expect = [int64]$node.size_in_bytes
    Write-Host ("产物 {0}，{1:N0} B（{2:N1} MB）" -f $node.name, $expect, ($expect / 1MB))
    $url = "https://api.github.com/repos/laopiaoke/J-Simple-Tool/actions/artifacts/$ArtifactId/zip"
    $authHeader = @('-H', "Authorization: Bearer $token")
}
elseif ($ReleaseTag) {
    $rel = & gh release view $ReleaseTag --json assets | ConvertFrom-Json
    $asset = $rel.assets | Where-Object { $_.name -like $AssetName } | Select-Object -First 1
    if (-not $asset) { throw "Release $ReleaseTag 里没有名字像 $AssetName 的资源" }
    $expect = [int64]$asset.size
    Write-Host ("资源 {0}，{1:N0} B（{2:N1} MB）" -f $asset.name, $expect, ($expect / 1MB))
    $url = $asset.url
    $authHeader = @('-H', "Authorization: Bearer $token")
    # asset.url 是 API 端点，要 octet-stream 才给二进制
    $octet = @('-H', 'Accept: application/octet-stream')
}
else {
    throw "要么给 -ArtifactId，要么给 -ReleaseTag"
}

# ---- 跟着 302 拿到真正的存储地址（Range 要打在最终地址上） ----
$head = @('-s', '-o', 'NUL', '--ssl-no-revoke', '--connect-timeout', '20', '--max-time', '40', '-w', '%{redirect_url}') + $authHeader + $octet
$redir = (& curl.exe @head $url 2>$null) -join ''
$redir = $redir.Trim()
if ($redir) {
    $host0 = ([Uri]$redir).Host
    Write-Host "存储节点：$host0"
    $url = $redir
    $authHeader = @()
    $octet = @()
}

# ---- 服务端支不支持 Range ----
$probe = & curl.exe -sI --ssl-no-revoke --connect-timeout 20 --max-time 40 @authHeader @octet $url 2>$null
$supportsRange = (($probe -join "`n") -match '(?im)^\s*accept-ranges:\s*bytes')

$sw = [Diagnostics.Stopwatch]::StartNew()

if ($supportsRange -and $Parts -gt 1 -and $expect -gt 0) {
    # ---- 8 路分段并行 ----
    $chunk = [int64][Math]::Ceiling($expect / $Parts)
    $tmpDir = Join-Path $parent (".parts-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null

    for ($round = 1; $round -le $MaxRounds; $round++) {
        $procs = @()
        $need = @()
        for ($i = 0; $i -lt $Parts; $i++) {
            $from = $i * $chunk
            $to = [Math]::Min($expect - 1, ($i + 1) * $chunk - 1)
            $want = $to - $from + 1
            $f = Join-Path $tmpDir ("p{0:D2}.bin" -f $i)
            $have = if (Test-Path $f) { (Get-Item $f).Length } else { [int64]0 }
            if ($have -ge $want) { continue }
            $start = $from + $have
            $need += $i
            $log = Join-Path $tmpDir ("p{0:D2}.log" -f $i)
            $argList = @('-sL', '--ssl-no-revoke', '--connect-timeout', '20', '--max-time', "$PartSeconds",
                '-r', "$start-$to", '-o', "`"$f`"")
            $argList += $authHeader
            $argList += $octet
            $argList += "`"$url`""
            $procs += Start-Process -FilePath 'curl.exe' -ArgumentList ($argList -join ' ') `
                -NoNewWindow -PassThru -RedirectStandardError $log
        }
        if ($need.Count -eq 0) { break }
        $procs | ForEach-Object { $_.WaitForExit(($PartSeconds + 60) * 1000) | Out-Null }

        $sum = (Get-ChildItem $tmpDir -Filter 'p*.bin' -ErrorAction SilentlyContinue |
                Measure-Object -Property Length -Sum).Sum
        if ($null -eq $sum) { $sum = 0 }
        $pct = if ($expect -gt 0) { $sum * 100.0 / $expect } else { 0 }
        Write-Host ("第 {0} 轮：{1:N1}%（{2:N0}/{3:N0} B）并行 {4} 段，均速 {5:N0} KB/s" -f `
            $round, $pct, $sum, $expect, $need.Count, ($sum / [Math]::Max($sw.Elapsed.TotalSeconds, 0.1) / 1024))
        if ($sum -ge $expect) { break }
        if ($sum -eq 0 -and $round -gt 1) {
            Write-Host "  连续两轮一个字节都没动，放弃并行，改单连接重试。"
            $supportsRange = $false
            break
        }
        Start-Sleep -Milliseconds 300
    }

    if ($supportsRange) {
        # 校验每段长度再拼
        $okParts = $true
        for ($i = 0; $i -lt $Parts; $i++) {
            $from = $i * $chunk
            $to = [Math]::Min($expect - 1, ($i + 1) * $chunk - 1)
            $want = $to - $from + 1
            $f = Join-Path $tmpDir ("p{0:D2}.bin" -f $i)
            $have = if (Test-Path $f) { (Get-Item $f).Length } else { [int64]0 }
            if ($have -ne $want) {
                Write-Host ("  第 {0} 段长度不对：要 {1:N0}，有 {2:N0}" -f $i, $want, $have)
                $okParts = $false
            }
        }
        if ($okParts) {
            if (Test-Path $Out) { Remove-Item $Out -Force }
            $dst = [System.IO.File]::Open($Out, 'Create', 'Write')
            try {
                for ($i = 0; $i -lt $Parts; $i++) {
                    $f = Join-Path $tmpDir ("p{0:D2}.bin" -f $i)
                    $src = [System.IO.File]::OpenRead($f)
                    try { $src.CopyTo($dst) } finally { $src.Dispose() }
                }
            }
            finally { $dst.Dispose() }
            Remove-Item $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

# ---- 兜底：单连接断点续传（服务端不支持 Range，或并行反复卡住） ----
if (-not (Test-Path $Out) -or ((Get-Item $Out).Length -lt $expect)) {
    if (Test-Path (Join-Path $parent ".parts-*")) { }
    for ($round = 1; $round -le $MaxRounds; $round++) {
        $have = if (Test-Path $Out) { (Get-Item $Out).Length } else { [int64]0 }
        if ($expect -gt 0 -and $have -ge $expect) { break }
        $pct = if ($expect -gt 0) { $have * 100.0 / $expect } else { 0 }
        Write-Host ("第 {0} 轮（单连接）：已有 {1:N0}/{2:N0} B（{3:N1}%）" -f $round, $have, $expect, $pct)
        $curlArgs = @(
            '-sL', '--ssl-no-revoke', '-C', '-',
            '--retry', '3', '--retry-delay', '2', '--retry-all-errors',
            '--connect-timeout', '15', '--max-time', "$PartSeconds",
            '-o', $Out
        ) + $authHeader + $octet + @($url)
        & curl.exe @curlArgs 2>$null
        $now = if (Test-Path $Out) { (Get-Item $Out).Length } else { [int64]0 }
        if ($now -le $have) {
            Write-Host "  这一轮没有进展，等一会儿再试"
            Start-Sleep -Seconds ([Math]::Min(5 * $round, 30))
        }
    }
}

$sw.Stop()
$n = if (Test-Path $Out) { (Get-Item $Out).Length } else { [int64]0 }
$speed = $n / [Math]::Max($sw.Elapsed.TotalSeconds, 0.1) / 1024
Write-Host ""
Write-Host ("下完了：{0:N0} B，用时 {1:N0} 分 {2:N0} 秒，平均 {3:N0} KB/s" -f `
    $n, $sw.Elapsed.TotalMinutes, $sw.Elapsed.Seconds, $speed)

if ($expect -gt 0 -and $n -ne $expect) {
    Write-Host ("字节数对不上：期望 {0:N0}，实际 {1:N0}，差 {2:N0} B。再跑一次本脚本会接着下。" -f $expect, $n, ($expect - $n))
    exit 2
}

Write-Host "字节数与服务器报的一致"
exit 0
