using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Buoy.App.Plugins;

public sealed record PluginCatalogEntry(
    string Id,
    string Title,
    string Version,
    string Description,
    string Glyph,
    string Kind,
    string IconUrl,
    string DownloadUrl,
    string Sha256);

public sealed class PluginCatalogException : Exception
{
    public PluginCatalogException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>解析 update/plugins.json 静态插件目录；单条非法只跳过该条，不拖垮整份目录。</summary>
public static class PluginCatalogParser
{
    public const int MaxEntries = 200;
    public const int MaxDescriptionLength = 300;

    private static readonly Regex IdPattern = new(
        "^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ShaPattern = new(
        "^[0-9a-fA-F]{64}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<PluginCatalogEntry> Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new PluginCatalogException("插件目录格式不正确。", error);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("plugins", out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                throw new PluginCatalogException("插件目录格式不正确。");
            }

            var entries = new List<PluginCatalogEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in array.EnumerateArray())
            {
                if (entries.Count >= MaxEntries)
                {
                    break;
                }

                var entry = ParseEntry(item);
                if (entry is null || !seen.Add(entry.Id))
                {
                    continue;
                }

                entries.Add(entry);
            }

            return entries;
        }
    }

    public static PluginCatalogEntry? ParseEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var id = ReadString(item, "id");
        var title = ReadString(item, "title");
        var rawVersion = ReadString(item, "version");
        var downloadUrl = ReadString(item, "downloadUrl");
        var sha256 = ReadString(item, "sha256");
        if (!IsValidId(id) || title.Length == 0 || !IsSafeUrl(downloadUrl) || !ShaPattern.IsMatch(sha256))
        {
            return null;
        }

        var version = NormalizeVersion(rawVersion);
        if (!Version.TryParse(version, out _))
        {
            return null;
        }

        var kind = ReadString(item, "kind");
        if (kind.Length == 0)
        {
            kind = "interactive";
        }

        if (kind is not ("interactive" or "standalone"))
        {
            return null;
        }

        var description = ReadString(item, "description");
        if (description.Length > MaxDescriptionLength)
        {
            description = description[..MaxDescriptionLength];
        }

        var glyph = ReadString(item, "glyph");
        if (glyph.Length > 0 && glyph.Length > 4)
        {
            glyph = glyph[..4];
        }

        var icon = ReadString(item, "iconUrl");
        if (icon.Length > 0 && !IsSafeUrl(icon))
        {
            icon = "";
        }

        return new PluginCatalogEntry(
            id,
            title.Length > 60 ? title[..60] : title,
            version,
            description,
            glyph,
            kind,
            icon,
            downloadUrl,
            sha256.ToLowerInvariant());
    }

    public static bool IsValidId(string id) => !string.IsNullOrWhiteSpace(id) && IdPattern.IsMatch(id);

    public static bool IsSafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
    }

    public static string NormalizeVersion(string? version)
    {
        var value = (version ?? "").Trim().TrimStart('v', 'V');
        var cut = value.IndexOfAny(['-', '+']);
        return (cut >= 0 ? value[..cut] : value).Trim();
    }

    public static bool IsNewer(string remoteVersion, string localVersion) =>
        Version.TryParse(NormalizeVersion(remoteVersion), out var remote)
        && Version.TryParse(NormalizeVersion(localVersion), out var local)
        && remote > local;

    public static int CompareVersions(string? left, string? right)
    {
        if (Version.TryParse(NormalizeVersion(left), out var leftVersion)
            && Version.TryParse(NormalizeVersion(right), out var rightVersion))
        {
            return leftVersion.CompareTo(rightVersion);
        }

        return string.Compare(left ?? "", right ?? "", StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadString(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return "";
        }

        return element.GetString()?.Trim() ?? "";
    }
}
