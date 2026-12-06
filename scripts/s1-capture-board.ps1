param(
    [string]$OutDir = ""
)

# 排班表窗口截图（任务 3 / #S1 交付证据）
#
# 为什么另写一支：整屏截图里 320 宽的长条 + 连体功能窗，排班表那几行字小到看不清。
# 这里按窗口矩形裁出来，两张：
#   正常状态  —— 只有内置那两条，时间是只读文字
#   编辑状态  —— 自己加的那条，时间是输入框 + 「改」按钮
#
# 排班表排在整页最下方，UIA 的 ScrollPattern 在这扇窗上不起作用（滚了之后截出来
# 内容没变），所以照用户的做法来：指针放到窗口中间，往下滚滚轮，滚到滚不动为止。
#
# 用完会把自定义班次和设置都还原，不留痕迹。

$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $env:TEMP 'dragon-butler-v2\s1-shots' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$Exe = Join-Path $Root 'src\DragonButler.App\bin\Release\net8.0-windows\JSimpleTool.exe'
if (-not (Test-Path $Exe)) { throw "找不到 JSimpleTool.exe，先 dotnet build 一次。" }

$Settings = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json'

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class S1Shot {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, int data, IntPtr extra);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr wp, IntPtr lp);
    public static IntPtr MakeLParam(int x, int y) { return (IntPtr)((y << 16) | (x & 0xFFFF)); }    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@ -Language CSharp

$null = [S1Shot]::SetProcessDpiAwarenessContext([IntPtr](-4))

$AE = [System.Windows.Automation.AutomationElement]

function Find-ById($root, [string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-OrNull($root, [string]$id) {
    try { return Find-ById $root $id } catch { return $null }
}

function Invoke-El($el) {
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Set-Value($el, [string]$text) {
    $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
}

function Top-Window([int]$pid_) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $pid_)
    $all = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    foreach ($w in $all) {
        if ($null -ne (Find-OrNull $w 'Shift_Summary') -or $null -ne (Find-OrNull $w 'Launcher_Card_Dragon')) { return $w }
    }
    return $null
}

function Wait-ShiftWindow($proc) {
    for ($i = 0; $i -lt 60; $i++) {
        foreach ($w in $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
                (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $proc.Id)))) {
            if ($null -ne (Find-OrNull $w 'Shift_Summary')) { return $w }
        }
        Start-Sleep -Milliseconds 250
    }
    return $null
}

