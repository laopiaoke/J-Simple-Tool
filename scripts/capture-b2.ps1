# v2 / B2 首页五卡截图：深色首页、浅色首页、窄窗形态、设置页「关于」区域、凯瑟琳值勤表窗口。
#
# 每条都真起一次 App（独立设置文件，不碰用户自己的 shell.json），拍完杀掉。
# 用法：.\scripts\capture-b2.ps1            （默认输出到 docs\proto）
#       .\scripts\capture-b2.ps1 -OutDir D:\tmp\shots

param(
    [string]$OutDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'docs\proto'),
    [string]$Exe = ''
)

$ErrorActionPreference = 'Stop'

$src = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class B2Native {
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
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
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

    public static List<IntPtr> MinimizeOthers(uint keepPid) {
        var done = new List<IntPtr>();
        EnumWindows((h, l) => {
            if (!IsWindowVisible(h)) return true;
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == keepPid) return true;
            if (GetWindow(h, 4) != IntPtr.Zero) return true;
            int style = GetWindowLong(h, -16);
            if ((style & 0x00020000) == 0) return true;
            ShowWindow(h, 6);
            done.Add(h);
            return true;
        }, IntPtr.Zero);
        return done;
    }
}
'@

if (-not ('B2Native' -as [type])) { Add-Type -TypeDefinition $src -Language CSharp }
$null = [B2Native]::SetProcessDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

