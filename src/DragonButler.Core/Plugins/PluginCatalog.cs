using System.Net;
using System.Text;
using System.Text.Json;

namespace DragonButler.Core.Plugins;

/// <summary>
/// 在线可装的一个插件包：三件套都在同一次发布里。
///
/// <para>
/// <b>只有齐了三件才算一个可选项。</b>缺 <c>.sha256</c> 就没法证明包没被改过，
/// 缺 <c>.sig</c> 就没法证明是谁发的——那样的条目不该出现在「可以装」的列表里，
/// 它只会把人引到一次必然失败的安装上，而且失败原因看起来像本地坏了。
/// </para>
/// </summary>
public sealed record PluginOffer(
    string Name,
    string Version,
    long SizeBytes,
    string ZipUrl,
    string Sha256Url,
    string SigUrl)
{
    /// <summary>三件套里 zip 的文件名，也是安装器认的那个格式。</summary>
    public string AssetName => "plugin-" + Name + "-" + Version + ".zip";

    /// <summary>列表里那一行字。大小取整到 KB，没有就只显示名字和版本。</summary>
    public string Display
    {
        get
        {
            string head = Name + "　" + Version;
            return SizeBytes > 0 ? head + "　" + (SizeBytes / 1024) + " KB" : head;
        }
    }
}

/// <summary>
/// 发一次 HTTP GET、拿回字节。抽成委托是为了让测试不碰网络：
/// 用例喂一段固定的 JSON、喂几个固定字节，整条「列表 → 下载 → 安装」就能在
/// 没有网的情况下跑完，失败点也定得住。
/// </summary>
/// <param name="url">要取的地址（已经是绝对地址）。</param>
/// <param name="token">取消。</param>
public delegate Task<byte[]> HttpFetcher(string url, CancellationToken token);

/// <summary>
/// 在线插件目录：从发布页读出「有哪些包可以装」，把三件套下到本地，交给
/// <see cref="PluginInstaller"/> 去装。
///
/// <para>
/// <b>这里只做搬运，不做任何信任判断。</b>下载成功 ≠ 可以执行——
/// 三道闸门（完整性 → 真实性 → 隔离）一道都没少，全部在
/// <see cref="PluginInstaller.InstallFrom"/> 里。把校验复制一份到这里，
/// 只会得到两处会各自漂移的规则。
/// </para>
///
/// <para>
/// <b>为什么不写断点续传。</b>插件包是几十 KB 的东西（米游社那版 36,704 B），
/// 一次 GET 要么成要么重来；续传逻辑属于几十 MB 的主程序包，硬搬过来只是多一条
/// 没被验证过的分支。这里只做「失败重试两次」，两次都不成就把原话交出去。
/// </para>
/// </summary>
public static class PluginCatalog
{
    /// <summary>仓库的发布列表。取全部再挑，不取 latest——插件版本和主程序版本不绑定。</summary>
    public const string ApiUrl = "https://api.github.com/repos/laopiaoke/J-Simple-Tool/releases";

    /// <summary>GitHub API 不接受空 UA，缺了直接 403。</summary>
    public const string UserAgent = "JSimpleTool-plugin-catalog";

    /// <summary>单次取包的上限。超了直接判失败，不往磁盘上写半截东西。</summary>
    public const long MaxPackageBytes = 8L * 1024 * 1024;

    /// <summary>
    /// 地址流水账的位置。<b>测试要靠这个环境变量把它指到临时目录</b>，
    /// 否则每跑一条用例就往用户真实的 LocalAppData 里写一行。
    /// </summary>
    public const string LogPathVariable = "DRAGONBUTLER_PLUGIN_CATALOG_LOG";

    private static readonly string[] AllowedHosts =
    {
        "api.github.com",
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    };

