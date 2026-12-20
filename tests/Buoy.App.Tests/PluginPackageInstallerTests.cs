using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Buoy.App.Plugins;
using Buoy.App.Services;

namespace Buoy.App.Tests;

public sealed class PluginPackageInstallerTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        $"buoy-installer-tests-{Guid.NewGuid():N}");

    public PluginPackageInstallerTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public void Stage_extracts_top_folder_and_commit_installs_plugin()
    {
        var (entry, zip) = CreatePackage("demo", "1.0.0", "Demo.Plugin", wrapInFolder: true);
        var pluginsRoot = Path.Combine(_root, "plugins");
        var pendingRoot = Path.Combine(_root, "pending");
        var backupsRoot = Path.Combine(_root, "backups");
        var stagingRoot = Path.Combine(_root, "staging");

        var staged = PluginPackageInstaller.Stage(zip, entry, entry.Sha256, stagingRoot);
        var outcome = PluginPackageInstaller.Commit(staged, pluginsRoot, pendingRoot, backupsRoot);

        Assert.Equal(PluginInstallOutcome.Installed, outcome);
        var installed = Path.Combine(pluginsRoot, "demo");
        Assert.True(File.Exists(Path.Combine(installed, "plugin.json")));
        Assert.True(File.Exists(Path.Combine(installed, "Demo.dll")));
        Assert.False(Directory.Exists(staged.StagingRoot));
        Assert.Empty(PluginPackageInstaller.GetPendingIds(pendingRoot));
    }

    [Fact]
    public void Stage_accepts_package_with_plugin_json_at_zip_root()
    {
        var (entry, zip) = CreatePackage("rootcase", "1.0.0", "Root.Plugin", wrapInFolder: false);
        var stagingRoot = Path.Combine(_root, "staging");

        var staged = PluginPackageInstaller.Stage(zip, entry, entry.Sha256, stagingRoot);

        Assert.True(File.Exists(Path.Combine(staged.PackageRoot, "plugin.json")));
    }

    [Fact]
    public void Stage_rejects_sha_mismatch()
    {
        var (entry, zip) = CreatePackage("demo", "1.0.0", "Demo.Plugin");
        var stagingRoot = Path.Combine(_root, "staging");

        var error = Assert.Throws<PluginInstallException>(() =>
            PluginPackageInstaller.Stage(zip, entry, new string('0', 64), stagingRoot));

        Assert.Contains("校验失败", error.Message);
        Assert.False(Directory.Exists(stagingRoot) && Directory.EnumerateDirectories(stagingRoot).Any());
    }

    [Fact]
    public void Stage_rejects_unsafe_zip_paths()
    {
        var manifest = ManifestJson("demo", "1.0.0", "Demo.Plugin");
        var zip = CreateZip(
            "unsafe.zip",
            ("demo/plugin.json", manifest),
            ("demo/Demo.dll", "stub"),
            ("../evil.txt", "bad"));
        var entry = Entry("demo", "1.0.0", zip);

        var error = Assert.Throws<PluginInstallException>(() =>
            PluginPackageInstaller.Stage(zip, entry, entry.Sha256, Path.Combine(_root, "staging")));

        Assert.Contains("不安全路径", error.Message);
    }

    [Fact]
    public void Stage_rejects_duplicate_zip_entries()
    {
        var manifest = ManifestJson("demo", "1.0.0", "Demo.Plugin");
        var zip = CreateZip(
            "duplicate.zip",
            ("plugin.json", manifest),
            ("Demo.dll", "one"),
            ("Demo.dll", "two"));
        var entry = Entry("demo", "1.0.0", zip);

        var error = Assert.Throws<PluginInstallException>(() =>
            PluginPackageInstaller.Stage(zip, entry, entry.Sha256, Path.Combine(_root, "staging")));

        Assert.Contains("不安全路径", error.Message);
    }

    [Fact]
    public void Stage_rejects_manifest_id_or_version_mismatch()
    {
        var zip = CreateZip(
            "mismatch.zip",
            ("plugin.json", ManifestJson("other", "1.0.0", "Demo.Plugin")),
            ("Demo.dll", "stub"));
        var entry = Entry("demo", "1.0.0", zip);

        var error = Assert.Throws<PluginInstallException>(() =>
            PluginPackageInstaller.Stage(zip, entry, entry.Sha256, Path.Combine(_root, "staging")));
        Assert.Contains("标识与目录不一致", error.Message);

        var versionZip = CreateZip(
            "version.zip",
            ("plugin.json", ManifestJson("demo", "1.1.0", "Demo.Plugin")),
            ("Demo.dll", "stub"));
        var versionEntry = Entry("demo", "1.0.0", versionZip);
        var versionError = Assert.Throws<PluginInstallException>(() =>
            PluginPackageInstaller.Stage(versionZip, versionEntry, versionEntry.Sha256, Path.Combine(_root, "staging")));
        Assert.Contains("版本与目录不一致", versionError.Message);
    }

    [Fact]
    public void Stage_rejects_missing_entry_assembly_and_unsafe_icon_path()
    {
        var missingEntryZip = CreateZip(
            "missing.zip",
            ("plugin.json", ManifestJson("demo", "1.0.0", "Missing.Plugin", assembly: "Missing.dll")),
            ("Demo.dll", "stub"));
        var entry = Entry("demo", "1.0.0", missingEntryZip);
        var missingError = Assert.Throws<PluginInstallException>(() =>
            PluginPackageInstaller.Stage(missingEntryZip, entry, entry.Sha256, Path.Combine(_root, "staging")));
        Assert.Contains("缺少入口程序集", missingError.Message);

        var unsafeIconZip = CreateZip(
            "icon.zip",
            ("plugin.json", ManifestJson("demo", "1.0.0", "Demo.Plugin", icon: "../outside.png")),
            ("Demo.dll", "stub"));
        var iconEntry = Entry("demo", "1.0.0", unsafeIconZip);
        var iconError = Assert.Throws<PluginInstallException>(() =>
            PluginPackageInstaller.Stage(unsafeIconZip, iconEntry, iconEntry.Sha256, Path.Combine(_root, "staging")));
        Assert.Contains("图标路径不安全", iconError.Message);
    }

    [Fact]
    public void Stage_supports_standalone_entry()
    {
        var manifest = """
        {"id":"tool","title":"独立工具","version":"1.0.0","kind":"standalone","entry":"Tool.exe"}
        """;
        var zip = CreateZip("standalone.zip", ("plugin.json", manifest), ("Tool.exe", "stub"));
        var entry = Entry("tool", "1.0.0", zip, kind: "standalone");

        var staged = PluginPackageInstaller.Stage(zip, entry, entry.Sha256, Path.Combine(_root, "staging"));

        Assert.True(File.Exists(Path.Combine(staged.PackageRoot, "Tool.exe")));
    }

    [Fact]
    public void Commit_replaces_existing_plugin_and_cleans_backup()
    {
        var pluginsRoot = Path.Combine(_root, "plugins");
        var pendingRoot = Path.Combine(_root, "pending");
        var backupsRoot = Path.Combine(_root, "backups");
        var stagingRoot = Path.Combine(_root, "staging");
        var (firstEntry, firstZip) = CreatePackage("demo", "1.0.0", "Demo.Plugin");
        var first = PluginPackageInstaller.Stage(firstZip, firstEntry, firstEntry.Sha256, stagingRoot);
        PluginPackageInstaller.Commit(first, pluginsRoot, pendingRoot, backupsRoot);

        var (secondEntry, secondZip) = CreatePackage("demo", "1.1.0", "Demo.Plugin");
        var second = PluginPackageInstaller.Stage(secondZip, secondEntry, secondEntry.Sha256, stagingRoot);
        var outcome = PluginPackageInstaller.Commit(second, pluginsRoot, pendingRoot, backupsRoot);

        Assert.Equal(PluginInstallOutcome.Installed, outcome);
        Assert.Contains(
            "1.1.0",
            File.ReadAllText(Path.Combine(pluginsRoot, "demo", "plugin.json")),
            StringComparison.Ordinal);
        Assert.True(!Directory.Exists(backupsRoot) || !Directory.EnumerateFileSystemEntries(backupsRoot).Any());
        Assert.True(!Directory.Exists(stagingRoot) || !Directory.EnumerateFileSystemEntries(stagingRoot).Any());
    }

    [Fact]
    public void Commit_schedules_pending_when_target_locked_then_apply_pending_installs()
    {
        var pluginsRoot = Path.Combine(_root, "plugins");
        var pendingRoot = Path.Combine(_root, "pending");
        var backupsRoot = Path.Combine(_root, "backups");
        var stagingRoot = Path.Combine(_root, "staging");
        var (firstEntry, firstZip) = CreatePackage("demo", "1.0.0", "Demo.Plugin");
        var first = PluginPackageInstaller.Stage(firstZip, firstEntry, firstEntry.Sha256, stagingRoot);
        PluginPackageInstaller.Commit(first, pluginsRoot, pendingRoot, backupsRoot);

        var (secondEntry, secondZip) = CreatePackage("demo", "1.1.0", "Demo.Plugin");
        var second = PluginPackageInstaller.Stage(secondZip, secondEntry, secondEntry.Sha256, stagingRoot);
        PluginInstallOutcome outcome;
        using (var held = new FileStream(
                   Path.Combine(pluginsRoot, "demo", "Demo.dll"),
                   FileMode.Open,
                   FileAccess.Read,
                   FileShare.Read))
        {
            outcome = PluginPackageInstaller.Commit(second, pluginsRoot, pendingRoot, backupsRoot);
            Assert.Equal(PluginInstallOutcome.PendingNextLaunch, outcome);
            Assert.True(PluginPackageInstaller.HasPending(pendingRoot, "demo"));
            Assert.Equal(["demo"], PluginPackageInstaller.GetPendingIds(pendingRoot));
            Assert.Contains(
                "1.0.0",
                File.ReadAllText(Path.Combine(pluginsRoot, "demo", "plugin.json")),
                StringComparison.Ordinal);
            Assert.Contains(
                "1.1.0",
                File.ReadAllText(Path.Combine(pendingRoot, "demo", "plugin.json")),
                StringComparison.Ordinal);
            Assert.False(Directory.Exists(second.StagingRoot));
        }

        var applied = PluginPackageInstaller.ApplyPending(pluginsRoot, pendingRoot, backupsRoot);

        Assert.Equal(["demo"], applied);
        Assert.Contains(
            "1.1.0",
            File.ReadAllText(Path.Combine(pluginsRoot, "demo", "plugin.json")),
            StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(pendingRoot, "demo")));
        Assert.True(!Directory.Exists(backupsRoot) || !Directory.EnumerateFileSystemEntries(backupsRoot).Any());
    }

    [Fact]
    public void ApplyPending_ignores_unrecognized_directories()
    {
        var pendingRoot = Path.Combine(_root, "pending");
        var pluginsRoot = Path.Combine(_root, "plugins");
        var backupsRoot = Path.Combine(_root, "backups");
        Directory.CreateDirectory(Path.Combine(pendingRoot, "bad id"));
        Directory.CreateDirectory(Path.Combine(pendingRoot, "empty"));
        File.WriteAllText(Path.Combine(pendingRoot, "empty", "plugin.json"), "not json");

        var applied = PluginPackageInstaller.ApplyPending(pluginsRoot, pendingRoot, backupsRoot);

        Assert.Empty(applied);
        Assert.Empty(PluginPackageInstaller.GetPendingIds(pendingRoot));
        Assert.False(Directory.Exists(pluginsRoot) && Directory.EnumerateFileSystemEntries(pluginsRoot).Any());
    }

    private (PluginCatalogEntry Entry, string ZipPath) CreatePackage(
        string id,
        string version,
        string typeName,
        string kind = "interactive",
        bool wrapInFolder = false)
    {
        var manifest = ManifestJson(id, version, typeName, kind: kind);
        var zip = CreateZip(
            $"{id}-{version}.zip",
            (wrapInFolder ? $"{id}/plugin.json" : "plugin.json", manifest),
            (wrapInFolder ? $"{id}/Demo.dll" : "Demo.dll", "stub"));
        return (Entry(id, version, zip, kind), zip);
    }

    private static string ManifestJson(
        string id,
        string version,
        string typeName,
        string kind = "interactive",
        string assembly = "Demo.dll",
        string? icon = null)
    {
        var iconField = icon is null ? "" : $",\"icon\":\"{icon}\"";
        var entry = kind == "standalone" ? "Tool.exe" : $"{assembly}!{typeName}";
        return $$"""
        {"id":"{{id}}","title":"演示插件","version":"{{version}}","kind":"{{kind}}","entry":"{{entry}}"{{iconField}}}
        """;
    }

    private static PluginCatalogEntry Entry(string id, string version, string zipPath, string kind = "interactive") =>
        new(
            id,
            "演示插件",
            version,
            "说明",
            "",
            kind,
            "",
            "https://example.com/demo.zip",
            UpdateService.ComputeSha256(zipPath));

    private string CreateZip(string name, params (string Name, string? Text)[] entries)
    {
        var path = Path.Combine(_root, name);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (entryName, text) in entries)
        {
            var entry = archive.CreateEntry(entryName);
            if (text is null)
            {
                continue;
            }

            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(text);
        }

        return path;
    }
}
