# 分段并行下载 GitHub artifact。
#
# 为什么要这个：本机到 artifact 的 S3 单连接约 40 KB/s，且每 5 分钟必断；
# --retry 对超时中断无效。这里改成 8 路字节区间并行，每路自己断点续传，
# 最后按顺序拼回一个文件。速度和时间都打出来。
#
# 用法： .\scripts\fetch-artifact.ps1 -ArtifactId 123456 -OutDir D:\tmp\art

param(
    [Parameter(Mandatory = $true)][long]$ArtifactId,
    [Parameter(Mandatory = $true)][string]$OutDir,
    [int]$Segments = 8,
    [string]$Repo = 'laopiaoke/J-Simple-Tool',
    [string]$Token = ''
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }
$OutDir = (Resolve-Path $OutDir).Path

if (-not $Token) { $Token = (gh auth token).Trim() }
if (-not $Token) { throw '拿不到 GitHub token（gh auth token 为空）' }

$api = "https://api.github.com/repos/$Repo/actions/artifacts/$ArtifactId/zip"
$zip = Join-Path $OutDir "artifact-$ArtifactId.zip"

# 1) 先解析出真实的 S3 地址与总长度（-I 只取响应头，不下载正文）
Write-Output "解析直链 …"
$head = curl.exe -sS -I -L --max-time 120 `
    -H "Accept: application/vnd.github+json" `
    -H "Authorization: Bearer $Token" `
    -H "X-GitHub-Api-Version: 2022-11-28" $api 2>&1
$url = ($head | Select-String -Pattern '^location:' -CaseSensitive:$false | Select-Object -Last 1)
if (-not $url) { throw "没拿到重定向地址：`n$head" }
$url = ($url.Line -replace '^location:\s*', '').Trim()

$len = ($head | Select-String -Pattern '^content-length:\s*(\d+)' | Select-Object -Last 1)
if (-not $len) { throw "没拿到 content-length：`n$head" }
$total = [long]($len.Matches[0].Groups[1].Value)
Write-Output ("总大小 {0:N1} MB" -f ($total / 1MB))

$segFile = { param($i) Join-Path $OutDir ("part-{0:D2}.bin" -f $i) }
$per = [long][Math]::Ceiling($total / $Segments)

# 2) 8 路并行：每路拉一个区间，断了就从已下字节续
$jobs = @()
$sw = [System.Diagnostics.Stopwatch]::StartNew()
for ($i = 0; $i -lt $Segments; $i++) {
    $from = [long]($i * $per)
    $to = [long][Math]::Min(($from + $per - 1), ($total - 1))
    if ($from -gt $to) { continue }
    $want = $to - $from + 1
    $out = & $segFile $i
    if (Test-Path $out) { Remove-Item $out -Force }

    $jobs += Start-Job -ArgumentList $url, $from, $to, $want, $out, $i -ScriptBlock {
        param($url, $from, $to, $want, $out, $idx)
        $round = 0
        $tmp = "$out.chunk"
        # 每轮拉一段追加进 $out；不用 -C -（它和 -r 混用会把区间算乱）
        while ($true) {
            $have = 0
            if (Test-Path $out) { $have = (Get-Item $out).Length }
            if ($have -ge $want) { break }
            $start = $from + $have
            $round++
            if ($round -gt 40) { break }
            if (Test-Path $tmp) { Remove-Item $tmp -Force }
            & curl.exe -sS -L --ssl-no-revoke --max-time 240 `
                -r "$($start)-$($to)" -o $tmp $url 2>$null | Out-Null
            if ((Test-Path $tmp) -and (Get-Item $tmp).Length -gt 0) {
                $in = [System.IO.File]::OpenRead($tmp)
                $outFs = [System.IO.File]::Open($out, [System.IO.FileMode]::Append)
                try { $in.CopyTo($outFs) } finally { $in.Dispose(); $outFs.Dispose() }
            }
            Start-Sleep -Milliseconds 300
        }
        if (Test-Path $tmp) { Remove-Item $tmp -Force -ErrorAction SilentlyContinue }
        $got = if (Test-Path $out) { (Get-Item $out).Length } else { 0 }
        [pscustomobject]@{ Index = $idx; Bytes = $got; Rounds = $round; Want = $want }
    }
}

Write-Output ("已起 {0} 路，等它们跑完 …" -f $jobs.Count)
$stats = $jobs | Wait-Job -Timeout 5400 | Receive-Job
$jobs | Remove-Job -Force -ErrorAction SilentlyContinue
$sw.Stop()

$stats | Sort-Object Index | ForEach-Object {
    Write-Output ("  段 {0}: {1:N1} MB / {2} 轮" -f $_.Index, ($_.Bytes / 1MB), $_.Rounds)
}
Write-Output ("耗时 {0:N1} 秒，平均 {1:N1} MB/s" -f $sw.Elapsed.TotalSeconds, (($total / 1MB) / $sw.Elapsed.TotalSeconds))

# 3) 按段序拼回
if (Test-Path $zip) { Remove-Item $zip -Force }
$fs = [System.IO.File]::Create($zip)
try {
    for ($i = 0; $i -lt $Segments; $i++) {
        $p = & $segFile $i
        if (-not (Test-Path $p)) { continue }
        $bytes = [System.IO.File]::ReadAllBytes($p)
        $fs.Write($bytes, 0, $bytes.Length)
    }
} finally { $fs.Dispose() }

$got = (Get-Item $zip).Length
Write-Output ("拼回 {0}，{1:N1} MB（期望 {2:N1} MB）" -f (Split-Path $zip -Leaf), ($got / 1MB), ($total / 1MB))
if ($got -ne $total) { throw "大小对不上：$got ≠ $total" }

# 4) 校验能当 zip 解开
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z = [System.IO.Compression.ZipFile]::OpenRead($zip)
try {
    $entries = $z.Entries | ForEach-Object { $_.FullName }
    Write-Output ("zip 内 {0} 项：" -f $entries.Count)
    $entries | Select-Object -First 20 | ForEach-Object { Write-Output "  $_" }
} finally { $z.Dispose() }

Get-ChildItem $OutDir -Filter 'part-*.bin' | Remove-Item -Force
Write-Output "OK  $zip"