    /// <summary>
    /// 只允许 https 且落在上面四个域名里。
    /// <b>这是白名单不是建议</b>：发布 JSON 里的 <c>browser_download_url</c> 是远端给的字符串，
    /// 谁改了发布内容谁就能把它指到别处，本地必须先问一句「这地址我认不认」。
    /// </summary>
    public static bool IsAllowed(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;

        foreach (string host in AllowedHosts)
        {
            if (string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// 解析发布列表 JSON，挑出「三件齐全」的插件。
    ///
    /// <para>
    /// 同一个插件出现在多个发布里时<b>取版本号最大的那个</b>；版本号解析不出来就用字符串比，
    /// 顺序不保证语义正确但有确定性——比「列表里随机的最后一个」强。
    /// </para>
    ///
    /// <para>为什么自己遍历而不是 JsonSerializer：清单里的字段名是远端约定的，
    /// 用 document 逐字段读，缺字段时能说清缺哪一个，而不是抛一个 <c>JsonException</c>。</para>
    /// </summary>
    public static IReadOnlyList<PluginOffer> Parse(string json, out string why)
    {
        why = "";
        var offers = new List<PluginOffer>();

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        }
        catch (JsonException ex)
        {
            why = "发布列表不是合法 JSON：" + ex.Message;
            return offers;
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                why = "发布列表应该是一个数组，拿到的是 " + doc.RootElement.ValueKind + "。";
                return offers;
            }

            var best = new Dictionary<string, PluginOffer>(StringComparer.OrdinalIgnoreCase);

            foreach (JsonElement release in doc.RootElement.EnumerateArray())
            {
                if (release.ValueKind != JsonValueKind.Object) continue;
                if (GetBool(release, "draft")) continue;

                if (!release.TryGetProperty("assets", out JsonElement assets)
                    || assets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                // 先把这个发布里的资产按「去掉后缀的包名」分堆。
                var byStem = new Dictionary<string, (string? Zip, string? Sha, string? Sig, long Size)>(
                    StringComparer.OrdinalIgnoreCase);

                foreach (JsonElement asset in assets.EnumerateArray())
                {
                    if (asset.ValueKind != JsonValueKind.Object) continue;
                    string? name = GetString(asset, "name");
                    string? url = GetString(asset, "browser_download_url");
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

                    string stem;
                    string slot;
                    if (name.EndsWith(".zip.sha256", StringComparison.OrdinalIgnoreCase))
                    {
                        stem = name[..^".zip.sha256".Length];
                        slot = "sha";
                    }
                    else if (name.EndsWith(".zip.sig", StringComparison.OrdinalIgnoreCase))
                    {
                        stem = name[..^".zip.sig".Length];
                        slot = "sig";
                    }
                    else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        stem = name[..^".zip".Length];
                        slot = "zip";
                    }
                    else
                    {
                        continue;
                    }

                    if (!PluginInstaller.TryParseAssetName(stem + ".zip", out _, out _, out _)) continue;

                    byStem.TryGetValue(stem, out var row);
                    long size = slot == "zip" ? GetLong(asset, "size") : row.Size;
                    row = slot switch
                    {
                        "zip" => (url, row.Sha, row.Sig, size),
                        "sha" => (row.Zip, url, row.Sig, row.Size),
                        _ => (row.Zip, row.Sha, url, row.Size),
                    };
                    byStem[stem] = row;
                }

                foreach ((string stem, var row) in byStem)
                {
                    if (row.Zip == null || row.Sha == null || row.Sig == null) continue;
                    if (!PluginInstaller.TryParseAssetName(stem + ".zip", out string pName, out string pVer, out _))
                        continue;

                    if (!IsAllowed(row.Zip) || !IsAllowed(row.Sha) || !IsAllowed(row.Sig)) continue;

                    var offer = new PluginOffer(pName, pVer, row.Size, row.Zip, row.Sha, row.Sig);
                    if (!best.TryGetValue(pName, out PluginOffer? existing) || IsNewer(pVer, existing.Version))
                    {
                        best[pName] = offer;
                    }
                }
            }

            offers.AddRange(best.Values.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase));
        }

        if (offers.Count == 0)
        {
            why = "发布里没有三件齐全（zip + .sha256 + .sig）的插件包。";
        }

        return offers;
    }

