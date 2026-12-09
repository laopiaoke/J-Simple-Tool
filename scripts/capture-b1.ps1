# v2 / B1 米游社截图：深色面板、浅色面板、扫码登录窗（二维码已打码）。
#
# 每条都真起一次 App（独立设置文件 + 独立凭证目录，不碰用户自己的 shell.json 与 miyoushe.secret），拍完杀掉。
# 用法：.\scripts\capture-b1.ps1            （默认输出到 docs\proto）
#       .\scripts\capture-b1.ps1 -OutDir D:\tmp\shots

param(
    [string]$OutDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'docs\proto'),
    [string]$Exe = '',
    [switch]$SkipLogin
)

$ErrorActionPreference = 'Stop'

$src = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class B1Native {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

    public static List<IntPtr> OwnedBy(uint pid) {
        var list = new List<IntPtr>();
        EnumWindows((h, l) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == pid && IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }
}
'@

if (-not ('B1Native' -as [type])) { Add-Type -TypeDefinition $src -Language CSharp }
$null = [B1Native]::SetProcessDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

if (-not $Exe) {
    $Exe = (Get-ChildItem (Join-Path (Split-Path -Parent $PSScriptRoot) 'src\DragonButler.App\bin\Release') `
                -Recurse -Filter JSimpleTool.exe | Select-Object -First 1).FullName
}
if (-not $Exe -or -not (Test-Path $Exe)) { throw '找不到 JSimpleTool.exe，先 dotnet build src\DragonButler.App -c Release' }

function New-Settings([string]$theme, [string]$mode) {
    $dir = Join-Path $env:TEMP ('b1shot-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $path = Join-Path $dir 'shell.json'
    $obj = [ordered]@{
        Mode                 = $mode
        Theme                = $theme
        NoProgressMinutes    = 10
        ScheduleEnabled      = $false
        ScheduleTime         = '02:00'
        AutoStartEnabled     = $false
        ShutdownEnabled      = $false
        MuteEnabled          = $true
        ScreenOffEnabled     = $true
    }
    [System.IO.File]::WriteAllText($path, ($obj | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
    return $path
}

function Start-App([string]$settingsPath) {
    $dir = Split-Path $settingsPath
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.WorkingDirectory = Split-Path $Exe
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath
    $psi.EnvironmentVariables['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
    # 沙箱：凭证与日志都写进这一轮的临时目录，绝不读写用户真实的那一份。
    $psi.EnvironmentVariables['DRAGONBUTLER_MIYOUSHE_SECRET'] = (Join-Path $dir 'miyoushe.secret')
    $psi.EnvironmentVariables['DRAGONBUTLER_MIYOUSHE_LOG'] = (Join-Path $dir 'miyoushe.log')
    $p = [System.Diagnostics.Process]::Start($psi)
    for ($i = 0; $i -lt 60; $i++) {
        $p.Refresh()
        if ($p.MainWindowHandle -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 200
    }
    if ($p.MainWindowHandle -eq [IntPtr]::Zero) { throw '主窗没出现' }
    $root = $AE::FromHandle($p.MainWindowHandle)
    for ($i = 0; $i -lt 40; $i++) {
        $hit = $root.FindFirst($TS::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Launcher_Card_Settings')))
        if ($hit) { break }
        Start-Sleep -Milliseconds 200
    }
    Start-Sleep -Milliseconds 700
    return [pscustomobject]@{ Process = $p; Handle = $p.MainWindowHandle; Root = $root }
}

function Find-Window([int]$processId, [string]$title) {
    foreach ($h in [B1Native]::OwnedBy([uint32]$processId)) {
        $el = $AE::FromHandle($h)
        if ($el.Current.Name -eq $title) { return $el }
    }
    return $null
}

function Invoke-ById($root, [string]$id) {
    $el = $root.FindFirst($TS::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)))
    if (-not $el) { throw "找不到 $id" }
    $pat = $null
    if ($el.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke() }
    else { throw "$id 不支持 Invoke" }
}

function Shot-Window([IntPtr]$hwnd, [string]$file, [string]$label) {
    $r = New-Object B1Native+RECT
    $null = [B1Native]::GetWindowRect($hwnd, [ref]$r)
    $w = $r.Right - $r.Left
    $h = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try { $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $h))) }
        finally { $g.Dispose() }
        $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $bmp.Dispose() }
    Write-Output ("  shot {0,-30} {1}x{2} {3} B  ({4})" -f (Split-Path $file -Leaf), $w, $h, (Get-Item $file).Length, $label)
}

function Bring-Front([IntPtr]$hwnd) {
    $null = [B1Native]::BringWindowToTop($hwnd)
    $null = [B1Native]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 600
}

function Get-Text($root, [string]$id) {
    $el = $root.FindFirst($TS::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)))
    if ($el) { return $el.Current.Name }
    return ''
}

$made = @()
$results = @()

try {
    # ---------- 1) 深色：米游社面板 ----------
    Write-Output '1) 深色米游社面板'
    $cfg = New-Settings 'dark' 1
    $shell = Start-App $cfg
    $made += $shell.Process
    Invoke-ById $shell.Root 'Launcher_Card_Miyoushe'
    Start-Sleep -Milliseconds 1200
    $panel = Find-Window $shell.Process.Id '米游社'
    if (-not $panel) { throw '米游社窗没出现' }
    $ph = [IntPtr]$panel.Current.NativeWindowHandle
    Bring-Front $ph
    $f = Join-Path $OutDir 'b1_miyoushe_dark.png'
    Shot-Window $ph $f '深色：账号状态 + 扫码登录 / 立即签到 / 退出登录'
    $results += $f
    Write-Output ('  账号行：{0}' -f (Get-Text $panel 'Miyoushe_AccountText'))
    Write-Output ('  状态行：{0}' -f (Get-Text $panel 'Miyoushe_StateText'))
    try { $shell.Process.Kill($true) } catch { }
    Start-Sleep -Milliseconds 500

    # ---------- 2) 浅色：米游社面板 ----------
    Write-Output '2) 浅色米游社面板'
    $cfg2 = New-Settings 'light' 1
    $shell2 = Start-App $cfg2
    $made += $shell2.Process
    Invoke-ById $shell2.Root 'Launcher_Card_Miyoushe'
    Start-Sleep -Milliseconds 1200
    $panel2 = Find-Window $shell2.Process.Id '米游社'
    if (-not $panel2) { throw '米游社窗没出现（浅色）' }
    $ph2 = [IntPtr]$panel2.Current.NativeWindowHandle
    Bring-Front $ph2
    $f = Join-Path $OutDir 'b1_miyoushe_light.png'
    Shot-Window $ph2 $f '浅色：同一屏'
    $results += $f
    try { $shell2.Process.Kill($true) } catch { }
    Start-Sleep -Milliseconds 500

    # ---------- 3) 扫码登录窗（真发一次 createQRLogin） ----------
    if (-not $SkipLogin) {
        Write-Output '3) 扫码登录窗'
        $cfg3 = New-Settings 'dark' 1
        $shell3 = Start-App $cfg3
        $made += $shell3.Process
        Invoke-ById $shell3.Root 'Launcher_Card_Miyoushe'
        Start-Sleep -Milliseconds 1200
        $panel3 = Find-Window $shell3.Process.Id '米游社'
        if (-not $panel3) { throw '米游社窗没出现（登录）' }
        Invoke-ById $panel3 'Miyoushe_LoginButton'
        Start-Sleep -Milliseconds 3500

        $login = Find-Window $shell3.Process.Id '登录米游社'
        if (-not $login) {
            # 网络不通时窗口会显示失败原因而不是二维码——把它拍下来同样是证据。
            Write-Output '  扫码登录窗没出现：检查是否连得上米游社'
            Write-Output ('  面板状态行：{0}' -f (Get-Text $panel3 'Miyoushe_StateText'))
        } else {
            $lh = [IntPtr]$login.Current.NativeWindowHandle
            Bring-Front $lh
            $f = Join-Path $OutDir 'b1_login_qr_dark.png'
            Shot-Window $lh $f '扫码登录窗（二维码本身可扫，发布前需打码）'
            $results += $f
            Write-Output ('  提示行：{0}' -f (Get-Text $login 'Miyoushe_LoginHint'))
        }
        try { $shell3.Process.Kill($true) } catch { }
    }
}
finally {
    foreach ($p in $made) { try { $p.Kill($true) } catch { } }
}

Write-Output ''
Write-Output '产出：'
foreach ($r in $results) { Write-Output ("  " + $r) }