function Scroll-ToBoard($window) {
    # 排班表排在页面中段，内容比窗口高。试过的几条路：ScrollItemPattern、滚动条
    # RangeValue、滚轮消息都不动；只有外层 ScrollPattern 真起作用（它会让布局重算，
    # extent 跟着变，所以一次到底不成立）。
    #
    # 判据用「相对窗口上沿的偏移」而不是屏幕坐标——这扇窗会被主程序重新停泊
    # （实测量的时候在 y=4，截图时已经挪到 y=90），拿绝对坐标判会谎报通过，
    # 截出来的图里标题已经跑出画面。
    $h = [IntPtr]$window.Current.NativeWindowHandle
    $null = [S1Shot]::MoveWindow($h, 60, 4, 1000, 900, $true)
    Start-Sleep -Milliseconds 1200

    $outer = $null
    foreach ($el in $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)) {
        try {
            $sp = $null
            if (-not $el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp)) { continue }
            if (-not $sp.Current.VerticallyScrollable) { continue }
            if ($null -eq $outer) { $outer = $el }
        } catch { }
    }
    if ($null -eq $outer) { Write-Host '  no-scroller'; return $false }
    $spOuter = $outer.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)

    $titleCond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty, '排班表')

    $best = -1
    foreach ($pct in @(100, 96, 92, 88, 84, 80, 76, 72, 68, 64, 60, 56, 52, 48)) {
        $spOuter.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $pct)
        Start-Sleep -Milliseconds 500

        $r = New-Object S1Shot+RECT
        if (-not [S1Shot]::GetWindowRect($h, [ref]$r)) { continue }
        $title = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $titleCond)
        if ($null -eq $title) { continue }
        $tb = $title.Current.BoundingRectangle
        $rel = $tb.Top - $r.Top
        $addEl = Find-OrNull $window 'Shift_Add'
        $tailIn = $false
        if ($null -ne $addEl) {
            $ab = $addEl.Current.BoundingRectangle
            $tailIn = ($ab.Bottom -le $r.Bottom - 10) -and ($ab.Top -ge $r.Top)
        }
        Write-Host ("  pct={0} rel={1:N0} tailIn={2}" -f $pct, $rel, $tailIn)
        # 标题离上沿 130–320 像素：既不会贴边被标题栏压住，也不至于把表推下去。
        if ($rel -ge 130 -and $rel -le 320 -and $tailIn) { return $true }
        if ($rel -ge 0 -and $tailIn -and $best -lt 0) { $best = $pct }
    }
    if ($best -ge 0) {
        $spOuter.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, $best)
        Start-Sleep -Milliseconds 500
        return $true
    }
    return $false
}
function Shot-Window($window, [string]$name) {
    $h = [IntPtr]$window.Current.NativeWindowHandle
    $r = New-Object S1Shot+RECT
    if (-not [S1Shot]::GetWindowRect($h, [ref]$r)) { throw "拿不到窗口矩形" }
    $null = [S1Shot]::BringWindowToTop($h)
    $null = [S1Shot]::SetForegroundWindow($h)
    Start-Sleep -Milliseconds 900

    $w = $r.Right - $r.Left
    $hh = $r.Bottom - $r.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $hh)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, (New-Object System.Drawing.Size($w, $hh)))
    $path = Join-Path $OutDir $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    "shot=$path rect=$($r.Left),$($r.Top) ${w}x${hh} bytes=$((Get-Item $path).Length)"
}

$backup = "$Settings.bak-shot"
$hadSettings = Test-Path $Settings
if ($hadSettings) { Copy-Item $Settings $backup -Force }

$proc = Start-Process -FilePath $Exe -PassThru
$main = $null
for ($i = 0; $i -lt 120; $i++) {
    Start-Sleep -Milliseconds 250
    $main = Top-Window $proc.Id
    if ($null -ne $main) { break }
}
if ($null -eq $main) { throw "12 秒内没等到主窗口。" }
Start-Sleep -Seconds 2

$card = Find-ById $main 'Launcher_Card_Dragon'
if ($null -eq $card) { throw "找不到「一条龙」卡片。" }
Invoke-El $card
Start-Sleep -Seconds 2

$shift = Wait-ShiftWindow $proc
if ($null -eq $shift) { throw "没等到排班表那扇窗。" }

try {
    $s = Get-Content $Settings -Raw -Encoding UTF8 | ConvertFrom-Json
    "rules-before=$((@($s.Rules | ForEach-Object { $_.Id })) -join ',')"

    $null = Scroll-ToBoard $shift
    Shot-Window $shift 's1-board-normal.png'

    # 编辑状态：加一条自己的（时间是输入框 + 「改」按钮）
    $slot = (Get-Date).AddMinutes(37).ToString('HH:mm')
    Set-Value (Find-ById $shift 'Shift_NewTime') $slot
    Start-Sleep -Milliseconds 250
    Invoke-El (Find-ById $shift 'Shift_Add')
    Start-Sleep -Seconds 1
    $null = Scroll-ToBoard $shift
    Shot-Window $shift 's1-board-editing.png'
    "slot=$slot"
}
finally {
    try { $shift.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch { }
    try { $proc.CloseMainWindow() | Out-Null } catch { }
    Start-Sleep -Milliseconds 900
    try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
    try {
        $s = Get-Content $Settings -Raw -Encoding UTF8 | ConvertFrom-Json
        $s.Rules = @($s.Rules | Where-Object { $_.Id -ne 'custom-1' })
        [System.IO.File]::WriteAllText($Settings, ($s | ConvertTo-Json -Depth 12), (New-Object System.Text.UTF8Encoding($false)))
    } catch { }
    if ($hadSettings -and (Test-Path $backup)) { Copy-Item $backup $Settings -Force; Remove-Item $backup -Force }
}
exit 0
