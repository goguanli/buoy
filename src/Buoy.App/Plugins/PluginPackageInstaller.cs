using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Buoy.App.Services;

namespace Buoy.App.Plugins;

public enum PluginInstallOutcome
{
    Installed,
    PendingNextLaunch
}

public sealed class PluginInstallException : Exception
{
    public PluginInstallException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

public sealed record StagedPlugin(PluginCatalogEntry Entry, string StagingRoot, string PackageRoot);

/// <summary>校验、安全解压并原子替换用户插件目录；被占用时排到下次启动生效。</summary>
public static class PluginPackageInstaller
{
    public const long MaxPackageBytes = 32L * 1024 * 1024;
    public const long MaxExtractedBytes = 64L * 1024 * 1024;
    public const int MaxExtractedFiles = 500;

    public static string DefaultStagingRoot => Path.Combine(AppData, "Buoy", "plugin-staging");

    public static string DefaultPendingRoot => Path.Combine(AppData, "Buoy", "plugin-pending");

    public static string DefaultBackupsRoot => Path.Combine(AppData, "Buoy", "plugin-backups");

    private static string AppData => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static StagedPlugin Stage(
        string zipPath,
        PluginCatalogEntry entry,
        string expectedSha256,
        string stagingRoot)
    {
        var fileInfo = new FileInfo(zipPath);
        if (!fileInfo.Exists)
        {
            throw new PluginInstallException("插件包不存在，已取消安装。");
        }

        if (fileInfo.Length > MaxPackageBytes)
        {
            throw new PluginInstallException("插件包体积异常，已取消安装。");
        }

        if (!string.Equals(
                UpdateService.ComputeSha256(zipPath),
                expectedSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginInstallException("插件包校验失败，已取消安装。");
        }

        var stagingDir = Path.Combine(stagingRoot, $"{entry.Id}-{Guid.NewGuid():N}");
        var extractRoot = Path.Combine(stagingDir, "package");
        try
        {
            Directory.CreateDirectory(extractRoot);
            ExtractSafely(zipPath, extractRoot);
            var packageRoot = LocatePackageRoot(extractRoot, entry);
            return new StagedPlugin(entry, stagingDir, packageRoot);
        }
        catch (PluginInstallException)
        {
            DeleteQuietly(stagingDir);
            throw;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            DeleteQuietly(stagingDir);
            throw new PluginInstallException("插件包解压失败，已取消安装。", exception);
        }
    }

    public static PluginInstallOutcome Commit(
        StagedPlugin staged,
        string pluginsRoot,
        string pendingRoot,
        string backupsRoot)
    {
        Directory.CreateDirectory(pluginsRoot);
        var target = Path.Combine(pluginsRoot, staged.Entry.Id);
        if (!Directory.Exists(target))
        {
            try
            {
                Directory.Move(staged.PackageRoot, target);
                DeleteQuietly(staged.StagingRoot);
                return PluginInstallOutcome.Installed;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                CrashLogger.Write(exception);
                SchedulePending(staged, pendingRoot);
                return PluginInstallOutcome.PendingNextLaunch;
            }
        }

        var backup = Path.Combine(
            backupsRoot,
            $"{staged.Entry.Id}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}");
        try
        {
            Directory.CreateDirectory(backupsRoot);
            Directory.Move(target, backup);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CrashLogger.Write(exception);
            SchedulePending(staged, pendingRoot);
            return PluginInstallOutcome.PendingNextLaunch;
        }

        try
        {
            Directory.Move(staged.PackageRoot, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CrashLogger.Write(exception);
            try
            {
                if (!Directory.Exists(target) && Directory.Exists(backup))
                {
                    Directory.Move(backup, target);
                }
            }
            catch (Exception restoreError)
            {
                CrashLogger.Write(restoreError);
            }

            SchedulePending(staged, pendingRoot);
            return PluginInstallOutcome.PendingNextLaunch;
        }

        DeleteQuietly(backup);
        DeleteQuietly(staged.StagingRoot);
        return PluginInstallOutcome.Installed;
    }

    public static IReadOnlyList<string> GetPendingIds(string pendingRoot)
    {
        var ids = new List<string>();
        if (!Directory.Exists(pendingRoot))
        {
            return ids;
        }

        foreach (var directory in Directory.EnumerateDirectories(pendingRoot)
                     .OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(directory);
            var manifest = PluginManifest.Load(Path.Combine(directory, "plugin.json"));
            if (manifest is not null
                && PluginCatalogParser.IsValidId(name)
                && string.Equals(manifest.Id, name, StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(manifest.Id);
            }
        }

        return ids;
    }

    public static bool HasPending(string pendingRoot, string id) =>
        Directory.Exists(Path.Combine(pendingRoot, id));

    /// <summary>启动扫描插件目录前调用：把上次被占用而排队的更新替换到用户插件目录。</summary>
    public static IReadOnlyList<string> ApplyPending(
        string pluginsRoot,
        string pendingRoot,
        string backupsRoot)
    {
        var applied = new List<string>();
        if (!Directory.Exists(pendingRoot))
        {
            return applied;
        }

        foreach (var directory in Directory.EnumerateDirectories(pendingRoot)
                     .OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(directory);
            if (!PluginCatalogParser.IsValidId(name))
            {
                continue;
            }

            var manifest = PluginManifest.Load(Path.Combine(directory, "plugin.json"));
            if (manifest is null || !string.Equals(manifest.Id, name, StringComparison.OrdinalIgnoreCase))
            {
                CrashLogger.Write($"忽略无法识别的待更新插件目录：{directory}");
                continue;
            }

            Directory.CreateDirectory(pluginsRoot);
            var target = Path.Combine(pluginsRoot, manifest.Id);
            var backup = Path.Combine(
                backupsRoot,
                $"{manifest.Id}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}");
            string? movedBackup = null;
            try
            {
                if (Directory.Exists(target))
                {
                    Directory.CreateDirectory(backupsRoot);
                    Directory.Move(target, backup);
                    movedBackup = backup;
                }

                Directory.Move(directory, target);
                DeleteQuietly(movedBackup);
                applied.Add(manifest.Id);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                CrashLogger.Write(exception);
                try
                {
                    if (movedBackup is not null && !Directory.Exists(target) && Directory.Exists(movedBackup))
                    {
                        Directory.Move(movedBackup, target);
                    }
                }
                catch (Exception restoreError)
                {
                    CrashLogger.Write(restoreError);
                }
            }
        }

        return applied;
    }

    public static void DeleteQuietly(string? directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            Directory.Delete(directory, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            CrashLogger.Write(exception);
        }
    }

    private static void ExtractSafely(string zipPath, string extractRoot)
    {
        var rootFull = Path.GetFullPath(extractRoot).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        using var archive = ZipFile.OpenRead(zipPath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = 0;
        long total = 0;
        var buffer = new byte[81920];

        foreach (var item in archive.Entries)
        {
            var name = item.FullName.Replace('\\', '/');
            if (name.EndsWith('/'))
            {
                continue;
            }

            if (++files > MaxExtractedFiles)
            {
                throw new PluginInstallException("插件包文件数量异常，已取消安装。");
            }

            if (name.Length == 0
                || name.StartsWith('/')
                || name.Contains(':')
                || name.Split('/').Any(segment => segment is "" or "." or ".."))
            {
                throw new PluginInstallException("插件包包含不安全路径，已取消安装。");
            }

            var destination = Path.GetFullPath(
                Path.Combine(extractRoot, name.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)
                || !seen.Add(destination))
            {
                throw new PluginInstallException("插件包包含不安全路径，已取消安装。");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var source = item.Open();
            using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > MaxExtractedBytes)
                {
                    throw new PluginInstallException("插件包解压后体积异常，已取消安装。");
                }

                target.Write(buffer, 0, read);
            }
        }
    }

    private static string LocatePackageRoot(string extractRoot, PluginCatalogEntry entry)
    {
        var directManifest = Path.Combine(extractRoot, "plugin.json");
        string packageRoot;
        if (File.Exists(directManifest))
        {
            packageRoot = extractRoot;
        }
        else
        {
            var topDirectories = Directory.GetDirectories(extractRoot);
            if (topDirectories.Length != 1
                || !File.Exists(Path.Combine(topDirectories[0], "plugin.json")))
            {
                throw new PluginInstallException("插件包缺少 plugin.json，已取消安装。");
            }

            packageRoot = topDirectories[0];
        }

        ValidatePackageManifest(packageRoot, entry);
        return packageRoot;
    }

    private static void ValidatePackageManifest(string packageRoot, PluginCatalogEntry entry)
    {
        var manifestPath = Path.Combine(packageRoot, "plugin.json");
        var manifest = PluginManifest.Load(manifestPath);
        if (manifest is null)
        {
            throw new PluginInstallException("插件清单无法解析，已取消安装。");
        }

        if (!string.Equals(manifest.Id, entry.Id, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(manifest.Title))
        {
            throw new PluginInstallException("插件包标识与目录不一致，已取消安装。");
        }

        if (!string.Equals(
                PluginCatalogParser.NormalizeVersion(manifest.Version),
                PluginCatalogParser.NormalizeVersion(entry.Version),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginInstallException("插件包版本与目录不一致，已取消安装。");
        }

        if (manifest.Kind is not ("interactive" or "standalone"))
        {
            throw new PluginInstallException("插件包类型无效，已取消安装。");
        }

        if (!string.IsNullOrWhiteSpace(manifest.Icon)
            && !TryResolveInside(packageRoot, manifest.Icon, out _))
        {
            throw new PluginInstallException("插件包图标路径不安全，已取消安装。");
        }

        if (manifest.Kind == "interactive")
        {
            var cut = manifest.Entry.LastIndexOf('!');
            if (cut <= 0
                || cut == manifest.Entry.Length - 1
                || !TryResolveInside(packageRoot, manifest.Entry[..cut], out var assemblyPath)
                || !File.Exists(assemblyPath))
            {
                throw new PluginInstallException("插件包缺少入口程序集，已取消安装。");
            }
        }
        else if (!TryResolveInside(packageRoot, manifest.Entry, out var exePath)
                 || !File.Exists(exePath))
        {
            throw new PluginInstallException("插件包缺少入口程序，已取消安装。");
        }
    }

    private static bool TryResolveInside(string root, string relative, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(relative))
        {
            return false;
        }

        var normalized = relative.Trim().Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.Contains(':') || Path.IsPathRooted(normalized))
        {
            return false;
        }

        var segments = normalized.Split('/');
        if (segments.Any(segment => segment is "" or "." or ".."))
        {
            return false;
        }

        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }

    private static void SchedulePending(StagedPlugin staged, string pendingRoot)
    {
        try
        {
            Directory.CreateDirectory(pendingRoot);
            var pending = Path.Combine(pendingRoot, staged.Entry.Id);
            DeleteQuietly(pending);
            Directory.Move(staged.PackageRoot, pending);
            DeleteQuietly(staged.StagingRoot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DeleteQuietly(staged.StagingRoot);
            throw new PluginInstallException("插件文件被占用，且无法安排下次启动更新。", exception);
        }
    }
}
