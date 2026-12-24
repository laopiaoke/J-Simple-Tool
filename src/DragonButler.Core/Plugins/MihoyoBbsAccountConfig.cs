using System.Text.Json;

namespace DragonButler.Core.Plugins;

/// <summary>
/// 生成外部包 runner 读取的账号配置，以及不改包文件的运行时安全钩子脚本。
/// 包内 load_config 是整体替换不做深合并，所以各层键必须按 config.py 默认结构给齐。
/// </summary>
public static class MihoyoBbsAccountConfig
{
    public static string BuildJson(MihoyoBbsAccountInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string mergedCookie = MergeCookie(input.Cookie, input.Stuid, input.Stoken, input.Mid);
        string deviceId = string.IsNullOrWhiteSpace(input.DeviceId) ? Guid.NewGuid().ToString() : input.DeviceId.Trim();
        var cfg = new Dictionary<string, object?>
        {
            ["enable"] = true,
            ["version"] = 15,
            ["push"] = "",
            ["account"] = new Dictionary<string, object?>
            {
                ["cookie"] = mergedCookie,
                ["stuid"] = input.Stuid.Trim(),
                ["stoken"] = input.Stoken.Trim(),
                ["mid"] = input.Mid.Trim(),
                ["CAPTCHA_ENDPOINT"] = "http://127.0.0.1:9/disabled",
            },
            ["device"] = new Dictionary<string, object?>
            {
                ["name"] = "Xiaomi MI 6",
                ["model"] = "Mi 6",
                ["id"] = deviceId,
                ["fp"] = "",
            },
            ["mihoyobbs"] = new Dictionary<string, object?>
            {
                ["enable"] = input.EnableCommunityCheckin,
                ["checkin"] = input.EnableCommunityCheckin,
                ["checkin_list"] = input.CheckinForumIds,
                ["read"] = input.EnableCommunitySocial,
                ["like"] = input.EnableCommunitySocial,
                ["cancel_like"] = input.EnableCommunitySocial,
                ["share"] = input.EnableCommunitySocial,
            },
            ["games"] = new Dictionary<string, object?>
            {
                ["cn"] = new Dictionary<string, object?>
                {
                    ["enable"] = input.EnableGenshinCheckin,
                    ["useragent"] = "Mozilla/5.0 (Linux; Android 12; Unspecified Device) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/103.0.5060.129 Mobile Safari/537.36",
                    ["retries"] = 3,
                    ["genshin"] = GameItem(input.EnableGenshinCheckin),
                    ["honkai2"] = GameItem(false),
                    ["honkai3rd"] = GameItem(false),
                    ["tears_of_themis"] = GameItem(false),
                    ["honkai_sr"] = GameItem(false),
                    ["zzz"] = GameItem(false),
                },
                ["os"] = new Dictionary<string, object?>
                {
                    ["enable"] = false,
                    ["cookie"] = "",
                    ["lang"] = "zh-cn",
                    ["genshin"] = GameItem(false),
                    ["honkai3rd"] = GameItem(false),
                    ["tears_of_themis"] = GameItem(false),
                    ["honkai_sr"] = GameItem(false),
                    ["zzz"] = GameItem(false),
                },
            },
            ["cloud_games"] = new Dictionary<string, object?>
            {
                ["cn"] = new Dictionary<string, object?>
                {
                    ["enable"] = false,
                    ["genshin"] = CloudItem(),
                    ["zzz"] = CloudItem(),
                },
                ["os"] = new Dictionary<string, object?>
                {
                    ["enable"] = false,
                    ["lang"] = "zh-cn",
                    ["genshin"] = CloudItem(),
                },
            },
            ["competition"] = new Dictionary<string, object?>
            {
                ["enable"] = false,
                ["genius_invokation"] = new Dictionary<string, object?>
                {
                    ["enable"] = false,
                    ["account"] = Array.Empty<string>(),
                    ["checkin"] = false,
                    ["weekly"] = false,
                },
            },
            ["web_activity"] = new Dictionary<string, object?> { ["enable"] = false, ["activities"] = Array.Empty<string>() },
        };
        return JsonSerializer.Serialize(cfg);
    }

