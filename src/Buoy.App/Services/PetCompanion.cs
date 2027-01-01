using System;
using System.Collections.Generic;
using System.Linq;

namespace Buoy.App.Services;

/// <summary>桌宠的情绪，由任务数据算出，优先级从高到低取第一个满足的。</summary>
public enum PetState
{
    /// <summary>清闲：有未完成，但没有进行中、逾期、紧急。</summary>
    Calm,

    /// <summary>空闲：没有未完成。</summary>
    Empty,

    /// <summary>干活：进行中 ≥ 1。</summary>
    Working,

    /// <summary>告急：逾期 > 0 或紧急 > 0。</summary>
    Alert,
}

/// <summary>胶囊里「盯住」小方块要显示的内容。</summary>
public sealed record PetFocusInfo(string Id, string Title, double Progress, string? CardColor)
{
    public string ProgressText => $"{Progress:0.#}%";
}

/// <summary>一条等着桌宠主动说出口的提醒。</summary>
public sealed record PetAlertLine(string TaskId, string Text);

/// <summary>桌宠的随机段子库与抽取规则：静态文案，不联网。</summary>
public static class PetQuips
{
    public static readonly string[] Any =
    [
        "别看了，任务不会自己完成。", "我帮你盯着，去喝口水吧。", "刚才有个浪晃了我一下，任务都在。",
        "今天的第一个小目标：把一件事做完。", "累了就歇会儿，我不走。", "我漂在这儿半天了，你倒是一动不动。",
        "进度条和你，总得有一个动吧？", "有事说一声，我随叫随到。", "把大任务切成小块，一口一个。",
        "别忘了保存，我见过太多悲剧。", "水很凉，任务很烫，先做哪个？", "我在下面泡着，你在上面熬着，都不容易。"
    ];

    public static readonly string[] Morning = ["早上好，今天的浪挺平静的。", "趁脑子清醒，先把硬骨头啃了。", "早饭吃了吗？没吃的话先去吃。"];

    public static readonly string[] Noon = ["午饭后犯困是正常的，眯十分钟也行。", "下午的活儿，下午再说。"];

    public static readonly string[] Afternoon = ["下午三点，起来伸个懒腰。", "眼睛离屏幕远一点，我不骗你。", "我喝海水，你随意，下午茶时间到。"];

    public static readonly string[] Evening = ["还没下班？我陪着你。", "再干一件就收工，说好了。", "晚上的效率不算效率，算加班。"];

    public static readonly string[] Night = ["这么晚还不睡，明天我会装作没看见。", "灯我给你留着，去睡吧。"];

    /// <summary>没有未完成任务时才加入的一组。</summary>
    public static readonly string[] Empty = ["都清空了，今天可以躺平了。", "没任务的感觉，像平静的海。"];

    /// <summary>被摸头时说的话。</summary>
    public static readonly string[] PetLines = ["嘿嘿。", "好舒服。", "再摸一会儿。", "被摸得晕乎乎的。"];

    /// <summary>时段名：5 点前算深夜。</summary>
    public static string SlotName(DateTime now)
    {
        var minutes = now.Hour * 60 + now.Minute;
        if (minutes >= 23 * 60 || minutes < 5 * 60)
        {
            return "night";
        }

        if (minutes < 11 * 60 + 30)
        {
            return "morning";
        }

        if (minutes < 14 * 60)
        {
            return "noon";
        }

        return minutes < 18 * 60 ? "afternoon" : "evening";
    }

    public static string SlotLabel(DateTime now) => SlotName(now) switch
    {
        "morning" => "上午",
        "noon" => "午后",
        "afternoon" => "下午",
        "evening" => "晚上",
        _ => "深夜"
    };

    /// <summary>从「随时」和当前时段两组里抽；没有未完成时再加空闲组。</summary>
    public static IReadOnlyList<string> Pool(DateTime now, bool isEmpty)
    {
        var slot = SlotName(now) switch
        {
            "morning" => Morning,
            "noon" => Noon,
            "afternoon" => Afternoon,
            "evening" => Evening,
            _ => Night
        };
        IEnumerable<string> pool = Any.Concat(slot);
        return isEmpty ? pool.Concat(Empty).ToArray() : pool.ToArray();
    }
}

/// <summary>
/// 洗牌袋：把整个池子洗成一袋依次取，抽完才重装，一袋里不重复。
/// 池子换了（过了时段、状态变了）就按新池子补齐，已经说过的仍然不说。
/// </summary>
public sealed class QuipBag
{
    private readonly Random _rng;
    private readonly List<string> _remaining = [];
    private readonly HashSet<string> _drawn = [];
    private string[] _pool = [];
    private string? _last;

    public QuipBag(Random? rng = null)
    {
        _rng = rng ?? new Random();
    }

    public string Next(IReadOnlyList<string> pool)
    {
        if (pool.Count == 0)
        {
            return "";
        }

        if (!pool.SequenceEqual(_pool))
        {
            // 新池子：没说过的新句子补进来，已经离开池子的去掉
            foreach (var text in pool)
            {
                if (!_pool.Contains(text) && !_drawn.Contains(text))
                {
                    _remaining.Add(text);
                }
            }

            _remaining.RemoveAll(text => !pool.Contains(text));
            _pool = pool.ToArray();
        }

        if (_remaining.Count == 0)
        {
            _remaining.AddRange(pool);
            _drawn.Clear();
            for (var i = _remaining.Count - 1; i > 0; i--)
            {
                var j = _rng.Next(i + 1);
                (_remaining[i], _remaining[j]) = (_remaining[j], _remaining[i]);
            }

            // 新的一袋开头不接上一条，连着听不会「刚说完又说」
            if (_remaining.Count > 1 && _remaining[0] == _last)
            {
                (_remaining[0], _remaining[1]) = (_remaining[1], _remaining[0]);
            }
        }

        var picked = _remaining[0];
        _remaining.RemoveAt(0);
        _drawn.Add(picked);
        _last = picked;
        return picked;
    }
}

/// <summary>
/// 记下哪些逾期、紧急任务已经主动说过一次。
/// 任务不再逾期、紧急后忘掉，下次再出现才算新原因。
/// </summary>
public sealed class PetAlertMemory
{
    private readonly HashSet<string> _said = [];

    /// <summary>返回这次新出现、还没说过的任务，并记住它们。</summary>
    public IReadOnlyList<string> Take(IReadOnlyList<string> alertIds)
    {
        List<string>? fresh = null;
        foreach (var id in alertIds)
        {
            if (_said.Add(id))
            {
                (fresh ??= []).Add(id);
            }
        }

        _said.IntersectWith(alertIds);
        return fresh ?? (IReadOnlyList<string>)[];
    }

    /// <summary>启动时先认一遍现有的，不把老任务当成「刚出现」。</summary>
    public void Remember(IReadOnlyList<string> alertIds) => Take(alertIds);
}