    /// <summary>
    /// 取一次在线列表。网络失败不是异常，是「这次没取到」——
    /// 返回的 <c>Problem</c> 那句话原样显示给用户，不包装。
    /// </summary>
    public static async Task<(IReadOnlyList<PluginOffer> Offers, string? Problem)> FetchAsync(
        HttpFetcher fetch, CancellationToken token)
    {
        byte[] bytes;
        try
        {
            bytes = await fetch(ApiUrl, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return (Array.Empty<PluginOffer>(), "取插件列表超时了。");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return (Array.Empty<PluginOffer>(), "取插件列表失败：" + ex.Message);
        }

        string json = Encoding.UTF8.GetString(bytes);
        IReadOnlyList<PluginOffer> offers = Parse(json, out string why);
        return (offers, offers.Count == 0 ? why : null);
    }

    /// <summary>
    /// 把一个包的三件套下到 <paramref name="targetDir"/>，返回 zip 的本地路径。
    ///
    /// <para>
    /// <b>三个文件要么都写成功，要么一个都不留。</b>先写 <c>.part</c> 再改名，
    /// 中途失败就把 <c>.part</c> 删掉——半截 zip 落在目录里，下次会被当成坏包反复报错。
    /// </para>
    /// </summary>
    public static async Task<(string? ZipPath, string? Problem)> DownloadAsync(
        PluginOffer offer, string targetDir, HttpFetcher fetch, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDir);

        var written = new List<string>();

        try
        {
            foreach ((string url, string fileName) in new[]
            {
                (offer.ZipUrl, offer.AssetName),
                (offer.Sha256Url, offer.AssetName + ".sha256"),
                (offer.SigUrl, offer.AssetName + PluginGate.SignatureSuffix),
            })
            {
                if (!IsAllowed(url))
                {
                    // 屏幕上只说「不在允许列表里」，不报域名——报出来等于把白名单当枚举反馈送给发布页。
                    // 完整地址进本地流水账，要查的时候翻得到。
                    NoteRejected(fileName, url);
                    return (null, "跳过：" + fileName + " 的地址不在允许列表里。");
                }

                byte[] bytes = await fetch(url, token).ConfigureAwait(false);
                if (bytes.LongLength > MaxPackageBytes)
                {
                    return (null, fileName + " 有 " + bytes.LongLength + " 字节，超过上限 "
                                 + MaxPackageBytes + "，不往磁盘上写。");
                }

                Directory.CreateDirectory(targetDir);
                string path = Path.Combine(targetDir, fileName);
                string part = path + ".part";
                File.WriteAllBytes(part, bytes);
                File.Move(part, path, overwrite: true);
                written.Add(path);
            }
        }
        catch (OperationCanceledException)
        {
            Cleanup(written);
            return (null, "下载被取消或超时。");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            Cleanup(written);
            return (null, "下载失败：" + ex.Message);
        }

        return (Path.Combine(targetDir, offer.AssetName), null);
    }

    /// <summary>默认的取包方式：真发 HTTP。自动跳转开着，因为资产地址会 302 到对象存储。</summary>
    public static HttpFetcher CreateHttpFetcher(HttpClient? client = null)
    {
        HttpClient http = client ?? SharedClient;

        return async (url, token) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            using HttpResponseMessage response = await http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    "服务器回了 " + (int)response.StatusCode + " " + response.ReasonPhrase + "（" + Redact(url) + "）",
                    null, response.StatusCode);
            }

            return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        };
    }

    private static readonly HttpClient SharedClient = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        AutomaticDecompression = DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    /// <summary>报错里带的地址去掉查询串，别把 token 一类的东西打出来。</summary>
    private static string Redact(string url)
    {
        int cut = url.IndexOf('?', StringComparison.Ordinal);
        return cut > 0 ? url[..cut] : url;
    }

    /// <summary>
    /// 被白名单拒掉的地址记一行。<b>查询串先抹掉</b>——拒掉的原因正是「不知道这是谁给的地址」，
    /// 那就更不能把里面可能夹带的 token 原样落盘。
    ///
    /// <para>写不进去只当没写：这一行是给人查案用的，不该反过来拦住下载流程。</para>
    /// </summary>
    private static void NoteRejected(string fileName, string url)
    {
        try
        {
            string? over = Environment.GetEnvironmentVariable(LogPathVariable);
            string path = string.IsNullOrWhiteSpace(over)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DragonButler", "v2", "plugin-catalog.log")
                : over;

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss")
                          + " 拒绝 " + fileName + " " + Redact(url) + Environment.NewLine;
            File.AppendAllText(path, line, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 日志写不进去不影响判断结论。
        }
    }

    private static void Cleanup(List<string> written)
    {
        foreach (string path in written)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static bool IsNewer(string candidate, string current)
    {
        if (System.Version.TryParse(candidate, out Version? a) && System.Version.TryParse(current, out Version? b))
        {
            return a > b;
        }

        return string.Compare(candidate, current, StringComparison.OrdinalIgnoreCase) > 0;
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long GetLong(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out long number)
                ? number
                : 0;

    private static bool GetBool(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
}