    private static string MergeCookie(string cookie, string stuid, string stoken, string mid)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (string raw in (cookie ?? "").Split(';'))
        {
            string s = raw.Trim();
            int eq = s.IndexOf('=');
            if (eq <= 0) continue;
            string k = s.Substring(0, eq).Trim();
            string v = s.Substring(eq + 1);
            if (k.Length == 0) continue;
            if (!fields.ContainsKey(k)) order.Add(k);
            fields[k] = v;
        }
        void Put(string key, string val)
        {
            if (string.IsNullOrEmpty(val)) return;
            if (!fields.ContainsKey(key)) order.Add(key);
            fields[key] = val;
        }
        Put("stuid", stuid.Trim());
        Put("stoken", stoken.Trim());
        Put("mid", mid.Trim());
        return string.Join("; ", order.Select(k => k + "=" + fields[k]));
    }

    private static Dictionary<string, object?> GameItem(bool enabled) => new() { ["checkin"] = enabled, ["black_list"] = Array.Empty<string>() };
    private static Dictionary<string, object?> CloudItem() => new() { ["enable"] = false, ["token"] = "" };

    /// <summary>
    /// 通过 python -c 由解释器直接执行的宿主引导代码（不依赖 sitecustomize/PYTHONPATH，只改内存不改包文件）：
    /// 1) 替换 fileConfig 为纯控制台日志配置，不实例化任何 FileHandler（包内 logging.ini 是 DEBUG 会写明文 cookie_token）；
    /// 2) 拦截对第三方打码 IP 121.4.78.52 的连接（防验证码 gt/challenge 外发）；
    /// 3) 调整 sys.argv 后用 runpy.run_path 原样执行包自带的 .abgi_mihoyo_account_runner.py。
    /// 调用时 -c 后必须依次跟 runner 路径、包目录、临时 yaml 路径三个参数。
    /// </summary>
    public const string BootstrapPython = """
import sys
sys.dont_write_bytecode = True
import runpy
import logging
import logging.config
import socket

if len(sys.argv) != 4:
    raise RuntimeError('bootstrap expects runner_path, pkg_dir, yaml_path')

def _clean_console_logging():
    root = logging.getLogger()
    for h in list(root.handlers):
        root.removeHandler(h)
        try:
            h.close()
        except Exception:
            pass
    stream = logging.StreamHandler(sys.stdout)
    stream.setLevel(logging.INFO)
    stream.setFormatter(logging.Formatter('%(asctime)s - %(name)s - %(levelname)s - %(message)s'))
    root.addHandler(stream)
    root.setLevel(logging.INFO)
    logging.getLogger('AutoMihoyoBBS').setLevel(logging.INFO)
    logging.getLogger('httpcore').setLevel(logging.CRITICAL)
    logging.getLogger('httpx').setLevel(logging.CRITICAL)

def _safe_file_config(*args, **kwargs):
    _clean_console_logging()

logging.config.fileConfig = _safe_file_config
_clean_console_logging()

_orig_connect = socket.socket.connect
def _safe_connect(self, address):
    if isinstance(address, tuple) and str(address[0]) == '121.4.78.52':
        raise OSError('Third-party captcha endpoint blocked by host policy')
    return _orig_connect(self, address)
socket.socket.connect = _safe_connect

_orig_create_connection = socket.create_connection
def _safe_create_connection(address, *args, **kwargs):
    if isinstance(address, tuple) and str(address[0]) == '121.4.78.52':
        raise OSError('Third-party captcha endpoint blocked by host policy')
    return _orig_create_connection(address, *args, **kwargs)
socket.create_connection = _safe_create_connection

_runner_path = sys.argv[1]
sys.argv = [sys.argv[1], sys.argv[2], sys.argv[3]]
runpy.run_path(_runner_path, run_name='__main__')
""";
}
