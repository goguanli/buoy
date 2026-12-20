using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Buoy.App.Services;

namespace Buoy.App.Tests;

public class UpdateServiceTests
{
    private const string Sha =
        "0000000000000000000000000000000000000000000000000000000000000000";

    [Theory]
    [InlineData("0.9.0", "0.8.0", true)]
    [InlineData("v0.9.0", "0.8.0", true)]
    [InlineData("0.10.0", "0.9.9", true)]
    [InlineData("0.8.0+abc123", "0.8.0", false)]
    [InlineData("0.8.0", "0.8.0", false)]
    [InlineData("0.8.0", "0.8.1", false)]
    [InlineData("oops", "0.8.0", false)]
    public void IsNewer_compares_versions(string remote, string local, bool expected) =>
        Assert.Equal(expected, UpdateService.IsNewer(remote, local));

    [Theory]
    [InlineData("1.1.0", "1.0.0", null, true)]
    [InlineData("1.1.0", "1.0.0", "", true)]
    [InlineData("1.1.0", "1.0.0", "1.1.0", false)]
    [InlineData("v1.1.0", "1.0.0", "1.1.0", false)]
    [InlineData("1.2.0", "1.0.0", "1.1.0", true)]
    [InlineData("1.0.0", "1.0.0", "1.1.0", false)]
    [InlineData("oops", "1.0.0", null, false)]
    public void ShouldNotify_respects_skipped_version(
        string remote,
        string current,
        string? skipped,
        bool expected) =>
        Assert.Equal(expected, UpdateService.ShouldNotify(remote, current, skipped));

    [Fact]
    public void ManifestUrls_use_gitee_then_github_raw()
    {
        Assert.Equal(
            "https://gitee.com/goguanli/buoy/raw/master/update/latest.json",
            UpdateService.ManifestUrl);
        Assert.Equal(
            "https://raw.githubusercontent.com/goguanli/buoy/master/update/latest.json",
            UpdateService.ManifestMirrorUrl);
        Assert.Equal(
            [UpdateService.ManifestUrl, UpdateService.ManifestMirrorUrl],
            UpdateService.ManifestUrls);
    }

    [Fact]
    public async Task CheckAsync_falls_back_to_github_raw_when_gitee_fails()
    {
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            return uri.StartsWith("https://gitee.com/", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : JsonResponse(ManifestJson("1.2.0"));
        });

        var manifest = await UpdateService.CheckAsync(
            CancellationToken.None, new HttpClient(handler));

