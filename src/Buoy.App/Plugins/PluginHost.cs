using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;
using Buoy.App.Platform;
using Buoy.App.ViewModels;
using Buoy.Plugins;

namespace Buoy.App.Plugins;

internal sealed class PluginHost : IDisposable
{
    private const string PluginsFolder = "plugins";
    private const string DataFolder = "plugin-data";

    private readonly BoardViewModel _viewModel;
    private readonly List<PluginEntry> _entries = [];
    private readonly string _pluginsRoot;
    private readonly string _builtInPluginsRoot;
    private readonly string _dataRoot;
    private readonly string _pendingRoot;
    private readonly string _backupsRoot;
    private bool _disposed;

    public PluginHost(BoardViewModel viewModel)
    {
        _viewModel = viewModel;
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _pluginsRoot = Path.Combine(appData, "Buoy", PluginsFolder);
        _builtInPluginsRoot = Path.Combine(AppContext.BaseDirectory, PluginsFolder);
        _dataRoot = Path.Combine(appData, "Buoy", DataFolder);
        _pendingRoot = Path.Combine(appData, "Buoy", "plugin-pending");
        _backupsRoot = Path.Combine(appData, "Buoy", "plugin-backups");
    }

    public IReadOnlyList<PluginBarItem> BarItems =>
        _entries.Where(entry => !IsDisabled(entry.Manifest.Id))
            .Select(entry => entry.BarItem)
            .ToList();

    /// <summary>管理界面用：全部插件（含停用）。</summary>
    public IReadOnlyList<PluginManagedItem> ManagedItems =>
        _entries.Select(entry => new PluginManagedItem(
            entry.Manifest.Id,
            entry.Manifest.Title,
            entry.Manifest.Version,
            entry.Manifest.Description,
            entry.BarItem.Glyph,
            entry.BarItem.Icon,
            entry.Manifest.Kind,
            entry.Directory,
            !IsDisabled(entry.Manifest.Id))).ToList();

    public bool IsDisabled(string id)
    {
        var raw = _viewModel.GetSetting("plugins.disabled");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(id, StringComparer.Ordinal);
    }

    public void SetDisabled(string id, bool disabled)
    {
        var ids = _viewModel.GetSetting("plugins.disabled")?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList() ?? [];
        bool changed;
        if (disabled)
        {
            changed = !ids.Contains(id, StringComparer.Ordinal);
            if (changed)
            {
                ids.Add(id);
            }
        }
        else
        {
            changed = ids.RemoveAll(item => string.Equals(item, id, StringComparison.Ordinal)) > 0;
        }
        if (!changed)
        {
            return;
        }

        _viewModel.SetSetting("plugins.disabled", string.Join(',', ids));
    }

    public string PluginsRoot => _pluginsRoot;

    public string PendingRoot => _pendingRoot;

    public string BackupsRoot => _backupsRoot;

    public void Load()
    {
        _entries.Clear();
        var applied = PluginPackageInstaller.ApplyPending(_pluginsRoot, _pendingRoot, _backupsRoot);
        if (applied.Count > 0)
        {
            CrashLogger.Write($"已应用待更新插件：{string.Join(", ", applied)}");
        }

        // 安装包内置插件优先发现；用户目录中的同 id 插件仅在版本不低于内置版本时覆盖，
        // 这样升级安装包后新的内置插件能盖掉旧版本用户副本，同时保留本地开发调试能力。
        LoadPluginsFrom(_builtInPluginsRoot, isBuiltIn: true);
        LoadPluginsFrom(_pluginsRoot, isBuiltIn: false);
    }

