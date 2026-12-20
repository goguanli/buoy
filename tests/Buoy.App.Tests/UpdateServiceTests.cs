using System.IO;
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
}
