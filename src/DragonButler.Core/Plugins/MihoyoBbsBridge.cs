using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

[assembly: InternalsVisibleTo("DragonButler.Core.Tests")]

namespace DragonButler.Core.Plugins;

/// <summary>外部 MihoyoBBSTools 桥接器的位置与超时配置。</summary>
public sealed record MihoyoBbsBridgeOptions
{
    /// <summary>MihoyoBBSTools 包根目录（整包导入后的 <c>MihoyoBBSTools\</c> 目录）。</summary>
    public required string PackageDir { get; init; }

    /// <summary>可选 Python 解释器覆盖。默认用包内 <c>venv\python.exe</c>（与 ABGI 一致）。</summary>
    public string? PythonPath { get; init; }

    /// <summary>临时工作根目录。每次运行在其下建独立子目录，用完整个删掉。</summary>
    public string? WorkRootDir { get; init; }

    /// <summary>单次运行超时，超时即杀整个进程树。默认 5 分钟。</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);
}

/// <summary>
/// 交给外部包的一次签到凭证与开关。
/// <b>隐藏行为申报</b>：包原版默认会「看帖/点赞/取消赞/分享」，
/// 这里默认 <see cref="EnableCommunitySocial"/> = false——只签到，不替用户做社交动作。
/// </summary>
public sealed record MihoyoBbsAccountInput
{
    public string Cookie { get; init; } = "";
    public string Stoken { get; init; } = "";
    public string Stuid { get; init; } = "";
    public string Mid { get; init; } = "";
    public string DeviceId { get; init; } = "";

    /// <summary>是否跑米游社社区签到（含获取任务列表）。</summary>
    public bool EnableCommunityCheckin { get; init; } = true;

    /// <summary>社区签到版块 id，默认 [5, 2]（大别野、原神），与包默认一致。</summary>
    public int[] CheckinForumIds { get; init; } = [5, 2];

    /// <summary>是否顺带做看帖/点赞/取消赞/分享。默认 false，需用户明确开启。</summary>
    public bool EnableCommunitySocial { get; init; }

    /// <summary>是否跑国服原神每日签到（event/luna）。</summary>
    public bool EnableGenshinCheckin { get; init; } = true;
}

/// <summary>一次外部签到运行的结果。</summary>
public sealed record MihoyoBbsRunResult
{
    /// <summary>0 成功 / 1 失败 / 2 部分成功 / 3 触发验证码 / -1 进程或宿主层异常（含超时取消）。</summary>
    public int Status { get; init; } = -1;

    /// <summary>只有 Status == 0 才算全成（部分成功 Status=2 也不算 Success）。</summary>
    public bool Success => Status == 0;

    public string Message { get; init; } = "";
    public int ExitCode { get; init; } = -1;
    public bool TimedOut { get; init; }
    public TimeSpan Elapsed { get; init; }
}

/// <summary>
/// 调用「单独导入」的第三方 MihoyoBBSTools 包（不打散、不改包内任何文件）。
/// 目录与 runner 约定和 ABGI（老王 auto-bgi）一致；本类只做宿主侧进程拉起、临时配置与回执解析、
/// 清理与脱敏，不含任何米游社协议 URL、盐或签名代码。位于 <c>Core/Plugins/</c>，不在插件 ALC 内调 Process。
/// </summary>
public sealed class MihoyoBbsBridge
{
    private const string RunnerName = ".abgi_mihoyo_account_runner.py";
    private const string ResultPrefix = "__ABGI_MYS_RESULT__";

    private readonly MihoyoBbsBridgeOptions _options;

    /// <summary>仅单元测试替换进程启动器用；生产始终为 null。</summary>
    internal static Func<ProcessStartInfo, Process?>? ProcessStarterOverride;

