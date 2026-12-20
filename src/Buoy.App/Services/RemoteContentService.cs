using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Buoy.App.Services;

public sealed class RemoteContentService
{
    private const int MaxContentBytes = 256 * 1024;

    private static readonly HttpClient SharedClient = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private readonly string _contentUrl;
    private readonly string _cachePath;
    private readonly HttpClient _client;

    public RemoteContentService(
        string? contentUrl = null,
        string? cachePath = null,
        HttpClient? client = null)
    {
        _contentUrl = contentUrl ?? RemoteResources.ContentUrl;
        _cachePath = cachePath ?? DefaultCachePath;
        _client = client ?? SharedClient;
    }

    public static string DefaultCachePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Buoy",
        "cache",
        "content.json");

    public RemoteContent LoadCached()
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return RemoteContent.Default;
            }

            var json = File.ReadAllText(_cachePath, Encoding.UTF8);
            return RemoteContent.Parse(json);
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            return RemoteContent.Default;
        }
    }

    public async Task<RemoteContent> RefreshAsync(CancellationToken cancellationToken)
    {
        using var response = await _client
            .GetAsync(_contentUrl, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new RemoteContentException($"获取内容配置失败（HTTP {(int)response.StatusCode}）。");
        }

        var length = response.Content.Headers.ContentLength;
        if (length > MaxContentBytes)
        {
            throw new RemoteContentException("内容配置体积异常。");
        }

        var json = await response.Content
            .ReadAsStringAsync(cancellationToken)
            .ConfigureAwait(false);
        if (Encoding.UTF8.GetByteCount(json) > MaxContentBytes)
        {
            throw new RemoteContentException("内容配置体积异常。");
        }

        var content = RemoteContent.Parse(json);
        try
        {
            RemoteCache.WriteText(_cachePath, json);
        }
        catch (IOException exception)
        {
            CrashLogger.Write(exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            CrashLogger.Write(exception);
        }

        return content;
    }
}