if (-not $Exe) {
    $Exe = (Get-ChildItem (Join-Path (Split-Path -Parent $PSScriptRoot) 'src\DragonButler.App\bin\Release') `
                -Recurse -Filter JSimpleTool.exe | Select-Object -First 1).FullName
}
if (-not $Exe -or -not (Test-Path $Exe)) { throw '找不到 JSimpleTool.exe，先 dotnet build src\DragonButler.App -c Release' }

function New-Settings([string]$theme, [string]$mode) {
    $dir = Join-Path $env:TEMP ('b2shot-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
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
    # 等卡片进树：启器首帧之后控件才齐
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
    foreach ($h in [B2Native]::OwnedBy([uint32]$processId)) {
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
    $r = New-Object B2Native+RECT
    $null = [B2Native]::GetWindowRect($hwnd, [ref]$r)
    $w = $r.Right - $r.Left
    $h = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try { $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $h))) }
        finally { $g.Dispose() }
        $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally { $bmp.Dispose() }
    Write-Output ("  shot {0,-28} {1}x{2} {3} B  ({4})" -f (Split-Path $file -Leaf), $w, $h, (Get-Item $file).Length, $label)
}

function Bring-Front([IntPtr]$hwnd) {
    $null = [B2Native]::BringWindowToTop($hwnd)
    $null = [B2Native]::SetForegroundWindow($hwnd)
    Start-Sleep -Milliseconds 600
}

$made = @()
$results = @()

try {
    # ---------- 1) 深色首页：五张卡 ----------
    Write-Output '1) 深色首页五卡'
    $cfg = New-Settings 'dark' 1
    $shell = Start-App $cfg
    $made += $shell.Process
    Bring-Front $shell.Handle
    $f = Join-Path $OutDir 'b2_home_dark.png'
    Shot-Window $shell.Handle $f '深色：一条龙/凯瑟琳值勤表/米游社/插件/设置'
    $results += $f

    # 卡片是否都在树里（顺带当自检）
    $names = @('Launcher_Card_Dragon', 'Launcher_Card_Shift', 'Launcher_Card_Miyoushe', 'Launcher_Card_Plugin', 'Launcher_Card_Settings')
    $found = @()
    foreach ($n in $names) {
        $hit = $shell.Root.FindFirst($TS::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $n)))
        $found += ("{0}={1}" -f $n, [bool]$hit)
    }
    Write-Output ('  卡片：' + ($found -join ' '))

    # ---------- 2) 一条龙窗：下一行 ----------
    Write-Output '2) 一条龙窗口（含「下一次」行）'
    Invoke-ById $shell.Root 'Launcher_Card_Dragon'
    Start-Sleep -Milliseconds 900
    $dragon = Find-Window $shell.Process.Id '一条龙'
    if (-not $dragon) { throw '一条龙窗没出现' }
    $nh = [IntPtr]$dragon.Current.NativeWindowHandle
    Bring-Front $nh
    $f = Join-Path $OutDir 'b2_dragon_dark.png'
    Shot-Window $nh $f '一条龙：末尾是「暂无排班」那一行'
    $results += $f
    $nextLine = $dragon.FindFirst($TS::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Dragon_NextShift')))
    Write-Output ('  下一次行存在={0} 文案="{1}"' -f [bool]$nextLine, $(if ($nextLine) { $nextLine.Current.Name } else { '' }))

    # ---------- 3) 凯瑟琳值勤表窗 ----------
    Write-Output '3) 凯瑟琳值勤表窗'
    Invoke-ById $shell.Root 'Launcher_Card_Shift'
    Start-Sleep -Milliseconds 1000
    $shift = Find-Window $shell.Process.Id '凯瑟琳值勤表'
    if (-not $shift) { throw '值勤表窗没出现' }
    $sh = [IntPtr]$shift.Current.NativeWindowHandle
    Bring-Front $sh
    $f = Join-Path $OutDir 'b2_shift_dark.png'
    Shot-Window $sh $f '凯瑟琳值勤表：定时启动 + 排班表'
    $results += $f

    # ---------- 4) 设置页「关于」区域（滚到底） ----------
    Write-Output '4) 设置页最下面「关于」'
    Invoke-ById $shell.Root 'Launcher_Card_Settings'
    Start-Sleep -Milliseconds 1000
    $set = Find-Window $shell.Process.Id '设置'
    if (-not $set) { throw '设置窗没出现' }
    $setH = [IntPtr]$set.Current.NativeWindowHandle
    Bring-Front $setH
    # 滚到底：找到窗里第一个可滚的 ScrollViewer
    $sv = $set.FindFirst($TS::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Pane)))
    $scrolled = $false
    foreach ($el in $set.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        $pat = $null
        if ($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$pat)) {
            if ($pat.Current.VerticallyScrollable) {
                $pat.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
                $scrolled = $true
                break
            }
        }
    }
    Write-Output "  滚到底 scrolled=$scrolled"
    Start-Sleep -Milliseconds 700
    Bring-Front $setH
    $f = Join-Path $OutDir 'b2_settings_about_dark.png'
    Shot-Window $setH $f '设置页最下面：关于（功能说明 + 当前状态 + 版本号）'
    $results += $f
    $about = $set.FindFirst($TS::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'About_StateText')))
    Write-Output ('  About_StateText存在={0}' -f [bool]$about)

    # ---------- 5) 窄窗形态（压到最小尺寸） ----------
    Write-Output '5) 窄窗形态 280x360'
    # 关掉功能窗，只留启动器，避免窄条旁边挂着旧窗
    $shell.Process.CloseMainWindow() | Out-Null
    Start-Sleep -Milliseconds 600
    try { $shell.Process.Kill($true) } catch { }
    Start-Sleep -Milliseconds 500

    $cfg2 = New-Settings 'dark' 1
    $shell2 = Start-App $cfg2
    $made += $shell2.Process
    $null = [B2Native]::SetWindowPos($shell2.Handle, [IntPtr]::Zero, 60, 40, 280, 360, 0x0004)
    Start-Sleep -Milliseconds 900
    Bring-Front $shell2.Handle
    $f = Join-Path $OutDir 'b2_home_narrow_dark.png'
    Shot-Window $shell2.Handle $f '窄窗 280x360：五张卡与底部按钮'
    $results += $f
    # 量一下最后一张卡 + 退出键还在不在窗里
    $last = $shell2.Root.FindFirst($TS::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Launcher_ExitButton')))
    $wr = $shell2.Root.Current.BoundingRectangle
    if ($last) {
        $br = $last.Current.BoundingRectangle
        Write-Output ('  退出键 rect=({0:F0},{1:F0}) 窗底={2:F0} 在窗内={3}' -f $br.Left, $br.Top, $wr.Bottom, ($br.Bottom -le $wr.Bottom + 1))
    } else { Write-Output '  退出键不在树里' }
    try { $shell2.Process.Kill($true) } catch { }
    Start-Sleep -Milliseconds 400

    # ---------- 6) 浅色首页 ----------
    Write-Output '6) 浅色首页五卡'
    $cfg3 = New-Settings 'light' 1
    $shell3 = Start-App $cfg3
    $made += $shell3.Process
    Bring-Front $shell3.Handle
    $f = Join-Path $OutDir 'b2_home_light.png'
    Shot-Window $shell3.Handle $f '浅色：同五张卡'
    $results += $f

    # ---------- 7) 浅色设置页关于 ----------
    Write-Output '7) 浅色设置页「关于」'
    Invoke-ById $shell3.Root 'Launcher_Card_Settings'
    Start-Sleep -Milliseconds 1000
    $set3 = Find-Window $shell3.Process.Id '设置'
    if ($set3) {
        $s3h = [IntPtr]$set3.Current.NativeWindowHandle
        Bring-Front $s3h
        foreach ($el in $set3.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            $pat = $null
            if ($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$pat)) {
                if ($pat.Current.VerticallyScrollable) { $pat.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100); break }
            }
        }
        Start-Sleep -Milliseconds 700
        Bring-Front $s3h
        $f = Join-Path $OutDir 'b2_settings_about_light.png'
        Shot-Window $s3h $f '浅色：设置页最下面「关于」'
        $results += $f
    }
    try { $shell3.Process.Kill($true) } catch { }
}
finally {
    foreach ($p in $made) { try { if (-not $p.HasExited) { $p.Kill($true) } } catch { } }
    Get-Process -Name 'JSimpleTool' -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Kill($true) } catch { } }
}

Write-Output ''
Write-Output ("共 {0} 张：" -f $results.Count)
$results | ForEach-Object { Write-Output "  $_" }
