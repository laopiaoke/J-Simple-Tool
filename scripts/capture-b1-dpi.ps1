#Requires -Version 5.1
<#
Dragon Butler v2 · 米游社面板 DPI 矩阵（B1）
　
为什么要单独一份：capture-b1.ps1 只在当前缩放比下拍图，
「125% / 150% 下面板里的三个按钮还排得下吗」测不到。
这一份真的把系统缩放切过去，每档新起一次 App，打开米游社面板拍一张，
并量「扫码登录 / 现在签一次 / 退出登录」三颗按钮的右边缘是否还在窗体内。

用法
    .\scripts\capture-b1-dpi.ps1                 # 100/125/150/175/200 全跑
    .\scripts\capture-b1-dpi.ps1 -Levels 100,150

产出
    <OutDir>\b1-dpi-<实际百分比>.png
    <OutDir>\b1-dpi-matrix.md

退出码 0 = 所有能跑的档位都通过；1 = 有档位断言失败。
#>

param(
    [string[]]$Levels = @('100', '125', '150', '175', '200'),
    [string]$OutDir = (Join-Path $env:TEMP 'dragon-butler-v2'),
    [string]$Exe,
    [int]$SettleMs = 1500
)

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'

if (-not ('DisplayNative' -as [type])) {
    . "$PSScriptRoot\display-native.ps1"
    if (-not ('DisplayNative' -as [type])) { Add-Type -Language CSharp -TypeDefinition $script:DisplayNativeSource }
}
$null = [DisplayNative]::SetProcessDpiAwarenessContext([IntPtr](-4))
if (-not ('System.Drawing.Bitmap' -as [type])) { Add-Type -AssemblyName System.Drawing }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

if (-not $Exe) {
    $hit = Get-ChildItem 'src\DragonButler.App\bin\Release' -Recurse -Filter JSimpleTool.exe -ErrorAction SilentlyContinue |
           Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $hit) { Write-Host '找不到 JSimpleTool.exe，先 build 一次。' -ForegroundColor Red; exit 1 }
    $Exe = $hit.FullName
}
if (-not (Test-Path -LiteralPath $OutDir)) { New-Item -ItemType Directory -Path $OutDir -Force | Out-Null }

$levelOf = @{ '100' = -1; '125' = 0; '150' = 1; '175' = 2; '200' = 3 }
$regRoot = 'HKCU:\Control Panel\Desktop\PerMonitorSettings'
if (-not (Test-Path $regRoot)) { Write-Host '这台机器不支持按显示器设 DPI。' -ForegroundColor Red; exit 1 }
$regKey = (Get-ChildItem $regRoot | Select-Object -First 1).PSChildName
$regPath = Join-Path $regRoot $regKey
$original = (Get-ItemProperty -LiteralPath $regPath).DpiValue
Write-Host "显示器键：$regKey　原始 DpiValue=$original" -ForegroundColor DarkGray

function Set-DpiValue([int]$value) {
    Set-ItemProperty -LiteralPath $regPath -Name DpiValue -Value $value -Type DWord
    $err = [DisplayNative]::SetDpiLevel($value)
    if ($err -ne 0) { Write-Host "  SPI 调用失败，Win32 $err" -ForegroundColor Yellow }
    Start-Sleep -Milliseconds $SettleMs
}

# 不靠「逻辑分辨率反推」：新起的 UNAWARE 探针会读到缓存值，100% 与 125% 会判成同一档
# （2026-12-09 实测：DpiValue=-1 与 0 都读到 1920x1080）。直接读窗口自己的 GetDpiForWindow。
function Get-ScaleOfWindow([IntPtr]$hwnd) {
    $dpi = [DisplayNative]::GetDpiForWindow($hwnd)
    if ($dpi -le 0) { return 0 }
    return [int][math]::Round($dpi * 100 / 96)
}

