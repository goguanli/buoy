using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Buoy.Sample.Meal;

/// <summary>一次开转结果：当时的词条文字快照 + 本地时间。</summary>
internal sealed record MealRecord(string Name, DateTime At);

/// <summary>
/// 词条持久化：StorageDirectory\entries.json 里存一个字符串数组。
/// 读取时做去重、去空、截断。没有文件、空数组或坏文件都返回空列表，
/// 不内置任何默认词条，用户编辑后的内容原样保留。
/// 开转历史单独存 StorageDirectory\history.json，模式开关存 settings.json，
/// 都不改动 entries.json 的格式与语义。
/// </summary>
internal sealed class MealStore
{
    public const int MaxEntries = 16;
    public const int MaxEntryLength = 12;
    public const int MaxHistory = 200;

    private readonly string _path;
    private readonly string _historyPath;
    private readonly string _settingsPath;

    public MealStore(string directory)
    {
        _path = Path.Combine(directory, "entries.json");
        _historyPath = Path.Combine(directory, "history.json");
        _settingsPath = Path.Combine(directory, "settings.json");
    }

    public List<string> Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new List<string>();
            }

            var json = File.ReadAllText(_path);
            var items = JsonSerializer.Deserialize<string[]>(json);
            if (items is null || items.Length == 0)
            {
                return new List<string>();
            }

            return Sanitize(items);
        }
        catch (Exception)
        {
            return new List<string>();
        }
    }

    public void Save(IEnumerable<string> entries)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(entries.ToArray(), new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            File.WriteAllText(_path, json);
        }
        catch (Exception)
        {
            // 存不下来不影响本次使用，静默忽略。
        }
    }

    /// <summary>读取历史（文件缺失、损坏、单条非法都跳过，最多 MaxHistory 条）。</summary>
    public List<MealRecord> LoadHistory()
    {
        var result = new List<MealRecord>();
        try
        {
            if (!File.Exists(_historyPath))
            {
                return result;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(_historyPath));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (result.Count >= MaxHistory)
                {
                    break;
                }

                if (element.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!element.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var name = (nameElement.GetString() ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                if (name.Length > MaxEntryLength)
                {
                    name = name[..MaxEntryLength];
                }

                if (!element.TryGetProperty("at", out var atElement) || atElement.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                if (!DateTime.TryParse(atElement.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                {
                    continue;
                }

                result.Add(new MealRecord(name, at));
            }
        }
        catch (Exception)
        {
            // 读不出来就当没有历史，不影响开转。
        }

        return result;
    }

    public void SaveHistory(IEnumerable<MealRecord> records)
    {
        try
        {
            var directory = Path.GetDirectoryName(_historyPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var payload = records.Take(MaxHistory).Select(record => new HistoryRecord
            {
                Name = record.Name,
                At = record.At.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)
            }).ToArray();
            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            File.WriteAllText(_historyPath, json);
        }
        catch (Exception)
        {
            // 存不下来不影响本次使用，静默忽略。
        }
    }

    /// <summary>读取模式开关（连续抽取 = true）；文件缺失或损坏都按默认「每次重摇」。</summary>
    public bool LoadContinuous()
    {
        try
        {
            if (!File.Exists(_settingsPath))
            {
                return false;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(_settingsPath));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            return document.RootElement.TryGetProperty("continuous", out var element) && element.ValueKind == JsonValueKind.True;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void SaveContinuous(bool continuous)
    {
        try
        {
            var directory = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(new SettingsRecord { Continuous = continuous }, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            File.WriteAllText(_settingsPath, json);
        }
        catch (Exception)
        {
            // 存不下来不影响本次使用，静默忽略。
        }
    }

    public static List<string> Sanitize(IEnumerable<string> items)
    {
        var result = new List<string>();
        foreach (var raw in items)
        {
            var text = (raw ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (text.Length > MaxEntryLength)
            {
                text = text[..MaxEntryLength];
            }

            if (result.Any(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.Add(text);
            if (result.Count >= MaxEntries)
            {
                break;
            }
        }

        return result;
    }

    private sealed class HistoryRecord
    {
        public string Name { get; set; } = string.Empty;

        public string At { get; set; } = string.Empty;
    }

    private sealed class SettingsRecord
    {
        public bool Continuous { get; set; }
    }
}
