using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Buoy.App.Services;

public sealed record UpdateManifest(string Version, string Url, string Sha256)
{
    public IReadOnlyList<string> Mirrors { get; init; } = [];

    public IReadOnlyList<string> DownloadUrls
    {
        get
        {
            if (Mirrors.Count == 0)
            {
                return [Url];
            }

            var urls = new List<string>(Mirrors.Count + 1) { Url };
            foreach (var mirror in Mirrors)
            {
                if (!urls.Contains(mirror, StringComparer.OrdinalIgnoreCase))
                {
                    urls.Add(mirror);
                }
            }

            return urls;
        }
    }
}

public sealed class UpdateException : Exception
{
    public UpdateException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>检查远程清单、下载安装包并调起安装器；由安装器原地覆盖已安装副本。</summary>
public static class UpdateService
{
    // 仓库公开后应用从这里取清单；安装包地址由清单的 url 与 mirrors 依次提供。
    public const string ManifestUrl = RemoteResources.RawBase + "update/latest.json";

    public const string ManifestMirrorUrl = RemoteResources.GitHubRawBase + "update/latest.json";

    public static IReadOnlyList<string> ManifestUrls { get; } = [ManifestUrl, ManifestMirrorUrl];

    private const long MaxPackageBytes = 300L * 1024 * 1024;

    private static readonly TimeSpan ManifestTimeout = TimeSpan.FromSeconds(15);

    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    public static string CurrentVersion
    {
        get
        {
            var version = typeof(UpdateService).Assembly.GetName().Version;
            return version?.ToString(3) ?? "0.0.0";
        }
    }

    public static bool IsNewer(string remoteVersion, string localVersion) =>
        Version.TryParse(NormalizeVersion(remoteVersion), out var remote)
        && Version.TryParse(NormalizeVersion(localVersion), out var local)
        && remote > local;

    public static bool ShouldNotify(
        string remoteVersion,
        string currentVersion,
        string? skippedVersion)
    {
        if (!IsNewer(remoteVersion, currentVersion))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(skippedVersion))
        {
            return true;
        }

        return !Version.TryParse(NormalizeVersion(skippedVersion), out var skipped)
            || !Version.TryParse(NormalizeVersion(remoteVersion), out var remote)
            || remote != skipped;
    }

    public static UpdateManifest ParseManifest(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new UpdateException("更新清单格式不正确。", error);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new UpdateException("更新清单格式不正确。");
            }

            var version = ReadString(root, "version");
            var url = ReadString(root, "url");
            var sha256 = ReadString(root, "sha256");
            if (!Version.TryParse(NormalizeVersion(version), out _))
            {
                throw new UpdateException("更新清单里的版本号无效。");
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback))
            {
                throw new UpdateException("更新下载地址不安全，已取消。");
            }

            if (sha256.Length != 64)
            {
                throw new UpdateException("更新清单缺少有效的校验值。");
            }

            return new UpdateManifest(version.Trim(), uri.AbsoluteUri, sha256)
            {
                Mirrors = ReadMirrors(root, uri.AbsoluteUri)
            };
        }
    }

    public static async Task<UpdateManifest> CheckAsync(
        CancellationToken cancellationToken,
        HttpClient? client = null)
    {
        var http = client ?? Client;
        Exception? lastError = null;
        foreach (var url in ManifestUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ManifestTimeout);
            try
            {
                using var response = await http
                    .GetAsync(url, timeout.Token)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new UpdateException($"检查更新失败（HTTP {(int)response.StatusCode}）。");
                }

                var json = await response.Content
                    .ReadAsStringAsync(timeout.Token)
                    .ConfigureAwait(false);
                return ParseManifest(json);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (
                error is UpdateException
                    or HttpRequestException
                    or IOException
                    or OperationCanceledException)
            {
                lastError = error;
            }
        }

        if (lastError is UpdateException updateError)
        {
            throw updateError;
        }

        throw new UpdateException("检查更新失败，请确认网络后重试。", lastError);
    }

    public static async Task DownloadAsync(
        UpdateManifest manifest,
        string targetPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken,
        HttpClient? client = null)
    {
        var http = client ?? Client;
        Exception? lastError = null;
        foreach (var url in manifest.DownloadUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0);
            try
            {
                await DownloadFromUrlAsync(http, url, targetPath, progress, cancellationToken)
                    .ConfigureAwait(false);
                if (!string.Equals(
                        ComputeSha256(targetPath),
                        manifest.Sha256,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new UpdateException("安装包校验失败，已取消本次更新。");
                }

                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                TryDeleteFile(targetPath);
                throw;
            }
            catch (Exception error) when (
                error is UpdateException
                    or HttpRequestException
                    or IOException
                    or OperationCanceledException)
            {
                TryDeleteFile(targetPath);
                lastError = error;
            }
        }

        if (lastError is UpdateException updateError)
        {
            throw updateError;
        }

        throw new UpdateException("下载安装包失败，请检查网络后重试。", lastError);
    }

    private static async Task DownloadFromUrlAsync(
        HttpClient client,
        string url,
        string targetPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await client
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"下载安装包失败（HTTP {(int)response.StatusCode}）。");
        }

        var total = response.Content.Headers.ContentLength ?? -1;
        if (total > MaxPackageBytes)
        {
            throw new UpdateException("安装包体积异常，已停止下载。");
        }

        await using var source = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        await using var target = new FileStream(
            targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        var buffer = new byte[81920];
        long received = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            received += read;
            if (received > MaxPackageBytes)
            {
                throw new UpdateException("安装包体积异常，已停止下载。");
            }

            await target
                .WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
            if (total > 0)
            {
                progress?.Report((double)received / total);
            }
        }

        progress?.Report(1);
    }

    private static List<string> ReadMirrors(JsonElement root, string primaryUrl)
    {
        var mirrors = new List<string>();
        if (!root.TryGetProperty("mirrors", out var element)
            || element.ValueKind != JsonValueKind.Array)
        {
            return mirrors;
        }

        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var value = item.GetString();
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback))
            {
                continue;
            }

            var absolute = uri.AbsoluteUri;
            if (string.Equals(absolute, primaryUrl, StringComparison.OrdinalIgnoreCase)
                || mirrors.Exists(existing =>
                    string.Equals(existing, absolute, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            mirrors.Add(absolute);
        }

        return mirrors;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    public static void LaunchInstaller(string setupPath)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = setupPath,
            // 同一 AppId + UsePreviousAppDir：安装包在任何位置运行都会原地升级已安装副本
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH=1",
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(setupPath) ?? Path.GetTempPath()
        };
        if (Process.Start(startInfo) is null)
        {
            throw new UpdateException("无法启动安装程序。");
        }
    }

    public static string? BackupDatabase(string databasePath)
    {
        try
        {
            if (!File.Exists(databasePath))
            {
                return null;
            }

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var folder = Path.Combine(
                Path.GetDirectoryName(databasePath)!, "backups", $"pre-update-{stamp}");
            Directory.CreateDirectory(folder);
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var file = databasePath + suffix;
                if (File.Exists(file))
                {
                    File.Copy(file, Path.Combine(folder, Path.GetFileName(file)), true);
                }
            }

            return folder;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string ReadString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element)
            || element.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(element.GetString()))
        {
            throw new UpdateException($"更新清单缺少 {name} 字段。");
        }

        return element.GetString()!.Trim();
    }

    private static string NormalizeVersion(string version)
    {
        var value = version.Trim().TrimStart('v', 'V');
        var cut = value.IndexOfAny(['-', '+']);
        return cut >= 0 ? value[..cut] : value;
    }
}
