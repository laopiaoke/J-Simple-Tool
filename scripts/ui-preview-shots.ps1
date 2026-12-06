# 界面风格样稿截图（v2 / U0）。
#
# 四种风格分别启一次进程 --ui-preview A|B|C|D，各自拍一张整窗图。
# 不滚动、不点开关：样稿窗口本身就是一屏，拍完直接关。
#
# 这里不用 BGI，也不碰设置，所以不需要「用相对偏移判定滚动位置」那套——
# 那套是给 S1 排班表那种长页面用的。

param(
    [string] $OutDir
)

$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $env:TEMP 'dragon-butler-v2\ui-preview' }
$null = New-Item -ItemType Directory -Force -Path $OutDir

$Exe = Join-Path $Root 'src\DragonButler.App\bin\Release\net8.0-windows\JSimpleTool.exe'
if (-not (Test-Path -LiteralPath $Exe)) { throw "找不到 $Exe，先编译一次。" }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class U0Shot
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("shcore.dll")] public static extern int SetProcessDpiAwareness(int v);
}
'@

# 不设 DPI 感知的话，拷出来的窗口图会被系统按 96 DPI 拉伸，字全糊。
try { $null = [U0Shot]::SetProcessDpiAwareness(2) } catch { }

function Get-TopWindows {
    param([int] $ProcessId)
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
    return [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, $cond)
}

function Wait-PreviewWindow {
    param([int] $ProcessId, [int] $Tries = 80)
    for ($i = 0; $i -lt $Tries; $i++) {
        Start-Sleep -Milliseconds 250
        foreach ($w in Get-TopWindows -ProcessId $ProcessId) {
            $id = $w.Current.AutomationId
            if ($id -eq 'Preview_Window') { return $w }
        }
    }
    return $null
}

function Save-WindowShot {
    param($Window, [string] $Name)

    $h = [IntPtr] $Window.Current.NativeWindowHandle
    $null = [U0Shot]::ShowWindow($h, 9)          # SW_RESTORE
    $null = [U0Shot]::BringWindowToTop($h)
    $null = [U0Shot]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 900

    $r = New-Object U0Shot+RECT
    if (-not [U0Shot]::GetWindowRect($h, [ref] $r)) { throw "拿不到窗口矩形 $Name" }

    $w = $r.Right - $r.Left
    $hh = $r.Bottom - $r.Top
    if ($w -le 0 -or $hh -le 0) { throw "窗口矩形不合法 $Name ：${w}x${hh}" }

    $bmp = New-Object System.Drawing.Bitmap $w, $hh
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size $w, $hh))
    $g.Dispose()

    $path = Join-Path $OutDir $Name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()

    $info = Get-Item -LiteralPath $path
    Write-Output ("SHOT {0} {1}x{2} {3} B" -f $Name, $w, $hh, $info.Length)
    return $path
}

function Save-RectShot {
    param([System.Windows.Rect] $Rect, [string] $Name)

    $w = [int] [Math]::Round($Rect.Width)
    $h = [int] [Math]::Round($Rect.Height)
    if ($w -le 4 -or $h -le 4) { throw "矩形太小 $Name ：${w}x${h}" }

    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int] $Rect.Left, [int] $Rect.Top, 0, 0, (New-Object System.Drawing.Size $w, $h))
    $g.Dispose()

    $path = Join-Path $OutDir $Name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()

    $info = Get-Item -LiteralPath $path
    Write-Output ("SHOT {0} {1}x{2} {3} B" -f $Name, $w, $h, $info.Length)
}