function New-Settings {
    $dir = Join-Path $env:TEMP ('b1dpi-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $path = Join-Path $dir 'shell.json'
    $obj = [ordered]@{
        Mode = '1'; Theme = 'dark'; NoProgressMinutes = 10; ScheduleEnabled = $false
        ScheduleTime = '02:00'; AutoStartEnabled = $false; ShutdownEnabled = $false
        MuteEnabled = $true; ScreenOffEnabled = $true
    }
    [System.IO.File]::WriteAllText($path, ($obj | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
    return $path
}

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$rows = @()
$failures = @()
$restoreNeeded = $true

try {
    foreach ($want in $Levels) {
        if (-not $levelOf.ContainsKey($want)) { Write-Host "跳过未知档位 $want" -ForegroundColor Yellow; continue }
        Write-Host ''
        Write-Host "==> 请求 $want%" -ForegroundColor Cyan
        Set-DpiValue $levelOf[$want]

        $cfg = New-Settings
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = $Exe
        $psi.WorkingDirectory = Split-Path $Exe
        $psi.UseShellExecute = $false
        $psi.EnvironmentVariables['DRAGONBUTLER_SHELL_SETTINGS'] = $cfg
        $psi.EnvironmentVariables['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
        $psi.EnvironmentVariables['DRAGONBUTLER_MIYOUSHE_SECRET'] = (Join-Path (Split-Path $cfg) 'miyoushe.secret')
        $psi.EnvironmentVariables['DRAGONBUTLER_MIYOUSHE_LOG'] = (Join-Path (Split-Path $cfg) 'miyoushe.log')
        $proc = [System.Diagnostics.Process]::Start($psi)

        $handle = [IntPtr]::Zero
        for ($i = 0; $i -lt 200; $i++) {
            Start-Sleep -Milliseconds 100
            $proc.Refresh()
            if ($proc.HasExited) { break }
            if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { $handle = $proc.MainWindowHandle; break }
        }
        if ($handle -eq [IntPtr]::Zero) {
            $failures += "$want%（窗口没起来）"
            try { $proc.Kill() } catch { }
            continue
        }
        Start-Sleep -Milliseconds 600

        # 缩放以「这个窗口此刻的真实 DPI」为准，不按请求的档位标注。
        $pct = Get-ScaleOfWindow $handle
        if ($pct -le 0) { $failures += "$want%（读不到窗口 DPI）"; try { $proc.Kill() } catch { }; continue }
        Write-Host ("  实际缩放 {0}%{1}" -f $pct, $(if ($pct -ne [int]$want) { "（这台机器给不了 $want%：PerMonitorSettings 只有 100/125/150/175）" } else { '' })) -ForegroundColor DarkGray

        $card = $null
        for ($i = 0; $i -lt 40; $i++) {
            $root = $AE::FromHandle($handle)
            $card = $root.FindFirst($TS::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Launcher_Card_Miyoushe')))
            if ($card) { break }
            Start-Sleep -Milliseconds 200
        }
        if (-not $card) { $failures += "$pct%（米游社卡片没进树）"; try { $proc.Kill() } catch { }; continue }
        $card.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 1400

        # 找米游社那个窗
        $panel = $null
        foreach ($win in $AE::RootElement.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
            if ($win.Current.ProcessId -ne $proc.Id) { continue }
            if ($win.Current.Name -eq '米游社') { $panel = $win; break }
        }
        if (-not $panel) { $failures += "$pct%（面板窗没出现）"; try { $proc.Kill() } catch { }; continue }

        $ph = [IntPtr]$panel.Current.NativeWindowHandle
        $rect = New-Object DisplayNative+RECT
        [void][DisplayNative]::GetWindowRect($ph, [ref]$rect)
        $winW = $rect.Right - $rect.Left
        $winH = $rect.Bottom - $rect.Top

        # 三颗按钮的右边缘与窗右边缘比：超出去就是排不下
        $buttons = @('Miyoushe_LoginButton', 'Miyoushe_SignButton', 'Miyoushe_LogoutButton')
        $overflow = @()
        $rightmost = 0
        foreach ($id in $buttons) {
            $el = $panel.FindFirst($TS::Descendants,
                (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)))
            if (-not $el) { $overflow += "$id 不在树里"; continue }
            $bb = $el.Current.BoundingRectangle
            if ($bb.Right -gt $rightmost) { $rightmost = [int][math]::Round($bb.Right) }
            if ($bb.Right -gt $rect.Right + 1) { $overflow += "$id 出界" }
            if ($bb.Width -le 0 -or $bb.Height -le 0) { $overflow += "$id 尺寸为 0" }
        }

        $acct = $panel.FindFirst($TS::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Miyoushe_AccountText')))
        $acctText = if ($acct) { $acct.Current.Name } else { '' }
        if ([string]::IsNullOrWhiteSpace($acctText)) { $overflow += '账号行为空' }

        $null = [DisplayNative]::SetWindowPos($ph, [DisplayNative]::HWND_TOPMOST, 0, 0, 0, 0, 0x0003)
        Start-Sleep -Milliseconds 500

        $file = Join-Path $OutDir ("b1-dpi-{0}.png" -f $pct)
        $bmp = New-Object System.Drawing.Bitmap($winW, $winH)
        try {
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            try { $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size($winW, $winH))) }
            finally { $g.Dispose() }
            $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
        } finally { $bmp.Dispose() }

        $verdict = if ($overflow.Count -eq 0) { 'OK' } else { ($overflow -join '；') }
        if ($overflow.Count -gt 0) { $failures += "$pct%（$verdict）" }
        $rows += [pscustomobject]@{
            # 「请求」这一列必须显式建键：`-f $r.请求` 里中文属性名在 PS 5.1 下
            # 解析成空值，导出的表格会整列空白（B1 第一版就是这样，图上明明跑了四个档）。
            请求 = "$want%"; 缩放 = "$pct%"; 窗体 = "${winW}x${winH}"; 按钮最右 = $rightmost
            窗右边缘 = $rect.Right; 账号行 = $acctText; 结果 = $verdict; 截图 = (Split-Path $file -Leaf)
        }
        Write-Host ("  {0}  窗体 {1}x{2}  按钮最右={3} 窗右={4}  → {5}" -f $pct, $winW, $winH, $rightmost, $rect.Right, $verdict) -ForegroundColor DarkGray

        try { $proc.Kill() } catch { }
        Start-Sleep -Milliseconds 400
    }
}
finally {
    if ($restoreNeeded) {
        try {
            Set-ItemProperty -LiteralPath $regPath -Name DpiValue -Value $original -Type DWord
            [void][DisplayNative]::SetDpiLevel($original)
            Write-Host ''
            Write-Host "已还原 DpiValue=$original" -ForegroundColor DarkGray
        } catch { Write-Host '还原 DPI 失败，请手动改回显示设置。' -ForegroundColor Red }
    }
    Get-Process JSimpleTool -ErrorAction SilentlyContinue | Stop-Process -Force
}

$md = Join-Path $OutDir 'b1-dpi-matrix.md'
$lines = @('# 米游社面板 DPI 矩阵（B1）', '', '| 请求 | 实际缩放 | 窗体 | 按钮最右 | 窗右边缘 | 账号行 | 结果 | 截图 |', '| --- | --- | --- | --- | --- | --- | --- | --- |')
foreach ($r in $rows) { $lines += ('| {0} | {1} | {2} | {3} | {4} | {5} | {6} | {7} |' -f $r.请求, $r.缩放, $r.窗体, $r.按钮最右, $r.窗右边缘, $r.账号行, $r.结果, $r.截图) }
[System.IO.File]::WriteAllLines($md, $lines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ''
Write-Host "表格：$md" -ForegroundColor DarkGray

if ($failures.Count -gt 0) {
    Write-Host ('失败档位：' + ($failures -join '；')) -ForegroundColor Red
    exit 1
}
Write-Host '全部档位通过。' -ForegroundColor Green
exit 0
