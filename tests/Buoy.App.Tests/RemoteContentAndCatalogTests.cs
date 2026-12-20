using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Buoy.App.Plugins;
using Buoy.App.Services;

namespace Buoy.App.Tests;

public sealed class RemoteContentAndCatalogTests
{
    private const string Sha =
        "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Fact]
    public void RemoteContent_parse_defaults_when_fields_missing()
    {
        var content = RemoteContent.Parse("{}");

        Assert.Equal(RemoteContent.Default.Ticker, content.Ticker);
        Assert.Equal(9, RemoteContent.Default.Ticker.Count);
        Assert.Equal("努力不一定成功，但不努力一定很舒服。", RemoteContent.Default.Ticker[0]);
        Assert.Equal(11, RemoteContent.HelpTips.Count);
        Assert.Equal("在泳道底部点「＋ 添加任务」，填写主题即可创建任务", RemoteContent.HelpTips[0]);
        Assert.DoesNotContain(RemoteContent.Default.Ticker, line => RemoteContent.HelpTips.Contains(line));
        Assert.Equal(RemoteContent.Default.AboutName, content.AboutName);
        Assert.Equal(RemoteContent.Default.AboutTagline, content.AboutTagline);
        Assert.Equal(RemoteContent.Default.AboutDescription, content.AboutDescription);
        Assert.Equal("", content.AboutExtra);
        Assert.Equal(RemoteContent.Default.FeedbackLabel, content.FeedbackLabel);
        Assert.Equal(RemoteContent.Default.FeedbackEmail, content.FeedbackEmail);
    }

    [Fact]
    public void RemoteContent_parse_reads_remote_fields_and_limits()
    {
        var json = """
        {
          "ticker": ["  新功能上线  ", "", 42, "第二条提示"],
          "about": {
            "name": "  小浮标旗舰版  ",
            "tagline": "本地优先 · 插件按需扩展",
            "description": "只在你点击时联网。",
            "extra": "工作日当天回复。",
            "feedbackLabel": "联系邮箱",
            "feedbackEmail": "hello@xiaofubiao.app"
          }
        }
        """;

        var content = RemoteContent.Parse(json);

        Assert.Equal(["新功能上线", "第二条提示"], content.Ticker);
        Assert.Equal("小浮标旗舰版", content.AboutName);
        Assert.Equal("本地优先 · 插件按需扩展", content.AboutTagline);
        Assert.Equal("只在你点击时联网。", content.AboutDescription);
        Assert.Equal("工作日当天回复。", content.AboutExtra);
        Assert.Equal("联系邮箱", content.FeedbackLabel);
        Assert.Equal("hello@xiaofubiao.app", content.FeedbackEmail);
    }

    [Fact]
    public void RemoteContent_parse_falls_back_for_empty_ticker_and_bad_email()
    {
        var emptyTicker = RemoteContent.Parse("""{"ticker":["  ",""]}""");
        var noAt = RemoteContent.Parse("""{"about":{"feedbackEmail":"not-an-email"}}""");
        var withSpace = RemoteContent.Parse("""{"about":{"feedbackEmail":"a b@example.com"}}""");
        var cleared = RemoteContent.Parse("""{"about":{"feedbackEmail":"   "}}""");

        Assert.Equal(RemoteContent.Default.Ticker, emptyTicker.Ticker);
        Assert.Equal(RemoteContent.Default.FeedbackEmail, noAt.FeedbackEmail);
        Assert.Equal(RemoteContent.Default.FeedbackEmail, withSpace.FeedbackEmail);
        Assert.Equal("", cleared.FeedbackEmail);
    }

