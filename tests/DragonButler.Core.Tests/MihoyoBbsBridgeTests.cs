using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DragonButler.Core.Plugins;
using Xunit;

namespace DragonButler.Core.Tests;

public sealed class MihoyoBbsBridgeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "MihoyoBbsBridgeTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        MihoyoBbsBridge.ProcessStarterOverride = null;
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    private string MakeFakeZip(string topName, bool addRootFile = false)
    {
        Directory.CreateDirectory(_root);
        string zipPath = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using (var fs = File.Create(zipPath))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            WriteEntry(zip, topName + "/main.py", "# main");
            WriteEntry(zip, topName + "/.abgi_mihoyo_account_runner.py", "# runner");
            WriteEntry(zip, topName + "/venv/python.exe", "MZ");
            WriteEntry(zip, topName + "/logging.log", "cookie_token_v2=leaked_secret_value");
            if (addRootFile) WriteEntry(zip, "readme.txt", "hi");
        }
        return zipPath;
    }

    private static void WriteEntry(ZipArchive zip, string name, string content)
    {
        using Stream s = zip.CreateEntry(name).Open();
        using var w = new StreamWriter(s, Encoding.UTF8);
        w.Write(content);
    }

    [Fact]
    public void 导入_拒绝根目录散文件与非MihoyoBBSTools目录()
    {
        string zip1 = MakeFakeZip("MihoyoBBSTools", addRootFile: true);
        Assert.Throws<InvalidOperationException>(() => MihoyoBbsBridge.ImportPackage(zip1, Path.Combine(_root, "out1")));

        string zip2 = MakeFakeZip("SomeOtherFolder");
        var ex = Assert.Throws<InvalidOperationException>(() => MihoyoBbsBridge.ImportPackage(zip2, Path.Combine(_root, "out2")));
        Assert.Contains("MihoyoBBSTools", ex.Message);
    }

    [Fact]
    public void 导入_原样保留包文件只删泄露日志且重导入先备份旧目录()
    {
        string zip = MakeFakeZip("MihoyoBBSTools");
        string destRoot = Path.Combine(_root, "tools");

        string pkg1 = MihoyoBbsBridge.ImportPackage(zip, destRoot);
        Assert.EndsWith("MihoyoBBSTools", pkg1);
        Assert.True(File.Exists(Path.Combine(pkg1, "main.py")));
        Assert.True(File.Exists(Path.Combine(pkg1, ".abgi_mihoyo_account_runner.py")));
        Assert.False(File.Exists(Path.Combine(pkg1, "logging.log")));

        string pkg2 = MihoyoBbsBridge.ImportPackage(zip, destRoot);
        Assert.Equal(pkg1, pkg2);
        string[] backups = Directory.GetDirectories(destRoot, "MihoyoBBSTools.bak-*");
        Assert.Single(backups);
        Assert.False(Directory.Exists(Path.Combine(destRoot, ".staging-" + "missing")));
    }

    [Fact]
    public void 配置生成_合并完整cookie且默认关闭社交任务()
    {
        string json = MihoyoBbsBridge.BuildAccountConfigJson(new MihoyoBbsAccountInput
        {
            Cookie = "cookie_token=CT123; foo=bar",
            Stoken = "v2_STOKEN",
            Stuid = "123456789",
            Mid = "mid_abc",
            DeviceId = "dev-uuid-1",
        });
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.True(root.GetProperty("enable").GetBoolean());
        Assert.Equal(15, root.GetProperty("version").GetInt32());

        string cookie = root.GetProperty("account").GetProperty("cookie").GetString()!;
        Assert.Contains("cookie_token=CT123", cookie);
        Assert.Contains("foo=bar", cookie);
        Assert.Contains("stoken=v2_STOKEN", cookie);
        Assert.Contains("stuid=123456789", cookie);
        Assert.Contains("mid=mid_abc", cookie);

        var bbs = root.GetProperty("mihoyobbs");
        Assert.True(bbs.GetProperty("checkin").GetBoolean());
        Assert.False(bbs.GetProperty("read").GetBoolean());
        Assert.False(bbs.GetProperty("like").GetBoolean());
        Assert.False(bbs.GetProperty("cancel_like").GetBoolean());
        Assert.False(bbs.GetProperty("share").GetBoolean());

        var cn = root.GetProperty("games").GetProperty("cn");
        foreach (string key in new[] { "genshin", "honkai2", "honkai3rd", "tears_of_themis", "honkai_sr", "zzz" })
            Assert.True(cn.TryGetProperty(key, out _), "缺少游戏键 " + key);
        Assert.True(cn.GetProperty("genshin").GetProperty("checkin").GetBoolean());
        Assert.False(cn.GetProperty("honkai_sr").GetProperty("checkin").GetBoolean());
        Assert.Equal("dev-uuid-1", root.GetProperty("device").GetProperty("id").GetString());
    }

    [Fact]
    public async Task 运行_status为1即使退出码为0也判失败且脱敏且清理临时目录()
    {
        string pkg = CreateMinimalFakePackage();
        string workRoot = Path.Combine(_root, "runs");
        string capturedConfig = "";

        MihoyoBbsBridge.ProcessStarterOverride = psi =>
        {
            // psi 由桥接器构造，临时 yaml 此刻必须已经写好
            string yamlPath = psi.ArgumentList.Last();
            Assert.True(File.Exists(yamlPath), "进程启动前临时 yaml 未生成");
            Assert.Contains(Path.GetFileName(_root), workRoot);
            capturedConfig = File.ReadAllText(yamlPath);
            return StartCmd("echo __ABGI_MYS_RESULT__{\"status\":1,\"message\":\"stoken=SECRET999 已失效\"}", psi);
        };

        try
        {
            var bridge = new MihoyoBbsBridge(new MihoyoBbsBridgeOptions
            {
                PackageDir = pkg,
                WorkRootDir = workRoot,
                Timeout = TimeSpan.FromSeconds(20),
            });
            MihoyoBbsRunResult r = await bridge.RunAsync(new MihoyoBbsAccountInput
            {
                Cookie = "cookie_token=MY_COOKIE_SECRET_888",
                Stuid = "999",
            });

            Assert.Equal(1, r.Status);
            Assert.False(r.Success);
            Assert.DoesNotContain("SECRET999", r.Message);
            Assert.Contains("<已隐藏>", r.Message);
            Assert.Contains("MY_COOKIE_SECRET_888", capturedConfig);
            Assert.True(Directory.Exists(workRoot));
            Assert.Empty(Directory.GetDirectories(workRoot)); // 本次 run-xxx 子目录已清理干净
        }
        finally
        {
            MihoyoBbsBridge.ProcessStarterOverride = null;
        }
    }

    [Fact]
    public async Task 运行_超时杀整个进程树且清理临时目录()
    {
        string pkg = CreateMinimalFakePackage();
        string workRoot = Path.Combine(_root, "runs-timeout");
        MihoyoBbsBridge.ProcessStarterOverride = psi => StartCmd("ping -n 30 127.0.0.1 >nul", psi);

        try
        {
            var bridge = new MihoyoBbsBridge(new MihoyoBbsBridgeOptions
            {
                PackageDir = pkg,
                WorkRootDir = workRoot,
                Timeout = TimeSpan.FromMilliseconds(1500),
            });
            var sw = Stopwatch.StartNew();
            MihoyoBbsRunResult r = await bridge.RunAsync(new MihoyoBbsAccountInput());
            sw.Stop();

            Assert.True(r.TimedOut);
            Assert.False(r.Success);
            Assert.Equal(-1, r.Status);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(12), "超时时长异常：" + sw.Elapsed);
            Assert.True(!Directory.Exists(workRoot) || !Directory.GetDirectories(workRoot).Any());
        }
        finally
        {
            MihoyoBbsBridge.ProcessStarterOverride = null;
        }
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(2, 0, false)]
    [InlineData(3, 1, false)]
    [InlineData(1, 0, false)]
    public void 解析_按JSON的status映射成败而非退出码(int status, int exitCode, bool success)
    {
        string stdout = "日志行一\n__ABGI_MYS_RESULT__{\"status\":" + status + ",\"message\":\"结果" + status + "\"}\n";
        MihoyoBbsRunResult r = MihoyoBbsBridge.ParseOutput(exitCode, stdout, "", false, TimeSpan.FromSeconds(1));
        Assert.Equal(status, r.Status);
        Assert.Equal(success, r.Success);
        Assert.Equal("结果" + status, r.Message);
    }

    [Fact]
    public void 解析_没有标记行时返回负1且日志尾部脱敏()
    {
        string stdout = "Traceback ...\nhttpcore error cookie_token_v2=TOP_SECRET_COOKIE in headers";
        MihoyoBbsRunResult r = MihoyoBbsBridge.ParseOutput(1, stdout, "RuntimeError: boom", false, TimeSpan.Zero);
        Assert.Equal(-1, r.Status);
        Assert.False(r.Success);
        Assert.Contains("RuntimeError: boom", r.Message);
        Assert.DoesNotContain("TOP_SECRET_COOKIE", r.Message);
    }

    [Theory]
    [InlineData("'Cookie Error'", "登录 Cookie 已失效")]
    [InlineData("Stoken expires", "stoken 已失效")]
    [InlineData("cookie require mid parament", "缺少 mid")]
    public void 解析_已知英文凭证错误翻译为中文并保留原文(string rawMessage, string expectPart)
    {
        string stdout = "__ABGI_MYS_RESULT__" + JsonSerializer.Serialize(new { status = 1, message = rawMessage });
        MihoyoBbsRunResult r = MihoyoBbsBridge.ParseOutput(0, stdout, "", false, TimeSpan.Zero);
        Assert.Equal(1, r.Status);
        Assert.Contains(expectPart, r.Message);
        Assert.Contains(rawMessage.Trim('\''), r.Message);
    }

    [Fact]
    public async Task 引导代码_通过c参数传入且不在包目录写钩子文件()
    {
        string pkg = CreateMinimalFakePackage();
        MihoyoBbsBridge.ProcessStarterOverride = psi =>
        {
            Assert.Contains("-c", psi.ArgumentList);
            Assert.Contains(psi.ArgumentList, a => a.Contains("runpy.run_path"));
            return StartCmd("echo __ABGI_MYS_RESULT__{\"status\":0,\"message\":\"ok\"}", psi);
        };
        try
        {
            var bridge = new MihoyoBbsBridge(new MihoyoBbsBridgeOptions { PackageDir = pkg, WorkRootDir = Path.Combine(_root, "r") });
            MihoyoBbsRunResult r = await bridge.RunAsync(new MihoyoBbsAccountInput());
            Assert.True(r.Success, r.Message);
            Assert.False(File.Exists(Path.Combine(pkg, ".abgi_bootstrap.py")));
            Assert.False(File.Exists(Path.Combine(pkg, "logging.log")));
        }
        finally
        {
            MihoyoBbsBridge.ProcessStarterOverride = null;
        }
    }

    private static Process StartCmd(string command, ProcessStartInfo fromBridge)
    {
        // 写成临时 .bat 再执行，避免 cmd 命令行转义破坏 JSON 双引号
        string batPath = Path.Combine(fromBridge.WorkingDirectory, "fake-runner.bat");
        File.WriteAllText(batPath, "@echo off\r\nchcp 65001 >nul\r\n" + command + "\r\n", new UTF8Encoding(false));
        // 保留桥接器配好的 WorkingDirectory / Redirect / Encoding，仅替换可执行文件与参数
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            WorkingDirectory = fromBridge.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("/d");
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add(batPath);
        return Process.Start(psi)!;
    }

    private string CreateMinimalFakePackage()
    {
        string pkg = Path.Combine(_root, "MihoyoBBSTools");
        Directory.CreateDirectory(Path.Combine(pkg, "venv"));
        File.WriteAllText(Path.Combine(pkg, "main.py"), "# fake");
        File.WriteAllText(Path.Combine(pkg, ".abgi_mihoyo_account_runner.py"), "# fake");
        File.WriteAllText(Path.Combine(pkg, "venv", "python.exe"), "");
        return pkg;
    }
}
