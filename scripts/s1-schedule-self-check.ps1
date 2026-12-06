param(
    [string]$Only = "",
    [int]$WaitMinutes = 6
)

# 排班表真机自测（任务 3 / #S1）
#
# 只做任务书点名的那五步，别的都不碰：
#   1 到点真执行   2 改时间   3 删   4 关   5 重启还在
#
# 为什么可以不用等到半夜：排班表认的是「时:分」，设成一分钟后到点就真触发。
# 验的是「到点有没有真的开跑、表上有没有记号」，跑起来之后看到 BGI 日志动了就收工。

$ErrorActionPreference = 'Stop'

$Root = Split-Path -Parent $PSScriptRoot
$Exe = Join-Path $Root 'src\DragonButler.App\bin\Release\net8.0-windows\JSimpleTool.exe'
if (-not (Test-Path $Exe)) {
    $Exe = Join-Path $Root 'src\DragonButler.App\bin\Release\net8.0-windows\win-x64\JSimpleTool.exe'
}
if (-not (Test-Path $Exe)) { throw "找不到 JSimpleTool.exe，先 dotnet build 一次。" }

$Settings = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\shell.json'
$Evidence = Join-Path $env:LOCALAPPDATA 'DragonButler\v2\s1-evidence'
$BgiLogDir = 'C:\APP\BetterGI\log'

New-Item -ItemType Directory -Force -Path $Evidence | Out-Null

$script:Failures = New-Object System.Collections.Generic.List[string]

function Note([string]$text) { Write-Host "  $text" }
function Step([string]$text) { Write-Host ""; Write-Host "== $text" }

function Check([string]$name, [bool]$ok, [string]$detail = "") {
    if ($ok) {
        Write-Host "  PASS  $name"
    } else {
        Write-Host "  FAIL  $name  $detail"
        $script:Failures.Add($name)
    }
}

# ---- UIA 小工具 ----
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class S1Win {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@ -Language CSharp

$AE = [System.Windows.Automation.AutomationElement]

function Find-ById($root, [string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-OrNull($root, [string]$id) {
    try { return Find-ById $root $id } catch { return $null }
}

function Text-Of($el) {
    if ($null -eq $el) { return "" }
    try { return [string]$el.Current.Name } catch { return "" }
}

# TextBox 的 Name 是 AutomationProperties.Name（人话标签），不是框里的字。
# 要读「框里现在写着几点」必须走 ValuePattern，否则读到的是「10:49 开跑一条龙 的时间」。
function Value-Of($el) {
    if ($null -eq $el) { return "" }
    try {
        $p = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        return [string]$p.Current.Value
    } catch {
        return (Text-Of $el)
    }
}

function Invoke-El($el) {
    $p = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $p.Invoke()
}

function Set-Value($el, [string]$text) {
    $p = $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $p.SetValue($text)
}

function Top-Window([int]$pid_) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $pid_)
    $all = $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
    foreach ($w in $all) {
        if ($null -ne (Find-OrNull $w 'Shift_Summary') -or $null -ne (Find-OrNull $w 'Launcher_Card_Dragon')) { return $w }
    }
    return $null
}

function Start-App {
    $p = Start-Process -FilePath $Exe -PassThru
    for ($i = 0; $i -lt 120; $i++) {
        Start-Sleep -Milliseconds 250
        $w = Top-Window $p.Id
        if ($null -ne $w) { return @{ Proc = $p; Window = $w } }
    }
    throw "12 秒内没等到主窗口。"
}

function Stop-App($session) {
    try { $session.Window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() } catch { }
    try { if (-not $session.Proc.HasExited) { $session.Proc.WaitForExit(5000) } } catch { }
    try { if (-not $session.Proc.HasExited) { $session.Proc.Kill() } } catch { }
}

function Shot([string]$tag) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap($b.Width, $b.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $path = Join-Path $Evidence $tag
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Note "截图 $path"
}

function Load-Settings {
    if (-not (Test-Path $Settings)) { return $null }
    return Get-Content $Settings -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Save-Settings($obj) {
    $json = $obj | ConvertTo-Json -Depth 12
    [System.IO.File]::WriteAllText($Settings, $json, (New-Object System.Text.UTF8Encoding($false)))
}

function Rules-Summary {
    $s = Load-Settings
    if ($null -eq $s) { return "(no settings)" }
    return (($s.Rules | ForEach-Object { "$($_.Id)@$($_.Trigger.Time):$(($_.Actions | ForEach-Object { $_.Kind }) -join '+')=en$($_.Enabled)" }) -join ' | ')
}

function Bgi-Log-Stamp {
    if (-not (Test-Path $BgiLogDir)) { return @() }
    return @(Get-ChildItem $BgiLogDir -Filter *.log -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 |
        ForEach-Object { @{ Path = $_.FullName; Length = $_.Length; Time = $_.LastWriteTime } })
}

# ================= 准备 =================
Step "准备"
$backup = "$Settings.bak-s1"
if (Test-Path $Settings) { Copy-Item $Settings $backup -Force; Note "设置已备份到 $backup" }
Note "当前：$(Rules-Summary)"

$app = Start-App
Note "程序起来了 pid=$($app.Proc.Id)"
Start-Sleep -Seconds 2

# 打开「一条龙」那扇窗：排班表在里面
$card = Find-ById $app.Window 'Launcher_Card_Dragon'
if ($null -eq $card) { throw "找不到「一条龙」卡片。" }
Invoke-El $card
Start-Sleep -Seconds 2

$shiftWindow = $null
for ($i = 0; $i -lt 40; $i++) {
    foreach ($w in $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $app.Proc.Id)))) {
        if ($null -ne (Find-OrNull $w 'Shift_Summary')) { $shiftWindow = $w; break }
    }
    if ($null -ne $shiftWindow) { break }
    Start-Sleep -Milliseconds 250
}
if ($null -eq $shiftWindow) { throw "没等到排班表那扇窗。" }
Note "排班表窗到了"

