namespace Buoy.Core;

public static class TaskTags
{
    public const int MaxCount = 6;
    public const int MaxLength = 12;

    private static readonly char[] Separators = [',', '，', '、', ';', '；'];

    public static List<string> Normalize(IEnumerable<string>? tags)
    {
        var result = new List<string>();
        if (tags is null)
        {
            return result;
        }

        foreach (var raw in tags)
        {
            foreach (var part in (raw ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var text = part.Length > MaxLength ? part[..MaxLength] : part;
                if (text.Length == 0
                    || result.Any(existing => string.Equals(existing, text, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                result.Add(text);
                if (result.Count >= MaxCount)
                {
                    return result;
                }
            }
        }

        return result;
    }

    public static List<string> Split(string? raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}