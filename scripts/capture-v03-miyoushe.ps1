# v0.3 发布取证：米游社占位窗的提示文字，深浅各一张。
#
# 只拍这一屏，其余场景沿用 B2 已有的 7 张（任务书原话：不用全部重截）。
# 每张都真起一次 App（独立设置文件，不碰用户自己的 shell.json），拍完杀掉。
#
# 用法：.\scripts\capture-v03-miyoushe.ps1            （默认输出到 docs\proto）
#       .\scripts\capture-v03-miyoushe.ps1 -OutDir D:\tmp\shots

param(
    [string]$OutDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'docs\proto'),
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing

$src = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class V03Native {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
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
Add-Type -TypeDefinition $src -Language CSharp

# 截图脚本自身必须是 per-monitor 感知：否则 125% 缩放下 CopyFromScreen 截出来是糊的。
$null = [V03Native]::SetProcessDpiAwarenessContext([IntPtr](-4))

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

if (-not $Exe) {
    $Exe = (Get-ChildItem (Join-Path (Split-Path -Parent $PSScriptRoot) 'src\DragonButler.App\bin\Release') `
                -Recurse -Filter JSimpleTool.exe | Select-Object -First 1).FullName
}
if (-not $Exe -or -not (Test-Path $Exe)) { throw '找不到 JSimpleTool.exe，先 dotnet build src\DragonButler.App -c Release' }

function New-Settings([string]$theme) {
    $dir = Join-Path $env:TEMP ('v03shot-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $path = Join-Path $dir 'shell.json'
    $obj = [ordered]@{
        Mode              = '1'
        Theme             = $theme
        NoProgressMinutes = 10
        ScheduleEnabled   = $false
        ScheduleTime      = '02:00'
        AutoStartEnabled  = $false
        ShutdownEnabled   = $false
        MuteEnabled       = $true
        ScreenOffEnabled  = $true
    }
    [System.IO.File]::WriteAllText($path, ($obj | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
    return $path
}

function Start-App([string]$settingsPath) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.WorkingDirectory = Split-Path $Exe
    $psi.UseShellExecute = $false
    $psi.EnvironmentVariables['DRAGONBUTLER_SHELL_SETTINGS'] = $settingsPath
    $psi.EnvironmentVariables['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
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
            (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Launcher_Card_Miyoushe')))
        if ($hit) { break }
        Start-Sleep -Milliseconds 200
    }
    Start-Sleep -Milliseconds 700
    return [pscustomobject]@{ Process = $p; Handle = $p.MainWindowHandle; Root = $root }
}

function Find-Window([int]$processId, [string]$title) {
    foreach ($h in [V03Native]::OwnedBy([uint32]$processId)) {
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

function Bring-Front([IntPtr]$hwnd) {
    $null = [V03Native]::BringWindowToTop($hwnd)
    $null = [V03Native]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 600
}

function Shot-Window([IntPtr]$hwnd, [string]$file, [string]$label) {
    $r = New-Object V03Native+RECT
    $null = [V03Native]::GetWindowRect($hwnd, [ref]$r)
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

$results = @()

foreach ($theme in @('dark', 'light')) {
    Write-Output "$theme 米游社占位窗"
    $cfg = New-Settings $theme
    $shell = Start-App $cfg
    try {
        $null = [V03Native]::SetWindowPos($shell.Handle, [IntPtr](-1), 120, 120, 400, 840, 0x0040)
        Bring-Front $shell.Handle
        Invoke-ById $shell.Root 'Launcher_Card_Miyoushe'
        Start-Sleep -Milliseconds 1100
        $win = Find-Window $shell.Process.Id '米游社'
        if (-not $win) { throw '米游社窗没出现' }
        $h = [IntPtr]$win.Current.NativeWindowHandle
        # 挪开再拍：经典模式下功能窗会和启动器落在同一处，截图会互相压住。
        $null = [V03Native]::SetWindowPos($h, [IntPtr](-1), 660, 100, 575, 800, 0x0040)
        Bring-Front $h

        $state = $win.FindFirst($TS::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Miyoushe_StateText')))
        if (-not $state) { throw 'Miyoushe_StateText 不在树里' }
        $text = $state.Current.Name
        Write-Output ('  Miyoushe_StateText = "{0}"' -f ($text -replace "`n", ' / '))

        $f = Join-Path $OutDir ("v03_miyoushe_{0}.png" -f $theme)
        Shot-Window $h $f ("米游社占位窗 {0}" -f $theme)
        $results += $f
    }
    finally {
        try { $shell.Process.CloseMainWindow() | Out-Null } catch { }
        Start-Sleep -Milliseconds 500
        try { $shell.Process.Kill($true) } catch { }
        Start-Sleep -Milliseconds 400
    }
}

Write-Output ''
Write-Output ("共 {0} 张：" -f $results.Count)
$results | ForEach-Object { Write-Output ("  " + $_) }
