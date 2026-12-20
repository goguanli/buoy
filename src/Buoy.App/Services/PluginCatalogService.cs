using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Buoy.App.Plugins;

namespace Buoy.App.Services;

/// <summary>拉取/缓存在线插件目录，以及下载插件包与目录图标。</summary>
public sealed class PluginCatalogService
{
    public const long MaxPluginPackageBytes = 32L * 1024 * 1024;
    public const long MaxIconBytes = 512L * 1024;
    private const int MaxCatalogBytes = 512 * 1024;

    private static readonly HttpClient SharedClient = new()
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    private readonly string _catalogUrl;
    private readonly string _cachePath;
    private readonly string _iconsRoot;
    private readonly HttpClient _client;

    public PluginCatalogService(
        string? catalogUrl = null,
        string? cachePath = null,
        string? iconsRoot = null,
        HttpClient? client = null)
    {
        _catalogUrl = catalogUrl ?? RemoteResources.PluginCatalogUrl;
        _cachePath = cachePath ?? DefaultCachePath;
        _iconsRoot = iconsRoot ?? DefaultIconsRoot;
        _client = client ?? SharedClient;
    }

    public static string DefaultCachePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Buoy",
        "cache",
        "plugins.json");

    public static string DefaultIconsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Buoy",
        "plugin-icons");

    public DateTime? LastUpdatedUtc { get; private set; }

    public IReadOnlyList<PluginCatalogEntry> LoadCached()
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return [];
            }

            var entries = PluginCatalogParser.Parse(File.ReadAllText(_cachePath));
            LastUpdatedUtc = File.GetLastWriteTimeUtc(_cachePath);
            return entries;
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            return [];
        }
    }

    public async Task<IReadOnlyList<PluginCatalogEntry>> RefreshAsync(CancellationToken cancellationToken)
    {
        using var response = await _client
            .GetAsync(_catalogUrl, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new PluginCatalogException($"获取插件目录失败（HTTP {(int)response.StatusCode}）。");
        }

        if (response.Content.Headers.ContentLength > MaxCatalogBytes)
        {
            throw new PluginCatalogException("插件目录体积异常。");
        }

        var json = await response.Content
            .ReadAsStringAsync(cancellationToken)
            .ConfigureAwait(false);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxCatalogBytes)
        {
            throw new PluginCatalogException("插件目录体积异常。");
        }

        var entries = PluginCatalogParser.Parse(json);
        try
        {
            RemoteCache.WriteText(_cachePath, json);
            LastUpdatedUtc = DateTime.UtcNow;
        }
        catch (IOException exception)
        {
            CrashLogger.Write(exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            CrashLogger.Write(exception);
        }

        return entries;
    }

    public async Task DownloadAsync(
        PluginCatalogEntry entry,
        string targetPath,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (!PluginCatalogParser.IsSafeUrl(entry.DownloadUrl))
        {
            throw new PluginCatalogException("插件下载地址不安全，已取消。");
        }

        using var response = await _client
            .GetAsync(entry.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new PluginCatalogException($"下载「{entry.Title}」失败（HTTP {(int)response.StatusCode}）。");
        }

        var total = response.Content.Headers.ContentLength ?? -1;
        if (total > MaxPluginPackageBytes)
        {
            throw new PluginCatalogException("插件包体积异常，已停止下载。");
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
            if (received > MaxPluginPackageBytes)
            {
                throw new PluginCatalogException("插件包体积异常，已停止下载。");
            }

            await target
                .WriteAsync(buffer.AsMemory(0, read), cancellationToken)
                .ConfigureAwait(false);
            if (total > 0)
            {
                progress?.Report(Math.Min(1, (double)received / total));
            }
        }

        progress?.Report(1);
    }

    public string? GetCachedIconPath(string id)
    {
        var path = IconPath(id);
        return File.Exists(path) ? path : null;
    }

    public async Task<string?> EnsureIconAsync(PluginCatalogEntry entry, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(entry.IconUrl) || !PluginCatalogParser.IsSafeUrl(entry.IconUrl))
        {
            return null;
        }

        var path = IconPath(entry.Id);
        try
        {
            if (File.Exists(path))
            {
                var existing = new FileInfo(path);
                if (existing.Length is > 0 and <= MaxIconBytes)
                {
                    return path;
                }
            }

            using var response = await _client
                .GetAsync(entry.IconUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            if (response.Content.Headers.ContentLength > MaxIconBytes)
            {
                return null;
            }

            var bytes = await response.Content
                .ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > MaxIconBytes)
            {
                return null;
            }

            RemoteCache.WriteBytes(path, bytes);
            return path;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            return null;
        }
    }

    private string IconPath(string id) => Path.Combine(_iconsRoot, id + ".icon");
}