function Find-ById {
    param($Window, [string] $Id)
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    return $Window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

$results = @()

foreach ($style in @('A', 'B', 'C', 'D')) {
    $proc = Start-Process -FilePath $Exe -ArgumentList @('--ui-preview', $style) -PassThru
    try {
        $win = Wait-PreviewWindow -ProcessId $proc.Id
        if (-not $win) { throw "风格 $style 的样稿窗没出来" }

        $file = "u0-style-$($style.ToLower()).png"
        $null = Save-WindowShot -Window $win -Name $file

        # 排班表特写：用卡片首尾两个文本元素的位置算外框。
        # Border 和 Grid 是纯布局元素，不进 UIA 树，取不到它们的矩形；
        # 标题和「加一条班次」都在树里，两个矩形的并集就是这张卡。
        $head = Find-ById -Window $win -Id 'Preview_Schedule_Title'
        $tail = Find-ById -Window $win -Id 'Preview_Schedule_AddText'
        if (-not $head -or -not $tail) { throw "风格 $style 找不到排班表卡的上下沿" }
        $hr = $head.Current.BoundingRectangle
        $tr = $tail.Current.BoundingRectangle
        $left = [Math]::Min($hr.Left, $tr.Left) - 26
        $top = $hr.Top - 22
        $right = [Math]::Max($hr.Right, $tr.Right) + 26
        $bottom = $tr.Bottom + 18
        $padded = New-Object System.Windows.Rect($left, $top, ($right - $left), ($bottom - $top))
        $null = Save-RectShot -Rect $padded -Name "u0-schedule-$($style.ToLower()).png"

        # 顶部那排按钮里，当前风格应该是选中态——顺便确认切换条真的画出来了。
        $btns = @()
        $cond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Button)
        $found = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
        foreach ($b in $found) {
            if ($b.Current.AutomationId -like 'Preview_Style_*') { $btns += $b.Current.AutomationId }
        }
        Write-Output ("STYLES {0} buttons={1}" -f $style, ($btns -join ','))

        $results += [pscustomobject]@{ Style = $style; File = $file; Buttons = $btns.Count }
    }
    finally {
        # Process.Kill(bool) 在 PowerShell 5.1 里调不到（找不到只带一个参数的重载），
        # 所以走 Stop-Process。这一步不做干净，exe 会被锁住，下一次编译直接失败。
        try {
            if (-not $proc.HasExited) {
                Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
                $null = $proc.WaitForExit(3000)
            }
        }
        catch { }
    }
}

# 切换必须真的生效：在 A 那扇窗上点 B，然后确认窗口底色从浅色变成了深色。
# 只断言「按钮存在」是不够的——按钮在但点了没反应，正是一眼看不出来的那类坏。
$proc = Start-Process -FilePath $Exe -ArgumentList @('--ui-preview', 'A') -PassThru
try {
    $win = Wait-PreviewWindow -ProcessId $proc.Id
    if (-not $win) { throw '切换验证：样稿窗没出来' }

    $h = [IntPtr] $win.Current.NativeWindowHandle
    $rect = New-Object U0Shot+RECT
    $null = [U0Shot]::GetWindowRect($h, [ref] $rect)
    $null = Save-WindowShot -Window $win -Name 'u0-switch-before.png'

    $target = Find-ById -Window $win -Id 'Preview_Style_DeepDark'
    if (-not $target) { throw '切换验证：找不到 B 那个按钮' }
    $invoke = $target.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $invoke.Invoke()
    Start-Sleep -Milliseconds 700

    $null = Save-WindowShot -Window $win -Name 'u0-switch-after.png'

    # 读底色：切到深色之后，窗口下半部的背景应该明显变暗。
    # 采样点要落在客户区里——取窗口顶端附近会打到白色标题栏，
    # 亮度永远是 240 左右，那样的断言只会把「切换成功」判成失败。
    Add-Type -AssemblyName System.Drawing
    $probe = New-Object System.Drawing.Bitmap 1, 1
    $g = [System.Drawing.Graphics]::FromImage($probe)
    $gy = $rect.Bottom - 60
    $gx = $rect.Left + 60
    $g.CopyFromScreen($gx, $gy, 0, 0, (New-Object System.Drawing.Size 1, 1))
    $g.Dispose()
    $px = $probe.GetPixel(0, 0)
    $probe.Dispose()
    $lum = [int] (($px.R * 299 + $px.G * 587 + $px.B * 114) / 1000)
    Write-Output ("SWITCH after=#{0:X2}{1:X2}{2:X2} lum={3}" -f $px.R, $px.G, $px.B, $lum)
    if ($lum -gt 120) { throw "切换没生效：切到深色之后底色还是亮的（lum=$lum）" }
    Write-Output 'SWITCH ok'
}
finally {
    try {
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            $null = $proc.WaitForExit(3000)
        }
    }
    catch { }
}

Write-Output "OUTDIR $OutDir"
foreach ($r in $results) { Write-Output ("DONE {0} {1} buttons={2}" -f $r.Style, $r.File, $r.Buttons) }