    [Fact]
    public void RemoteContent_parse_truncates_long_values_and_ticker_cap()
    {
        var items = string.Join(",", Enumerable.Range(0, 30).Select(i => $"\"第{i}条提示\""));
        var longLine = new string('长', 200);
        var json = $$$"""
        {"ticker":["{{{longLine}}}",{{{items}}}],"about":{"name":"{{{new string('名', 60)}}}"}}
        """;

        var content = RemoteContent.Parse(json);

        Assert.Equal(RemoteContent.MaxTickerItems, content.Ticker.Count);
        Assert.Equal(RemoteContent.MaxTickerLength, content.Ticker[0].Length);
        Assert.Equal("第18条提示", content.Ticker[^1]);
        Assert.Equal(40, content.AboutName.Length);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    public void RemoteContent_parse_rejects_broken_config(string json)
    {
        Assert.Throws<RemoteContentException>(() => RemoteContent.Parse(json));
    }

    [Fact]
    public async Task RemoteContentService_refresh_caches_and_loads()
    {
        using var temp = new TempDirectory();
        var cachePath = Path.Combine(temp.Root, "cache", "content.json");
        const string json = """
        {"ticker":["缓存提示"],"about":{"tagline":"远程副标题","feedbackEmail":"help@example.com"}}
        """;
        var handler = new StubHandler(_ => JsonResponse(json));
        var service = new RemoteContentService("https://example.com/update/content.json", cachePath, new HttpClient(handler));

        var refreshed = await service.RefreshAsync(CancellationToken.None);
        var loaded = new RemoteContentService(
            "https://example.com/update/content.json",
            cachePath,
            new HttpClient(new StubHandler(_ => throw new InvalidOperationException("不应联网"))))
            .LoadCached();

        Assert.Equal(["缓存提示"], refreshed.Ticker);
        Assert.Equal(["缓存提示"], loaded.Ticker);
        Assert.Equal("远程副标题", loaded.AboutTagline);
        Assert.Equal("help@example.com", loaded.FeedbackEmail);
        Assert.True(File.Exists(cachePath));
    }

    [Fact]
    public async Task RemoteContentService_failure_keeps_existing_cache()
    {
        using var temp = new TempDirectory();
        var cachePath = Path.Combine(temp.Root, "content.json");
        var okService = new RemoteContentService(
            "https://example.com/update/content.json",
            cachePath,
            new HttpClient(new StubHandler(_ => JsonResponse("""{"ticker":["旧提示"]}"""))));
        await okService.RefreshAsync(CancellationToken.None);

        var failing = new RemoteContentService(
            "https://example.com/update/content.json",
            cachePath,
            new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))));
        await Assert.ThrowsAsync<RemoteContentException>(() => failing.RefreshAsync(CancellationToken.None));

        Assert.Equal(["旧提示"], failing.LoadCached().Ticker);
    }

    [Fact]
    public void RemoteContentService_load_cached_falls_back_for_broken_cache()
    {
        using var temp = new TempDirectory();
        var cachePath = Path.Combine(temp.Root, "content.json");
        File.WriteAllText(cachePath, "not json", Encoding.UTF8);

        var service = new RemoteContentService("https://example.com/content.json", cachePath);

        Assert.Equal(RemoteContent.Default.AboutName, service.LoadCached().AboutName);
    }

    [Fact]
    public void CatalogParser_parses_entries_and_normalizes_fields()
    {
        var json = $$"""
        {
          "plugins": [
            {
              "id": "wordpdf",
              "title": "Word 转 PDF",
              "version": "v1.2.0-beta",
              "description": "一键转换",
              "glyph": "转PDFX",
              "kind": "standalone",
              "iconUrl": "https://example.com/icon.png",
              "downloadUrl": "https://example.com/wordpdf.zip",
              "sha256": "{{Sha.ToUpperInvariant()}}"
            },
            {
              "id": "demo",
              "title": "演示插件",
              "version": "0.9.0",
              "downloadUrl": "http://127.0.0.1:8080/demo.zip",
              "iconUrl": "http://example.com/unsafe.png",
              "sha256": "{{Sha}}"
            }
          ]
        }
        """;

        var entries = PluginCatalogParser.Parse(json);

        Assert.Equal(2, entries.Count);
        Assert.Equal("wordpdf", entries[0].Id);
        Assert.Equal("1.2.0", entries[0].Version);
        Assert.Equal(Sha, entries[0].Sha256);
        Assert.Equal("转PDF", entries[0].Glyph);
        Assert.Equal("standalone", entries[0].Kind);
        Assert.Equal("interactive", entries[1].Kind);
        Assert.Equal("", entries[1].IconUrl);
        Assert.Equal("http://127.0.0.1:8080/demo.zip", entries[1].DownloadUrl);
    }

    [Fact]
    public void CatalogParser_skips_invalid_entries_and_duplicates()
    {
        var json = $$"""
        {
          "plugins": [
            {"id":"good","title":"好插件","version":"1.0.0","downloadUrl":"https://example.com/a.zip","sha256":"{{Sha}}"},
            {"id":"good","title":"重复","version":"2.0.0","downloadUrl":"https://example.com/b.zip","sha256":"{{Sha}}"},
            {"id":"bad id","title":"坏标识","version":"1.0.0","downloadUrl":"https://example.com/a.zip","sha256":"{{Sha}}"},
            {"id":"notitle","title":"","version":"1.0.0","downloadUrl":"https://example.com/a.zip","sha256":"{{Sha}}"},
            {"id":"badver","title":"坏版本","version":"oops","downloadUrl":"https://example.com/a.zip","sha256":"{{Sha}}"},
            {"id":"http","title":"明文下载","version":"1.0.0","downloadUrl":"http://example.com/a.zip","sha256":"{{Sha}}"},
            {"id":"badsha","title":"坏校验","version":"1.0.0","downloadUrl":"https://example.com/a.zip","sha256":"1234"},
            {"id":"badkind","title":"坏类型","version":"1.0.0","kind":"service","downloadUrl":"https://example.com/a.zip","sha256":"{{Sha}}"},
            "oops"
          ]
        }
        """;

        var entries = PluginCatalogParser.Parse(json);

        var entry = Assert.Single(entries);
        Assert.Equal("good", entry.Id);
        Assert.Equal("1.0.0", entry.Version);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"plugins":{}}""")]
    public void CatalogParser_rejects_broken_catalog(string json)
    {
        Assert.Throws<PluginCatalogException>(() => PluginCatalogParser.Parse(json));
    }

    [Theory]
    [InlineData("https://example.com/a.zip", true)]
    [InlineData("http://127.0.0.1:8080/a.zip", true)]
    [InlineData("http://example.com/a.zip", false)]
    [InlineData("ftp://example.com/a.zip", false)]
    [InlineData("file:///C:/a.zip", false)]
    [InlineData("", false)]
    public void CatalogParser_checks_safe_urls(string url, bool expected) =>
        Assert.Equal(expected, PluginCatalogParser.IsSafeUrl(url));

    [Theory]
    [InlineData("1.10.0", "1.9.9", true)]
    [InlineData("v1.2.0-rc1", "1.2.0", false)]
    [InlineData("2.0.0", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("oops", "1.0.0", false)]
    public void CatalogParser_is_newer(string remote, string local, bool expected) =>
        Assert.Equal(expected, PluginCatalogParser.IsNewer(remote, local));

    [Fact]
    public async Task CatalogService_refresh_caches_and_downloads_package_with_progress()
    {
        using var temp = new TempDirectory();
        var cachePath = Path.Combine(temp.Root, "cache", "plugins.json");
        var package = Encoding.UTF8.GetBytes("fake plugin package bytes");
        var requests = new List<string>();
        var catalogJson = $$"""
        {
          "plugins": [
            {
              "id": "demo",
              "title": "演示插件",
              "version": "1.0.0",
              "description": "说明",
              "downloadUrl": "https://example.com/demo.zip",
              "sha256": "{{Sha}}"
            }
          ]
        }
        """;
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            if (uri.EndsWith("plugins.json", StringComparison.Ordinal))
            {
                return JsonResponse(catalogJson);
            }

            if (uri.EndsWith("demo.zip", StringComparison.Ordinal))
            {
                return ByteResponse(package);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var service = new PluginCatalogService(
            "https://example.com/update/plugins.json",
            cachePath,
            Path.Combine(temp.Root, "icons"),
            new HttpClient(handler));

        var refreshed = await service.RefreshAsync(CancellationToken.None);
        var loaded = new PluginCatalogService("https://example.com/x", cachePath, Path.Combine(temp.Root, "icons"))
            .LoadCached();
        var target = Path.Combine(temp.Root, "download", "demo.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var progress = new List<double>();
        await service.DownloadAsync(refreshed[0], target, new SyncProgress(value => progress.Add(value)), CancellationToken.None);

        var entry = Assert.Single(refreshed);
        Assert.Equal("demo", entry.Id);
        Assert.NotNull(service.LastUpdatedUtc);
        Assert.Equal("demo", Assert.Single(loaded).Id);
        Assert.Equal(package, File.ReadAllBytes(target));
        Assert.Equal(1, progress[^1]);
        Assert.Contains("https://example.com/update/plugins.json", requests);
        Assert.Contains("https://example.com/demo.zip", requests);
    }

    [Fact]
    public async Task CatalogService_refresh_failure_preserves_cache()
    {
        using var temp = new TempDirectory();
        var cachePath = Path.Combine(temp.Root, "plugins.json");
        File.WriteAllText(
            cachePath,
            $$"""{"plugins":[{"id":"cached","title":"缓存","version":"1.0.0","downloadUrl":"https://example.com/a.zip","sha256":"{{Sha}}"}]}""",
            Encoding.UTF8);
        var service = new PluginCatalogService(
            "https://example.com/update/plugins.json",
            cachePath,
            Path.Combine(temp.Root, "icons"),
            new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway))));

        await Assert.ThrowsAsync<PluginCatalogException>(() => service.RefreshAsync(CancellationToken.None));

        Assert.Equal("cached", Assert.Single(service.LoadCached()).Id);
    }

    [Fact]
    public async Task CatalogService_download_rejects_unsafe_url_and_oversized_package()
    {
        using var temp = new TempDirectory();
        var calls = 0;
        var handler = new StubHandler(_ =>
        {
            calls++;
            return ByteResponse([1, 2, 3]);
        });
        var service = new PluginCatalogService(
            "https://example.com/update/plugins.json",
            Path.Combine(temp.Root, "plugins.json"),
            Path.Combine(temp.Root, "icons"),
            new HttpClient(handler));
        var unsafeEntry = new PluginCatalogEntry(
            "demo", "演示", "1.0.0", "", "", "interactive", "", "http://example.com/demo.zip", Sha);
        await Assert.ThrowsAsync<PluginCatalogException>(() =>
            service.DownloadAsync(unsafeEntry, Path.Combine(temp.Root, "a.zip"), null, CancellationToken.None));
        Assert.Equal(0, calls);

        var bigHandler = new StubHandler(_ =>
        {
            var response = ByteResponse([1]);
            response.Content.Headers.ContentLength = PluginCatalogService.MaxPluginPackageBytes + 1;
            return response;
        });
        var bigService = new PluginCatalogService(
            "https://example.com/update/plugins.json",
            Path.Combine(temp.Root, "plugins.json"),
            Path.Combine(temp.Root, "icons"),
            new HttpClient(bigHandler));
        var safeEntry = unsafeEntry with { DownloadUrl = "https://example.com/demo.zip" };
        await Assert.ThrowsAsync<PluginCatalogException>(() =>
            bigService.DownloadAsync(safeEntry, Path.Combine(temp.Root, "b.zip"), null, CancellationToken.None));
    }

    [Fact]
    public async Task CatalogService_icon_is_cached_and_reused()
    {
        using var temp = new TempDirectory();
        var iconsRoot = Path.Combine(temp.Root, "icons");
        var iconRequests = 0;
        var handler = new StubHandler(_ =>
        {
            iconRequests++;
            return ByteResponse([9, 8, 7, 6]);
        });
        var service = new PluginCatalogService(
            "https://example.com/update/plugins.json",
            Path.Combine(temp.Root, "plugins.json"),
            iconsRoot,
            new HttpClient(handler));
        var entry = new PluginCatalogEntry(
            "demo", "演示", "1.0.0", "", "", "interactive", "https://example.com/demo.png", "https://example.com/demo.zip", Sha);

        var first = await service.EnsureIconAsync(entry, CancellationToken.None);
        var second = await service.EnsureIconAsync(entry, CancellationToken.None);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(first, service.GetCachedIconPath("demo"));
        Assert.Equal(1, iconRequests);
        Assert.Equal(new byte[] { 9, 8, 7, 6 }, File.ReadAllBytes(first!));
    }

    [Fact]
    public async Task CatalogService_icon_without_url_or_unsafe_url_returns_null()
    {
        using var temp = new TempDirectory();
        var service = new PluginCatalogService(
            "https://example.com/update/plugins.json",
            Path.Combine(temp.Root, "plugins.json"),
            Path.Combine(temp.Root, "icons"),
            new HttpClient(new StubHandler(_ => throw new InvalidOperationException("不应联网"))));
        var noIcon = new PluginCatalogEntry("a", "A", "1.0.0", "", "", "interactive", "", "https://example.com/a.zip", Sha);
        var unsafeIcon = noIcon with { Id = "b", IconUrl = "http://example.com/icon.png" };

        Assert.Null(await service.EnsureIconAsync(noIcon, CancellationToken.None));
        Assert.Null(await service.EnsureIconAsync(unsafeIcon, CancellationToken.None));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(responder(request));
        }
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private static HttpResponseMessage JsonResponse(string json)
    {
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        content.Headers.ContentLength = Encoding.UTF8.GetByteCount(json);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static HttpResponseMessage ByteResponse(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentLength = bytes.Length;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"buoy-remote-tests-{Guid.NewGuid():N}");

        public TempDirectory()
        {
            Directory.CreateDirectory(Root);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