    /// <summary>更新前卸载指定插件：关窗、结束独立进程并释放程序集，便于替换插件目录。</summary>
    public bool UnloadForUpdate(string id)
    {
        var index = _entries.FindIndex(item =>
            string.Equals(item.Manifest.Id, id, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return true;
        }

        var entry = _entries[index];
        _entries.RemoveAt(index);
        return CloseEntry(entry, stopStandaloneAlways: true);
    }

    private void LoadPluginsFrom(string root, bool isBuiltIn)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var directory in Directory.EnumerateDirectories(root)
                     .OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
        {
            var manifestPath = Path.Combine(directory, "plugin.json");
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            var manifest = PluginManifest.Load(manifestPath);
            if (manifest is null)
            {
                CrashLogger.Write($"插件清单无法解析：{manifestPath}");
                continue;
            }

            if (string.IsNullOrWhiteSpace(manifest.Id) || string.IsNullOrWhiteSpace(manifest.Title))
            {
                CrashLogger.Write($"插件清单缺少 id 或 title：{manifestPath}");
                continue;
            }

            if (manifest.Kind is not ("interactive" or "standalone"))
            {
                CrashLogger.Write($"插件 {manifest.Id} 的 kind 无效：{manifest.Kind}");
                continue;
            }

            var entry = new PluginEntry(manifest, directory, CreateBarItem(manifest, directory));
            var existingIndex = _entries.FindIndex(item =>
                string.Equals(item.Manifest.Id, manifest.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIndex < 0)
            {
                _entries.Add(entry);
                continue;
            }

            var existing = _entries[existingIndex];
            if (!isBuiltIn && CompareVersions(manifest.Version, existing.Manifest.Version) >= 0)
            {
                _entries[existingIndex] = entry;
                CrashLogger.Write(
                    $"插件 {manifest.Id} 使用用户目录版本 {manifest.Version}，覆盖内置版本 {existing.Manifest.Version}。");
            }
            else
            {
                CrashLogger.Write(
                    $"插件 {manifest.Id} 使用内置版本 {existing.Manifest.Version}，忽略 {directory} 中的版本 {manifest.Version}。");
            }
        }
    }

    private static int CompareVersions(string left, string right)
    {
        if (Version.TryParse(left, out var leftVersion) && Version.TryParse(right, out var rightVersion))
        {
            return leftVersion.CompareTo(rightVersion);
        }

        return string.Compare(left, right, StringComparison.OrdinalIgnoreCase);
    }

    public void Open(string id)
    {
        var entry = _entries.FirstOrDefault(item => item.BarItem.Id == id);
        if (entry is null)
        {
            return;
        }

        try
        {
            if (entry.IsInteractive)
            {
                OpenInteractive(entry);
            }
            else
            {
                OpenStandalone(entry);
            }
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            MessageBox.Show(
                $"插件“{entry.Manifest.Title}”打开失败：{exception.Message}",
                "小浮标",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var entry in _entries)
        {
            CloseEntry(entry, stopStandaloneAlways: false);
        }

        _entries.Clear();
    }

    private static bool CloseEntry(PluginEntry entry, bool stopStandaloneAlways)
    {
        var released = true;
        try
        {
            entry.Plugin?.Shutdown();
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            released = false;
        }

        try
        {
            entry.Window?.Close();
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
        }

        entry.Window = null;
        entry.Plugin = null;

        if ((stopStandaloneAlways || !entry.Manifest.KeepAlive)
            && entry.Process is { } process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(3000);
                }
            }
            catch (Exception exception)
            {
                CrashLogger.Write(exception);
                released = false;
            }
            finally
            {
                process.Dispose();
            }
        }

        entry.Process = null;

        if (entry.Context is { } context)
        {
            try
            {
                var weak = new WeakReference(context);
                context.Unload();
                for (var i = 0; i < 10 && weak.IsAlive; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
            }
            catch (Exception exception)
            {
                CrashLogger.Write(exception);
                released = false;
            }
        }

        entry.Context = null;
        return released;
    }

    private void OpenInteractive(PluginEntry entry)
    {
        if (entry.Window is { IsLoaded: true } open)
        {
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        EnsureInteractiveLoaded(entry);
        var context = CreateContext(entry);
        var window = entry.Plugin!.CreateWindow(context);
        if (window is null)
        {
            var view = entry.Plugin.CreateView(context);
            if (view is null)
            {
                throw new InvalidOperationException("插件既没有返回窗口，也没有返回视图。");
            }

            window = new PluginShellWindow(entry.Manifest.Title, entry.Manifest.Width, entry.Manifest.Height, view);
        }

        entry.Window = window;
        window.Closed += (_, _) => entry.Window = null;
        window.Show();
        window.Activate();
    }

    private void EnsureInteractiveLoaded(PluginEntry entry)
    {
        if (entry.Plugin is not null)
        {
            return;
        }

        var (assemblyFile, typeName) = SplitEntry(entry.Manifest.Entry);
        var assemblyPath = Path.Combine(entry.Directory, assemblyFile);
        if (!File.Exists(assemblyPath))
        {
            throw new FileNotFoundException($"找不到插件程序集 {assemblyFile}", assemblyPath);
        }

        var context = new PluginLoadContext(assemblyPath);
        var assembly = context.LoadFromAssemblyPath(assemblyPath);
        var type = assembly.GetType(typeName, throwOnError: true)!;
        if (!typeof(IBuoyPlugin).IsAssignableFrom(type))
        {
            throw new InvalidOperationException($"{typeName} 没有实现 IBuoyPlugin。");
        }

        entry.Context = context;
        entry.Plugin = (IBuoyPlugin)Activator.CreateInstance(type)!;
    }

    private void OpenStandalone(PluginEntry entry)
    {
        if (entry.Process is { HasExited: false } running)
        {
            if (running.MainWindowHandle != IntPtr.Zero)
            {
                NativeMethods.ShowWindowAsync(running.MainWindowHandle, NativeMethods.SwShowRestore);
                NativeMethods.SetForegroundWindow(running.MainWindowHandle);
            }

            return;
        }

        var exePath = Path.Combine(entry.Directory, entry.Manifest.Entry);
        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException($"找不到插件程序 {entry.Manifest.Entry}", exePath);
        }

        entry.Process = Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = entry.Directory,
            UseShellExecute = true
        });
    }

    private IPluginContext CreateContext(PluginEntry entry)
    {
        var storage = Path.Combine(_dataRoot, entry.Manifest.Id);
        Directory.CreateDirectory(storage);
        return new HostPluginContext(_viewModel, storage);
    }

    private static (string AssemblyFile, string TypeName) SplitEntry(string entry)
    {
        var index = entry.LastIndexOf('!');
        if (index <= 0 || index == entry.Length - 1)
        {
            throw new InvalidOperationException($"interactive 插件的 entry 必须是“程序集!类型”：{entry}");
        }

        return (entry[..index], entry[(index + 1)..]);
    }

    private static PluginBarItem CreateBarItem(PluginManifest manifest, string directory)
    {
        var glyph = manifest.Glyph;
        if (string.IsNullOrWhiteSpace(glyph))
        {
            glyph = manifest.Title.Length > 0
                ? StringInfo.GetNextTextElement(manifest.Title)
                : "?";
        }

        return new PluginBarItem(manifest.Id, manifest.Title, glyph, LoadIcon(manifest, directory));
    }

    private static BitmapImage? LoadIcon(PluginManifest manifest, string directory)
    {
        if (string.IsNullOrWhiteSpace(manifest.Icon))
        {
            return null;
        }

        var path = Path.Combine(directory, manifest.Icon);
        if (!File.Exists(path))
        {
            CrashLogger.Write($"插件 {manifest.Id} 的图标不存在：{path}");
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception exception)
        {
            CrashLogger.Write(exception);
            return null;
        }
    }
}