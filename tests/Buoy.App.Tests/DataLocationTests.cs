using System;
using System.IO;
using Buoy.Data;

namespace Buoy.App.Tests;

/// <summary>数据目录跟随程序目录：旧数据搬迁、已有数据优先、不可写回退。</summary>
public sealed class DataLocationTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"buoy-paths-test-{Guid.NewGuid():N}");

    public DataLocationTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void Resolve_FreshInstall_CreatesDataFolderNextToProgram()
    {
        var portable = Path.Combine(_directory, "app", "data");
        var legacy = Path.Combine(_directory, "appdata", "Buoy");

        var resolved = BuoyPaths.ResolveDataRoot(portable, legacy);

        Assert.Equal(portable, resolved);
        Assert.True(Directory.Exists(portable));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Resolve_LegacyData_MovesWholeFolderNextToProgram()
    {
        var portable = Path.Combine(_directory, "app", "data");
        var legacy = Path.Combine(_directory, "appdata", "Buoy");
        WriteFile(Path.Combine(legacy, "buoy.db"), "legacy-db");
        WriteFile(Path.Combine(legacy, "item-photos", "p1.png"), "photo");
        WriteFile(Path.Combine(legacy, "plugins", "demo", "plugin.json"), "{}");
        WriteFile(Path.Combine(legacy, "cache", "content.json"), "{}");

        var resolved = BuoyPaths.ResolveDataRoot(portable, legacy);

        Assert.Equal(portable, resolved);
        Assert.Equal("legacy-db", File.ReadAllText(Path.Combine(portable, "buoy.db")));
        Assert.Equal("photo", File.ReadAllText(Path.Combine(portable, "item-photos", "p1.png")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(portable, "plugins", "demo", "plugin.json")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(portable, "cache", "content.json")));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Resolve_LegacyData_TargetFolderAlreadyEmpty_StillMigrates()
    {
        var portable = Path.Combine(_directory, "app", "data");
        var legacy = Path.Combine(_directory, "appdata", "Buoy");
        Directory.CreateDirectory(portable);
        WriteFile(Path.Combine(legacy, "buoy.db"), "legacy-db");
        WriteFile(Path.Combine(legacy, "avatars", "a1.png"), "avatar");

        var resolved = BuoyPaths.ResolveDataRoot(portable, legacy);

        Assert.Equal(portable, resolved);
        Assert.Equal("legacy-db", File.ReadAllText(Path.Combine(portable, "buoy.db")));
        Assert.Equal("avatar", File.ReadAllText(Path.Combine(portable, "avatars", "a1.png")));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public void Resolve_PortableDataExists_WinsAndLeavesLegacyUntouched()
    {
        var portable = Path.Combine(_directory, "app", "data");
        var legacy = Path.Combine(_directory, "appdata", "Buoy");
        WriteFile(Path.Combine(portable, "buoy.db"), "current-db");
        WriteFile(Path.Combine(legacy, "buoy.db"), "stale-db");

        var resolved = BuoyPaths.ResolveDataRoot(portable, legacy);

        Assert.Equal(portable, resolved);
        Assert.Equal("current-db", File.ReadAllText(Path.Combine(portable, "buoy.db")));
        Assert.Equal("stale-db", File.ReadAllText(Path.Combine(legacy, "buoy.db")));
    }

    [Fact]
    public void Resolve_PortableNotWritable_KeepsUsingLegacyData()
    {
        var blocker = Path.Combine(_directory, "blocked");
        WriteFile(blocker, "a file where the program folder should be");
        var portable = Path.Combine(blocker, "data");
        var legacy = Path.Combine(_directory, "appdata", "Buoy");
        WriteFile(Path.Combine(legacy, "buoy.db"), "legacy-db");
        WriteFile(Path.Combine(legacy, "item-photos", "p1.png"), "photo");

        var resolved = BuoyPaths.ResolveDataRoot(portable, legacy);

        Assert.Equal(legacy, resolved);
        Assert.Equal("legacy-db", File.ReadAllText(Path.Combine(legacy, "buoy.db")));
        Assert.Equal("photo", File.ReadAllText(Path.Combine(legacy, "item-photos", "p1.png")));
    }

    [Fact]
    public void Resolve_LegacyWithoutDatabase_StartsFreshNextToProgram()
    {
        var portable = Path.Combine(_directory, "app", "data");
        var legacy = Path.Combine(_directory, "appdata", "Buoy");
        WriteFile(Path.Combine(legacy, "plugins", "demo", "plugin.json"), "{}");

        var resolved = BuoyPaths.ResolveDataRoot(portable, legacy);

        Assert.Equal(portable, resolved);
        Assert.False(File.Exists(Path.Combine(portable, "buoy.db")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(legacy, "plugins", "demo", "plugin.json")));
    }

    private static void WriteFile(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