    public MihoyoBbsBridge(MihoyoBbsBridgeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    public static string DefaultPackageDir => MihoyoBbsPackageImporter.DefaultPackageDir;

    /// <summary>把第三方原 zip 单独导入为完整 MihoyoBBSTools 目录，详见 <see cref="MihoyoBbsPackageImporter.Import"/>。</summary>
    public static string ImportPackage(string zipPath, string? destinationRoot = null)
        => MihoyoBbsPackageImporter.Import(zipPath, destinationRoot);

    /// <summary>生成传给包内 runner 的账号配置（JSON 格式，PyYAML 可直接解析）。</summary>
    public static string BuildAccountConfigJson(MihoyoBbsAccountInput input)
        => MihoyoBbsAccountConfig.BuildJson(input);

    public async Task<MihoyoBbsRunResult> RunAsync(MihoyoBbsAccountInput account, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        var sw = Stopwatch.StartNew();
        string pkg = Path.GetFullPath(_options.PackageDir);
        string python = string.IsNullOrWhiteSpace(_options.PythonPath)
            ? Path.Combine(pkg, "venv", "python.exe")
            : _options.PythonPath;
        string runner = Path.Combine(pkg, RunnerName);

        if (!Directory.Exists(pkg) || !File.Exists(Path.Combine(pkg, "main.py")) || !File.Exists(runner))
        {
            return new MihoyoBbsRunResult
            {
                Status = -1,
                Elapsed = sw.Elapsed,
                Message = "未找到完整的 MihoyoBBSTools 包（缺少 main.py 或 runner）。请用原 zip 单独导入，不要拆散。",
            };
        }
        if (!File.Exists(python))
        {
            return new MihoyoBbsRunResult
            {
                Status = -1,
                Elapsed = sw.Elapsed,
                Message = $"找不到 Python 解释器：{python}。请确认包内 venv 完整。",
            };
        }

        string root = string.IsNullOrWhiteSpace(_options.WorkRootDir)
            ? Path.Combine(Path.GetTempPath(), "DragonButler", "mihoyo-bbs")
            : _options.WorkRootDir;
        string workDir = Path.Combine(root, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);

        Process? proc = null;
        try
        {
            string yamlPath = Path.Combine(workDir, "account.yaml");
            await File.WriteAllTextAsync(yamlPath, BuildAccountConfigJson(account), new UTF8Encoding(false), ct)
                .ConfigureAwait(false);

            var psi = new ProcessStartInfo
            {
                FileName = python,
                WorkingDirectory = workDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.ArgumentList.Add("-B");
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(MihoyoBbsAccountConfig.BootstrapPython);
            psi.ArgumentList.Add(runner);
            psi.ArgumentList.Add(pkg);
            psi.ArgumentList.Add(yamlPath);
            psi.Environment["PYTHONIOENCODING"] = "utf-8";
            psi.Environment["PYTHONUTF8"] = "1";
            psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
            psi.Environment["ABGI_CAPTCHA_ENDPOINT"] = "http://127.0.0.1:9/disabled";

            proc = ProcessStarterOverride != null ? ProcessStarterOverride(psi) : Process.Start(psi);
            if (proc == null)
            {
                return new MihoyoBbsRunResult { Status = -1, Elapsed = sw.Elapsed, Message = "无法启动外部签到进程。" };
            }

            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            Task exitTask = proc.WaitForExitAsync();
            Task timeoutTask = Task.Delay(_options.Timeout, ct);

            Task winner = await Task.WhenAny(exitTask, timeoutTask).ConfigureAwait(false);
            if (winner != exitTask)
            {
                bool userCanceled = ct.IsCancellationRequested;
                TryKillTree(proc);
                try { await exitTask.ConfigureAwait(false); } catch { }
                string partial = await SafeReadTail(stdoutTask).ConfigureAwait(false);
                sw.Stop();
                return new MihoyoBbsRunResult
                {
                    Status = -1,
                    ExitCode = TryExitCode(proc),
                    TimedOut = !userCanceled,
                    Elapsed = sw.Elapsed,
                    Message = userCanceled
                        ? "签到已取消。"
                        : RedactSecrets($"签到超过 {_options.Timeout.TotalSeconds:0} 秒未完成，已强制终止进程树。{partial}"),
                };
            }

            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            sw.Stop();
            return ParseOutput(TryExitCode(proc), stdout, stderr, false, sw.Elapsed);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (proc != null) TryKillTree(proc);
            sw.Stop();
            return new MihoyoBbsRunResult { Status = -1, Elapsed = sw.Elapsed, Message = "签到已取消。" };
        }
        catch (Exception ex)
        {
            if (proc != null) TryKillTree(proc);
            sw.Stop();
            return new MihoyoBbsRunResult
            {
                Status = -1,
                Elapsed = sw.Elapsed,
                Message = "启动外部签到失败：" + RedactSecrets(ex.Message),
            };
        }
        finally
        {
            proc?.Dispose();
            TryDeleteDir(workDir);
        }
    }

    /// <summary>解析 runner 的 __ABGI_MYS_RESULT__ 回执；判成败看 JSON 的 status，不只看退出码。</summary>
    public static MihoyoBbsRunResult ParseOutput(int exitCode, string? stdout, string? stderr, bool timedOut, TimeSpan elapsed)
    {
        string? payload = null;
        if (!string.IsNullOrEmpty(stdout))
        {
            foreach (string raw in stdout.Split('\n'))
            {
                string line = raw.TrimEnd('\r').Trim();
                if (line.StartsWith(ResultPrefix, StringComparison.Ordinal))
                    payload = line.Substring(ResultPrefix.Length).Trim();
            }
        }

        if (payload != null)
        {
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("status", out JsonElement st)
                    && st.ValueKind == JsonValueKind.Number
                    && st.TryGetInt32(out int status))
                {
                    string message = doc.RootElement.TryGetProperty("message", out JsonElement m) && m.ValueKind == JsonValueKind.String
                        ? m.GetString() ?? ""
                        : "";
                    message = HumanizeMessage(RedactSecrets(message));
                    return new MihoyoBbsRunResult
                    {
                        Status = status,
                        ExitCode = exitCode,
                        TimedOut = timedOut,
                        Elapsed = elapsed,
                        Message = string.IsNullOrWhiteSpace(message) ? DefaultStatusText(status) : message,
                    };
                }
            }
            catch (JsonException) { /* 落回异常分支 */ }
        }

        string combined = ((stderr ?? "").Trim() + "\n" + (stdout ?? "").Trim()).Trim();
        string tail = combined.Length <= 400 ? combined : combined.Substring(combined.Length - 400);
        tail = RedactSecrets(tail).Replace("\r\n", " ").Replace('\n', ' ');
        return new MihoyoBbsRunResult
        {
            Status = -1,
            ExitCode = exitCode,
            TimedOut = timedOut,
            Elapsed = elapsed,
            Message = tail.Length == 0
                ? $"外部签到进程异常退出（退出码 {exitCode}），未返回结果标记。"
                : $"外部签到进程异常退出（退出码 {exitCode}）：{tail}",
        };
    }