        Assert.Equal("1.2.0", manifest.Version);
        Assert.Equal(UpdateService.ManifestUrls, requests);
    }

    [Fact]
    public async Task CheckAsync_falls_back_when_primary_manifest_is_invalid()
    {
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            return uri.StartsWith("https://gitee.com/", StringComparison.Ordinal)
                ? JsonResponse("not json")
                : JsonResponse(ManifestJson("1.3.0"));
        });

        var manifest = await UpdateService.CheckAsync(
            CancellationToken.None, new HttpClient(handler));

        Assert.Equal("1.3.0", manifest.Version);
        Assert.Equal(UpdateService.ManifestUrls, requests);
    }

    [Fact]
    public async Task CheckAsync_stops_at_primary_when_manifest_is_valid()
    {
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return JsonResponse(ManifestJson("1.1.0"));
        });

        var manifest = await UpdateService.CheckAsync(
            CancellationToken.None, new HttpClient(handler));

        Assert.Equal("1.1.0", manifest.Version);
        Assert.Equal([UpdateService.ManifestUrl], requests);
    }

    [Fact]
    public async Task CheckAsync_throws_after_both_manifest_sources_fail()
    {
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var error = await Assert.ThrowsAsync<UpdateException>(() =>
            UpdateService.CheckAsync(CancellationToken.None, new HttpClient(handler)));

        Assert.Equal("检查更新失败（HTTP 404）。", error.Message);
        Assert.Equal(UpdateService.ManifestUrls, requests);
    }

    [Fact]
    public void ParseManifest_reads_https_package()
    {
        var json = $$"""
        {"version":"0.9.0","url":"https://example.com/Buoy-0.9.0-setup.exe","sha256":"{{Sha}}"}
        """;

        var manifest = UpdateService.ParseManifest(json);

        Assert.Equal("0.9.0", manifest.Version);
        Assert.Equal("https://example.com/Buoy-0.9.0-setup.exe", manifest.Url);
        Assert.Equal(Sha, manifest.Sha256);
        Assert.Empty(manifest.Mirrors);
        Assert.Equal([manifest.Url], manifest.DownloadUrls);
    }

    [Fact]
    public void ParseManifest_reads_mirrors_and_builds_ordered_download_urls()
    {
        const string giteeUrl =
            "https://gitee.com/goguanli/buoy/releases/download/v1.0.0/Buoy-1.0.0-win-x64-setup.exe";
        const string githubUrl =
            "https://github.com/goguanli/buoy/releases/download/v1.0.0/Buoy-1.0.0-win-x64-setup.exe";
        var json = $$"""
        {
          "version": "1.0.0",
          "url": "{{giteeUrl}}",
          "mirrors": [
            "{{githubUrl}}",
            "{{giteeUrl}}",
            "http://example.com/unsafe.exe",
            "{{githubUrl}}",
            42
          ],
          "sha256": "{{Sha}}",
          "notes": ""
        }
        """;

        var manifest = UpdateService.ParseManifest(json);

        Assert.Equal(giteeUrl, manifest.Url);
        Assert.Equal([githubUrl], manifest.Mirrors);
        Assert.Equal([giteeUrl, githubUrl], manifest.DownloadUrls);
    }

    [Fact]
    public async Task DownloadAsync_falls_back_to_mirror_on_http_error()
    {
        using var temp = new TempDirectory();
        var bytes = Encoding.UTF8.GetBytes("installer-from-github");
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            return uri.StartsWith("https://gitee.com/", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.BadGateway)
                : ByteResponse(bytes);
        });
        var manifest = new UpdateManifest(
            "1.0.0",
            "https://gitee.com/goguanli/buoy/releases/download/v1.0.0/Buoy-setup.exe",
            Sha256For(bytes))
        {
            Mirrors = ["https://github.com/goguanli/buoy/releases/download/v1.0.0/Buoy-setup.exe"]
        };
        var target = Path.Combine(temp.Root, "Buoy-setup.exe");

        await UpdateService.DownloadAsync(
            manifest, target, null, CancellationToken.None, new HttpClient(handler));

        Assert.Equal(manifest.DownloadUrls, requests);
        Assert.Equal(bytes, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task DownloadAsync_falls_back_when_primary_checksum_mismatches()
    {
        using var temp = new TempDirectory();
        var wrong = Encoding.UTF8.GetBytes("broken primary payload");
        var good = Encoding.UTF8.GetBytes("mirror payload");
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            var uri = request.RequestUri!.AbsoluteUri;
            requests.Add(uri);
            return uri.StartsWith("https://gitee.com/", StringComparison.Ordinal)
                ? ByteResponse(wrong)
                : ByteResponse(good);
        });
        var manifest = new UpdateManifest(
            "1.0.0",
            "https://gitee.com/goguanli/buoy/releases/download/v1.0.0/Buoy-setup.exe",
            Sha256For(good))
        {
            Mirrors = ["https://github.com/goguanli/buoy/releases/download/v1.0.0/Buoy-setup.exe"]
        };
        var target = Path.Combine(temp.Root, "Buoy-setup.exe");

        await UpdateService.DownloadAsync(
            manifest, target, null, CancellationToken.None, new HttpClient(handler));

        Assert.Equal(manifest.DownloadUrls, requests);
        Assert.Equal(good, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task DownloadAsync_throws_after_all_sources_fail_and_removes_partial_file()
    {
        using var temp = new TempDirectory();
        var requests = new List<string>();
        var handler = new StubHandler(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var manifest = new UpdateManifest(
            "1.0.0",
            "https://gitee.com/goguanli/buoy/releases/download/v1.0.0/Buoy-setup.exe",
            Sha)
        {
            Mirrors = ["https://github.com/goguanli/buoy/releases/download/v1.0.0/Buoy-setup.exe"]
        };
        var target = Path.Combine(temp.Root, "Buoy-setup.exe");
        await File.WriteAllBytesAsync(target, [1, 2, 3]);

        var error = await Assert.ThrowsAsync<UpdateException>(() =>
            UpdateService.DownloadAsync(
                manifest, target, null, CancellationToken.None, new HttpClient(handler)));

        Assert.Equal("下载安装包失败（HTTP 404）。", error.Message);
        Assert.Equal(manifest.DownloadUrls, requests);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void ParseManifest_allows_loopback_http_for_tests()
    {
        var json = $$"""
        {"version":"0.9.0","url":"http://127.0.0.1:8765/a.exe","sha256":"{{Sha}}"}
        """;

        var manifest = UpdateService.ParseManifest(json);

        Assert.Equal("http://127.0.0.1:8765/a.exe", manifest.Url);
    }

    [Fact]
    public void ParseManifest_rejects_plain_http_download()
    {
        var json = $$"""
        {"version":"0.9.0","url":"http://example.com/a.exe","sha256":"{{Sha}}"}
        """;

        Assert.Throws<UpdateException>(() => UpdateService.ParseManifest(json));
    }

    [Fact]
    public void ParseManifest_rejects_missing_checksum()
    {
        const string json = """
        {"version":"0.9.0","url":"https://example.com/a.exe"}
        """;

        Assert.Throws<UpdateException>(() => UpdateService.ParseManifest(json));
    }

    [Fact]
    public void ParseManifest_rejects_invalid_version()
    {
        var json = $$"""
        {"version":"oops","url":"https://example.com/a.exe","sha256":"{{Sha}}"}
        """;

        Assert.Throws<UpdateException>(() => UpdateService.ParseManifest(json));
    }

    [Fact]
    public void ParseManifest_rejects_broken_json()
    {
        Assert.Throws<UpdateException>(() => UpdateService.ParseManifest("not json"));
    }

    [Fact]
    public void Sha256_matches_known_digest()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "buoy");
            Assert.Equal(
                "7204c35d280a5093149c44e3073d0a4b8c590d2769afdc4f7bb9e4e9367ddf00",
                UpdateService.ComputeSha256(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string ManifestJson(string version) => $$"""
        {"version":"{{version}}","url":"https://example.com/Buoy-{{version}}-setup.exe","sha256":"{{Sha}}"}
        """;

    private static HttpResponseMessage JsonResponse(string json)
    {
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static string Sha256For(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static HttpResponseMessage ByteResponse(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentLength = bytes.Length;
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(responder(request));
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            $"buoy-update-tests-{Guid.NewGuid():N}");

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