$wantA = $true
$wantB = $true
if ($Only) { $wantA = $Only -match 'A'; $wantB = $Only -match 'B' }

# ================= A：到点真执行 =================
if ($wantA) {
    Step "A 到点真执行"

    # 前提：BetterGI 必须处于「没在跑」的状态。
    # 实测（2026-12-06）：BGI 是单实例的——已经有一个在跑时，再 Start-Process 带
    # startOneDragon 拉起来的新实例会立刻退出、参数丢掉，一条龙根本不会开始。
    # 那种情况 A 段必然判「没开跑」，但根因不在排班表，所以先拦住。
    # 按任务书「真实软件验收」：不替用户关程序，报出来让人自己关。
    $runningBgi = @(Get-Process BetterGI -ErrorAction SilentlyContinue)
    if ($runningBgi.Count -gt 0) {
        Check 'A/前提_BetterGI 不在运行' $false ("已经有一个 BetterGI 在跑（pid " +
            (($runningBgi | ForEach-Object { $_.Id }) -join ',') +
            "）。BGI 是单实例的，这种状态下到点拉起来的实例会立刻退出、不跑一条龙。先把它关掉再跑这一段。")
    } else {
        Check 'A/前提_BetterGI 不在运行' $true
    }

    $at = (Get-Date).AddMinutes(1)
    $slot = $at.ToString('HH:mm')
    Note "排一条 $slot"

    Set-Value (Find-ById $shiftWindow 'Shift_NewTime') $slot
    Start-Sleep -Milliseconds 200
    Invoke-El (Find-ById $shiftWindow 'Shift_Add')
    Start-Sleep -Seconds 1

    $rowTime = Find-OrNull $shiftWindow "Shift_Time_custom-1"
    Check 'A/表上多了一行' ($null -ne $rowTime) "实际 $(Text-Of $rowTime)"
    Check 'A/行上时间对得上' ((Value-Of $rowTime) -eq $slot) "实际 $(Value-Of $rowTime)"

    $saved = Rules-Summary
    Note "文件里：$saved"
    Check 'A/文件里也有一条' ($saved -match "custom-1@$slot") $saved

    Shot 's1-01-armed.png'

    $before = Bgi-Log-Stamp
    $beforeLen = if ($before.Count -gt 0) { $before[0].Length } else { 0 }
    $beforePids = @(Get-Process BetterGI -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })

    # 判「真开了」不能只看 BGI 日志长度：BGI 的日志是带缓冲写的，一条龙跑起来之后
    # 可能几分钟才落一次盘（2026-12-06 实测：11:01 启动那批写完就停住了，一直到进程
    # 结束才把中间那些行 flush 出来）。所以三个判据取其一：新进程出现、界面进入运行中、
    # 日志长度增长。进程出现是最硬的那一条——它证明到点那一刻真的把程序拉起来了。
    Note "等它到点（最多 $WaitMinutes 分钟）…"
    $fired = $false
    $firedWhy = ""
    $deadline = (Get-Date).AddMinutes($WaitMinutes)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 5
        $bgiNow = @(Get-Process BetterGI -ErrorAction SilentlyContinue)
        $fresh = @($bgiNow | Where-Object { $beforePids -notcontains $_.Id })
        if ($fresh.Count -gt 0) {
            $fired = $true
            $firedWhy = "BetterGI 起来了（pid " + (($fresh | ForEach-Object { $_.Id }) -join ",") + "）"
            Note $firedWhy
            break
        }
        $stateText = Text-Of (Find-OrNull $shiftWindow "Bgi_StateText")
        if ($stateText -match "运行中") {
            $fired = $true
            $firedWhy = "界面进入「" + $stateText + "」"
            Note $firedWhy
            break
        }
        $nowStamp = Bgi-Log-Stamp
        $nowLen = if ($nowStamp.Count -gt 0) { $nowStamp[0].Length } else { 0 }
        if ($nowLen -gt $beforeLen) {
            $fired = $true
            $firedWhy = "BGI 日志开始长了（" + $beforeLen + " → " + $nowLen + "）"
            Note $firedWhy
            break
        }
    }

    Check 'A/到点真的开跑了' $fired ("等到 " + $slot + " 之后既没看到 BetterGI 起来，界面也没进运行中：" + $firedWhy)

    Start-Sleep -Seconds 5
    $rowAfter = Find-OrNull $shiftWindow "Shift_Time_custom-1"
    Shot 's1-02-fired.png'

    # 表上「今天跑过」的记号：同一行里那个说明文字
    $markFound = $false
    foreach ($t in $shiftWindow.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)))) {
        $n = Text-Of $t
        if ($n -match '今天.*跑过') { $markFound = $true; Note "记号：$n"; break }
    }
    Check 'A/表上留了「今天跑过」' $markFound

    # 收工：停下来，别让它真把一整趟跑完占着机器
    $stop = Find-OrNull $shiftWindow 'Bgi_Stop'
    if ($null -ne $stop) { Invoke-El $stop; Note "点了停下" }
    Start-Sleep -Seconds 3
}