    private static readonly Regex SecretPattern = new(
        @"(?i)(cookie_token(?:_v2)?|stoken(?:_v2)?|ltoken|login_ticket|account_mid_v2)\s*=\s*[^;\s""',}\]]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>把 cookie/stoken 等值替换掉，日志与界面只拿脱敏后的文本。</summary>
    public static string RedactSecrets(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return SecretPattern.Replace(text, "$1=<已隐藏>");
    }

    /// <summary>关怀三层·术语翻译：只翻包内固定的凭证报错原文（包 __str__ 用 repr 会多套一层引号），其余原样透传。</summary>
    private static string HumanizeMessage(string message)
    {
        string inner = message.Trim().Trim('\'');
        return inner switch
        {
            "Cookie Error" or "Cookie expires" or "No cookie" => $"登录 Cookie 已失效或不完整，请重新扫码登录。（包返回：{inner}）",
            "Stoken expires" or "Stoken 异常" or "no stoken" => $"登录 stoken 已失效，请重新扫码登录后再试。（包返回：{inner}）",
            "cookie require mid parament" => $"v2 格式的 stoken 缺少 mid 参数，请重新扫码登录补全凭证。（包返回：{inner}）",
            _ => message,
        };
    }

    private static string DefaultStatusText(int status) => status switch
    {
        0 => "签到成功",
        1 => "签到失败",
        2 => "部分项目签到成功",
        3 => "触发验证码，请到米游社 App 手动验证后再试",
        _ => $"签到返回未识别状态 {status}",
    };

    private static void TryKillTree(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
    }

    private static int TryExitCode(Process p)
    {
        try { return p.ExitCode; } catch { return -1; }
    }

    private static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }

    private static async Task<string> SafeReadTail(Task<string> readTask)
    {
        try
        {
            Task done = await Task.WhenAny(readTask, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false);
            if (done != readTask) return "";
            string s = await readTask.ConfigureAwait(false);
            return s.Length <= 200 ? s : s.Substring(s.Length - 200);
        }
        catch { return ""; }
    }
}
