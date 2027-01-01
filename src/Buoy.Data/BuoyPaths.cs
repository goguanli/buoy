namespace Buoy.Data;

/// <summary>
/// 用户数据目录：跟在程序目录下的 data 文件夹，重装系统或整目录拷贝时数据随程序走。
/// 旧版本把数据放在 %APPDATA%\Buoy，首次启动时整份搬过来；程序目录不可写时退回旧位置。
/// </summary>
public static class BuoyPaths
{
    public const string DataFolderName = "data";

    public static string PortableRoot { get; } = Path.Combine(AppContext.BaseDirectory, DataFolderName);

    public static string LegacyRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Buoy");

    public static string DataRoot { get; private set; } = PortableRoot;

    public static string DatabaseFile => Path.Combine(DataRoot, "buoy.db");

    /// <summary>启动时最先调用：选定数据目录，必要时把 %APPDATA%\Buoy 的旧数据搬到程序目录。</summary>
    public static void Initialize() => DataRoot = ResolveDataRoot(PortableRoot, LegacyRoot);

    /// <summary>优先用程序目录下的 data；旧位置有数据时整份搬来，搬不动或不可写则继续用旧位置。</summary>
    public static string ResolveDataRoot(string portableRoot, string legacyRoot)
    {
        if (File.Exists(Path.Combine(portableRoot, "buoy.db")))
        {
            return portableRoot;
        }

        if (File.Exists(Path.Combine(legacyRoot, "buoy.db")))
        {
            return TryMigrate(legacyRoot, portableRoot) ? portableRoot : legacyRoot;
        }

        return IsWritable(portableRoot) ? portableRoot : legacyRoot;
    }

    private static bool TryMigrate(string legacyRoot, string portableRoot)
    {
        string? staging = null;
        try
        {
            // 同一磁盘直接改名，不复制
            if (!Directory.Exists(portableRoot))
            {
                try
                {
                    Directory.Move(legacyRoot, portableRoot);
                    return true;
                }
                catch (IOException)
                {
                    // 跨盘无法改名，退回复制
                }
            }

            var parent = Path.GetDirectoryName(portableRoot);
            if (string.IsNullOrEmpty(parent))
            {
                return false;
            }

            Directory.CreateDirectory(parent);
            staging = portableRoot + ".migrating";
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }

            CopyDirectory(legacyRoot, staging);
            if (!File.Exists(Path.Combine(staging, "buoy.db")))
            {
                return false;
            }

            if (Directory.Exists(portableRoot))
            {
                if (Directory.EnumerateFileSystemEntries(portableRoot).Any())
                {
                    return false;
                }

                Directory.Delete(portableRoot);
            }

            Directory.Move(staging, portableRoot);
            staging = null;
            TryDeleteDirectory(legacyRoot);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (staging is not null)
            {
                TryDeleteDirectory(staging);
            }
        }
    }

    private static bool IsWritable(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            var probe = Path.Combine(root, ".write-test");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // 删除失败不影响已经定下来的数据目录
        }
    }
}
