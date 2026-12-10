using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DragonButler.Core.Plugins;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 在线目录：从发布 JSON 里挑出能装的包，把三件套下到本地。
///
/// <para>
/// <b>这里一句网络都不碰。</b>取包被抽成 <see cref="HttpFetcher"/> 委托，
/// 用例自己喂字节——列表解析和下载落盘都不用联网就能跑，
/// 失败点也定得住（比如「第三个文件写到一半断了，前两个要清掉」）。
/// </para>
/// </summary>
public sealed class PluginCatalogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "jst-catalog-" + Guid.NewGuid().ToString("n"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private const string GoodUrl = "https://github.com/laopiaoke/J-Simple-Tool/releases/download/v1/";

    private static string ReleaseJson(string assets) => $$"""
    [
      { "tag_name": "v1", "draft": false, "assets": [ {{assets}} ] }
    ]
    """;

    private static string Asset(string name, string url = "", long size = 1024) =>
        $$"""{ "name": "{{name}}", "size": {{size}}, "browser_download_url": "{{(url == "" ? GoodUrl + name : url)}}" }""";

    [Fact]
    public void 三件齐全的包才会出现在列表里()
    {
        string json = ReleaseJson(string.Join(",",
            Asset("plugin-miyoushe-0.1.0.zip", size: 36_704),
            Asset("plugin-miyoushe-0.1.0.zip.sha256"),
            Asset("plugin-miyoushe-0.1.0.zip.sig")));

        IReadOnlyList<PluginOffer> offers = PluginCatalog.Parse(json, out string why);

        PluginOffer offer = Assert.Single(offers);
        Assert.Equal("", why);
        Assert.Equal("miyoushe", offer.Name);
        Assert.Equal("0.1.0", offer.Version);
        Assert.Equal("plugin-miyoushe-0.1.0.zip", offer.AssetName);
        Assert.Equal(36_704, offer.SizeBytes);
        Assert.EndsWith(".zip", offer.ZipUrl);
        Assert.EndsWith(".zip.sha256", offer.Sha256Url);
        Assert.EndsWith(".zip.sig", offer.SigUrl);
    }

    [Fact]
    public void 缺签名文件的包不进列表()
    {
        // 少 .sig 就没法证明是谁发的。让它出现在「可以装」里，
        // 用户点下去必然死在签名那一道，却看起来像本地坏了。
        string json = ReleaseJson(string.Join(",",
            Asset("plugin-miyoushe-0.1.0.zip"),
            Asset("plugin-miyoushe-0.1.0.zip.sha256")));

        IReadOnlyList<PluginOffer> offers = PluginCatalog.Parse(json, out _);

        Assert.Empty(offers);
    }

    [Fact]
    public void 地址落在白名单外就不收()
    {
        string evil = "https://example.com/plugin-miyoushe-0.1.0.zip";
        string json = ReleaseJson(string.Join(",",
            Asset("plugin-miyoushe-0.1.0.zip", evil),
            Asset("plugin-miyoushe-0.1.0.zip.sha256"),
            Asset("plugin-miyoushe-0.1.0.zip.sig")));

        Assert.Empty(PluginCatalog.Parse(json, out _));
    }

    [Fact]
    public void 同一个插件出现在多个发布里时取版本高的()
    {
        const string json = """
        [
          {
            "draft": false,
            "assets": [
              { "name": "plugin-miyoushe-0.1.0.zip", "size": 100, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.1.0.zip" },
              { "name": "plugin-miyoushe-0.1.0.zip.sha256", "size": 64, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.1.0.zip.sha256" },
              { "name": "plugin-miyoushe-0.1.0.zip.sig", "size": 64, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.1.0.zip.sig" }
            ]
          },
          {
            "draft": false,
            "assets": [
              { "name": "plugin-miyoushe-0.10.0.zip", "size": 200, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.10.0.zip" },
              { "name": "plugin-miyoushe-0.10.0.zip.sha256", "size": 64, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.10.0.zip.sha256" },
              { "name": "plugin-miyoushe-0.10.0.zip.sig", "size": 64, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.10.0.zip.sig" }
            ]
          }
        ]
        """;

        PluginOffer offer = Assert.Single(PluginCatalog.Parse(json, out _));

        // 0.10.0 比 0.1.0 新。按字符串比会得出反的结论——这正是要按 Version 比的理由。
        Assert.Equal("0.10.0", offer.Version);
    }

    [Fact]
    public void 草稿发布里的包不收()
    {
        const string json = """
        [
          {
            "draft": true,
            "assets": [
              { "name": "plugin-miyoushe-0.1.0.zip", "size": 100, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.1.0.zip" },
              { "name": "plugin-miyoushe-0.1.0.zip.sha256", "size": 64, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.1.0.zip.sha256" },
              { "name": "plugin-miyoushe-0.1.0.zip.sig", "size": 64, "browser_download_url": "https://github.com/a/b/plugin-miyoushe-0.1.0.zip.sig" }
            ]
          }
        ]
        """;

        Assert.Empty(PluginCatalog.Parse(json, out _));
    }

    [Fact]
    public void 不是数组的JSON给出人话()
    {
        IReadOnlyList<PluginOffer> offers = PluginCatalog.Parse("{\"message\":\"Not Found\"}", out string why);

        Assert.Empty(offers);
        Assert.Contains("数组", why);
    }

    [Fact]
    public async Task 下载会把三件套按约定文件名落地()
    {
        var offer = new PluginOffer("miyoushe", "0.1.0", 3,
            GoodUrl + "plugin-miyoushe-0.1.0.zip",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sha256",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sig");

        HttpFetcher fetch = (url, _) => Task.FromResult(Encoding.UTF8.GetBytes(url));

        (string? zip, string? problem) = await PluginCatalog.DownloadAsync(offer, _dir, fetch, CancellationToken.None);

        Assert.Null(problem);
        Assert.NotNull(zip);
        Assert.Equal(Path.Combine(_dir, "plugin-miyoushe-0.1.0.zip"), zip);
        Assert.True(File.Exists(zip!));
        Assert.True(File.Exists(zip + ".sha256"));
        Assert.True(File.Exists(zip + ".sig"));

        // 内容真落下来了，不是空文件——文件名对了但字节没写是另一种坏法。
        Assert.Equal(GoodUrl + "plugin-miyoushe-0.1.0.zip", File.ReadAllText(zip!));
    }

    [Fact]
    public async Task 下载中途失败会把已经写下的清干净()
    {
        var offer = new PluginOffer("miyoushe", "0.1.0", 3,
            GoodUrl + "plugin-miyoushe-0.1.0.zip",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sha256",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sig");

        int calls = 0;
        HttpFetcher fetch = (_, _) =>
        {
            calls++;
            // 第三个文件（.sig）断掉。
            if (calls == 3) throw new HttpRequestException("连接被重置");
            return Task.FromResult(new byte[] { 1, 2, 3 });
        };

        (string? zip, string? problem) = await PluginCatalog.DownloadAsync(offer, _dir, fetch, CancellationToken.None);

        Assert.Null(zip);
        Assert.Contains("连接被重置", problem);

        // 半截包留在目录里，下次会被当成坏插件反复报错。
        Assert.False(Directory.Exists(_dir) && Directory.EnumerateFiles(_dir).Any());
    }

    [Fact]
    public async Task 超过上限的包不落盘()
    {
        var offer = new PluginOffer("miyoushe", "0.1.0", 3,
            GoodUrl + "plugin-miyoushe-0.1.0.zip",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sha256",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sig");

        HttpFetcher fetch = (_, _) => Task.FromResult(new byte[PluginCatalog.MaxPackageBytes + 1]);

        (string? zip, string? problem) = await PluginCatalog.DownloadAsync(offer, _dir, fetch, CancellationToken.None);

        Assert.Null(zip);
        Assert.Contains("超过上限", problem);
    }

    [Fact]
    public async Task 白名单外的地址只说不在名单里_域名只进本地流水账()
    {
        // 屏幕上报不报域名是产品口径：报了等于把白名单当枚举反馈送回去。
        // 但出了事必须查得到是谁给的地址，所以完整地址（去掉查询串）落一行流水账。
        var offer = new PluginOffer("miyoushe", "0.1.0", 3,
            "https://evil.example/plugin-miyoushe-0.1.0.zip?token=secret",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sha256",
            GoodUrl + "plugin-miyoushe-0.1.0.zip.sig");

        string log = Path.Combine(_dir, "catalog.log");
        Environment.SetEnvironmentVariable(PluginCatalog.LogPathVariable, log);

        try
        {
            HttpFetcher fetch = (_, _) => Task.FromResult(new byte[] { 1 });

            (string? zip, string? problem) = await PluginCatalog.DownloadAsync(offer, _dir, fetch, CancellationToken.None);

            Assert.Null(zip);
            Assert.NotNull(problem);

            // 屏幕侧：不提域名，也不提完整的地址。
            Assert.Contains("不在允许列表里", problem);
            Assert.DoesNotContain("evil.example", problem);
            Assert.DoesNotContain("https://", problem);

            // 本地账：文件名与域名都在，查询串不在（那是可能夹带凭证的地方）。
            Assert.True(File.Exists(log));
            string line = File.ReadAllText(log);
            Assert.Contains("plugin-miyoushe-0.1.0.zip", line);
            Assert.Contains("evil.example", line);
            Assert.DoesNotContain("token=secret", line);
            Assert.DoesNotContain("?", line);
        }
        finally
        {
            Environment.SetEnvironmentVariable(PluginCatalog.LogPathVariable, null);
        }
    }

    [Fact]
    public async Task 取列表时网络断了返回原话而不是抛异常()
    {
        HttpFetcher fetch = (_, _) => throw new HttpRequestException("没有网络");

        (IReadOnlyList<PluginOffer> offers, string? problem) = await PluginCatalog.FetchAsync(fetch, CancellationToken.None);

        Assert.Empty(offers);
        Assert.Contains("没有网络", problem);
    }

    [Fact]
    public void 白名单只认https和那几个域名()
    {
        Assert.True(PluginCatalog.IsAllowed("https://api.github.com/repos/x/y/releases"));
        Assert.True(PluginCatalog.IsAllowed("https://github.com/a/b/c.zip"));
        Assert.True(PluginCatalog.IsAllowed("https://objects.githubusercontent.com/x"));

        Assert.False(PluginCatalog.IsAllowed("http://github.com/a/b/c.zip"));
        Assert.False(PluginCatalog.IsAllowed("https://github.com.evil.example/c.zip"));
        Assert.False(PluginCatalog.IsAllowed(""));
        Assert.False(PluginCatalog.IsAllowed(null));
    }
}
