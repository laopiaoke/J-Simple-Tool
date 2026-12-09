# 起一个沙箱 App（独立 shell.json + 独立凭证/日志目录），打开米游社面板，
# 点「扫码登录」，把登录窗留在屏幕上等人扫。进程不杀，PID 与目录写进 %TEMP%\b1-live.json。
param(
    [string]$Tag = 'live'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$src = @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class B1LiveNative {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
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
if (-not ('B1LiveNative' -as [type])) { Add-Type -TypeDefinition $src -Language CSharp }
$null = [B1LiveNative]::SetProcessDpiAwarenessContext([IntPtr](-4))

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

$exe = (Get-ChildItem (Join-Path $repo 'src\DragonButler.App\bin\Release') -Recurse -Filter JSimpleTool.exe |
        Select-Object -First 1).FullName
if (-not $exe) { throw '找不到 JSimpleTool.exe，先 dotnet build src\DragonButler.App -c Release' }

$dir = Join-Path $env:TEMP ('b1live-' + $Tag + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
New-Item -ItemType Directory -Force -Path $dir | Out-Null
$settings = Join-Path $dir 'shell.json'
$obj = [ordered]@{
    Mode              = 1
    Theme             = 'dark'
    NoProgressMinutes = 10
    ScheduleEnabled   = $false
    ScheduleTime      = '02:00'
    AutoStartEnabled  = $false
    ShutdownEnabled   = $false
    MuteEnabled       = $false
    ScreenOffEnabled  = $false
}
[System.IO.File]::WriteAllText($settings, ($obj | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.WorkingDirectory = Split-Path $exe
$psi.UseShellExecute = $false
$psi.EnvironmentVariables['DRAGONBUTLER_SHELL_SETTINGS'] = $settings
$psi.EnvironmentVariables['DRAGONBUTLER_AUTOSTART_OFF'] = '1'
$psi.EnvironmentVariables['DRAGONBUTLER_MIYOUSHE_SECRET'] = (Join-Path $dir 'miyoushe.secret')
$psi.EnvironmentVariables['DRAGONBUTLER_MIYOUSHE_LOG'] = (Join-Path $dir 'miyoushe.log')
$p = [System.Diagnostics.Process]::Start($psi)

for ($i = 0; $i -lt 80; $i++) {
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
Start-Sleep -Milliseconds 600

$btn = $root.FindFirst($TS::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Launcher_Card_Miyoushe')))
if (-not $btn) { throw '找不到米游社卡片' }
$pat = $null
if ($btn.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke() }
else { throw '米游社卡片不支持 Invoke' }
Start-Sleep -Milliseconds 1500

$panel = $null
foreach ($h in [B1LiveNative]::OwnedBy([uint32]$p.Id)) {
    $el = $AE::FromHandle($h)
    if ($el.Current.Name -eq '米游社') { $panel = $el; break }
}
if (-not $panel) { throw '米游社面板没出现' }

$login = $panel.FindFirst($TS::Descendants,
    (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Miyoushe_LoginButton')))
if (-not $login) { throw '找不到 Miyoushe_LoginButton' }
$pat2 = $null
if ($login.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat2)) { $pat2.Invoke() }
else { throw '登录按钮不支持 Invoke' }

# 等登录窗（最多 30 秒；网络慢时要拉二维码）
$win = $null
for ($i = 0; $i -lt 150; $i++) {
    foreach ($h in [B1LiveNative]::OwnedBy([uint32]$p.Id)) {
        $el = $AE::FromHandle($h)
        if ($el.Current.Name -eq '登录米游社') { $win = $el; break }
    }
    if ($win) { break }
    Start-Sleep -Milliseconds 200
}
if (-not $win) {
    $state = $panel.FindFirst($TS::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'Miyoushe_StateText')))
    $msg = if ($state) { $state.Current.Name } else { '(读不到状态行)' }
    Write-Output ('LOGIN_WINDOW_MISSING 状态行=' + $msg)
} else {
    $h = [IntPtr]$win.Current.NativeWindowHandle
    $null = [B1LiveNative]::BringWindowToTop($h)
    $null = [B1LiveNative]::SetForegroundWindow($h)
    Write-Output ('LOGIN_WINDOW_OK handle=' + $h)
}

$rec = [ordered]@{
    pid      = $p.Id
    exe      = $exe
    dir      = $dir
    log      = (Join-Path $dir 'miyoushe.log')
    secret   = (Join-Path $dir 'miyoushe.secret')
    settings = $settings
}
($rec | ConvertTo-Json) | Set-Content -Path (Join-Path $env:TEMP 'b1-live.json') -Encoding UTF8
Write-Output ('PID=' + $p.Id)
Write-Output ('DIR=' + $dir)