# ================= B：改时间 / 删 / 关 / 重启 =================
if ($wantB) {
    # B 段不依赖 A 段留下的东西：A 段收尾会把设置还原掉，单独跑 B 时表里没有自定义班次。
    # 自己排一条（放到 45 分钟之后，这一段跑完也不会到点，免得干扰观感）。
    Step "B 准备一条自定义班次"
    $seedSlot = (Get-Date).AddMinutes(45).ToString("HH:mm")
    Set-Value (Find-ById $shiftWindow "Shift_NewTime") $seedSlot
    Start-Sleep -Milliseconds 200
    Invoke-El (Find-ById $shiftWindow "Shift_Add")
    Start-Sleep -Seconds 1
    Check "B/先有一条可改的班次" ($null -ne (Find-OrNull $shiftWindow "Shift_Time_custom-1")) ("排在 " + $seedSlot)

    Step "B 改时间"
    $newSlot = (Get-Date).AddMinutes(2).ToString('HH:mm')
    $box = Find-OrNull $shiftWindow 'Shift_Time_custom-1'
    if ($null -ne $box) {
        Set-Value $box $newSlot
        Start-Sleep -Milliseconds 300
        $save = Find-OrNull $shiftWindow 'Shift_Save_custom-1'
        if ($null -ne $save) { Invoke-El $save; Start-Sleep -Seconds 1 }
        $again = Value-Of (Find-OrNull $shiftWindow 'Shift_Time_custom-1')
        Check 'B/改完行上是新时间' ($again -eq $newSlot) "实际 $again"
        Check 'B/文件里也改了' ((Rules-Summary) -match "custom-1@$newSlot") (Rules-Summary)
    } else {
        Check 'B/找到那一行' $false
    }

    Step "B 关掉一个班次"
    $toggle = Find-OrNull $shiftWindow 'Shift_Enabled_custom-1'
    if ($null -ne $toggle) {
        $tp = $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $tp.Toggle()
        Start-Sleep -Seconds 1
        Check 'B/关掉之后行还在' ((Rules-Summary) -match 'custom-1') (Rules-Summary)
        Check 'B/关掉之后文件里是关着的' ((Rules-Summary) -match 'custom-1@[0-9:]+:StartRun=enFalse') (Rules-Summary)
        $tp.Toggle()
        Start-Sleep -Milliseconds 500
    } else {
        Check 'B/找到那个开关' $false
    }

    Step "B 重启还在"
    Stop-App $app
    Start-Sleep -Seconds 2
    $app = Start-App
    Start-Sleep -Seconds 2
    Invoke-El (Find-ById $app.Window 'Launcher_Card_Dragon')
    Start-Sleep -Seconds 2
    $shiftWindow = $null
    for ($i = 0; $i -lt 40; $i++) {
        foreach ($w in $AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
                (New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $app.Proc.Id)))) {
            if ($null -ne (Find-OrNull $w 'Shift_Summary')) { $shiftWindow = $w; break }
        }
        if ($null -ne $shiftWindow) { break }
        Start-Sleep -Milliseconds 250
    }
    $persist = Value-Of (Find-OrNull $shiftWindow 'Shift_Time_custom-1')
    Check 'B/重启后那一行还在' ($persist -eq $newSlot) "实际 $persist"
    Shot 's1-03-restart.png'

    Step "B 删掉"
    $del = Find-OrNull $shiftWindow 'Shift_Delete_custom-1'
    if ($null -ne $del) {
        Invoke-El $del
        Start-Sleep -Milliseconds 600
        Check 'B/第一下只是问一句' ($null -ne (Find-OrNull $shiftWindow 'Shift_Delete_custom-1')) ""
        Invoke-El (Find-OrNull $shiftWindow 'Shift_Delete_custom-1')
        Start-Sleep -Seconds 1
        Check 'B/第二下才删' ($null -eq (Find-OrNull $shiftWindow 'Shift_Time_custom-1')) ""
        Check 'B/文件里也删了' (-not ((Rules-Summary) -match 'custom-1')) (Rules-Summary)
    } else {
        Check 'B/找到删按钮' $false
    }
    Shot 's1-04-deleted.png'
}

# ================= 收尾 =================
Step "收尾"
Stop-App $app
try {
    $s = Load-Settings
    if ($null -ne $s) {
        $s.Rules = @($s.Rules | Where-Object { $_.Id -ne 'custom-1' })
        Save-Settings $s
    }
} catch { }
if (Test-Path $backup) { Copy-Item $backup $Settings -Force; Note "设置已还原" }

Write-Host ""
Write-Host "失败条数：$($script:Failures.Count)"
if ($script:Failures.Count -gt 0) {
    $script:Failures | ForEach-Object { Write-Host "  - $_" }
    exit 1
}
exit 0
