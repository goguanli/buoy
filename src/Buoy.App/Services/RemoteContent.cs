using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Buoy.App.Services;

public sealed class RemoteContentException : Exception
{
    public RemoteContentException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>可由仓库 update/content.json 远程替换的展示文案；字段缺失时回退内置默认值。</summary>
public sealed record RemoteContent(
    IReadOnlyList<string> Ticker,
    string AboutName,
    string AboutTagline,
    string AboutDescription,
    string AboutExtra,
    string FeedbackLabel,
    string FeedbackEmail)
{
    public const int MaxTickerItems = 20;
    public const int MaxTickerLength = 160;

    /// <summary>右上角「?」操作提示的内置文案，与底部滚动条内容相互独立。</summary>
    public static IReadOnlyList<string> HelpTips { get; } =
    [
        "在泳道底部点「＋ 添加任务」，填写主题即可创建任务",
        "点击任务卡片打开详情，可添加子任务、附件、负责人和截止时间",
        "拖动任务卡片可切换泳道；拖到桌面空白处，可生成桌面便签",
        "悬停任务卡片点 ✓ 可快速完成；已完成的任务可悬停归档",
        "自己添加的泳道可双击表头改名，也可左右拖动表头调整顺序",
        "自己添加的泳道点色点可换颜色，点「⋯」可设置进入需填原因或删除",
        "点右上角「＋ 添加泳道」新建泳道（最多 8 条）；拖表头到边缘小浮标可固定成胶囊",
        "按 Alt + Space 随时呼出主界面；截图插件默认单击鼠标滚轮，框选后点 ✓ 复制到剪贴板",
        "筛选栏可按优先级、负责人、泳道和到期时间筛选，搜索支持多个关键词",
        "点侧栏「今日总进度」进入统计，可按月查看完成日历与任务汇总",
        "任务、进度与记录都保存在本机，离线也能正常使用"
    ];

    public static RemoteContent Default { get; } = new(
        [
            "努力不一定成功，但不努力一定很舒服。",
            "别灰心，人生就是这样——起起落落落落落落。",
            "比你优秀的人还在努力，那你努力还有什么用？",
            "万事开头难，中间难，结尾也难。",
            "有时候不逼自己一把，你都不知道有多绝望",
            "莫欺少年穷，中年穷，老年穷，死者为大",
            "为什么超人要穿紧身衣？因为救人要紧。",
            "医生让我多运动，我每天运动手指，刷手机刷到抽筋。",
            "面试时HR说缺个能扛事的，我说我能扛饿"
        ],
        "小浮标",
        "本地优先 · 轻量易用",
        "任务、进度与流程记录全部保存在本机。",
        "",
        "Bug 反馈",
        "458225467@qq.com");

    public static RemoteContent Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new RemoteContentException("内容配置格式不正确。", error);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new RemoteContentException("内容配置格式不正确。");
            }

            var ticker = ReadTicker(root);
            var about = TryGet(root, "about", out var aboutElement) && aboutElement.ValueKind == JsonValueKind.Object
                ? aboutElement
                : default;

            return new RemoteContent(
                ticker,
                ReadText(about, "name", Default.AboutName, 40),
                ReadText(about, "tagline", Default.AboutTagline, 80),
                ReadText(about, "description", Default.AboutDescription, 200),
                ReadText(about, "extra", Default.AboutExtra, 200),
                ReadText(about, "feedbackLabel", Default.FeedbackLabel, 30),
                ReadEmail(about));
        }
    }

    private static IReadOnlyList<string> ReadTicker(JsonElement root)
    {
        if (!TryGet(root, "ticker", out var element) || element.ValueKind != JsonValueKind.Array)
        {
            return Default.Ticker;
        }

        var lines = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (lines.Count >= MaxTickerItems)
            {
                break;
            }

            if (item.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var text = item.GetString()?.Trim() ?? "";
            if (text.Length == 0)
            {
                continue;
            }

            lines.Add(text.Length > MaxTickerLength ? text[..MaxTickerLength] : text);
        }

        return lines.Count > 0 ? lines : Default.Ticker;
    }

    private static string ReadText(JsonElement about, string name, string fallback, int maxLength)
    {
        if (about.ValueKind != JsonValueKind.Object
            || !TryGet(about, name, out var element)
            || element.ValueKind != JsonValueKind.String)
        {
            return fallback;
        }

        var text = element.GetString()?.Trim() ?? "";
        if (text.Length == 0)
        {
            return fallback;
        }

        return text.Length > maxLength ? text[..maxLength] : text;
    }

    private static string ReadEmail(JsonElement about)
    {
        if (about.ValueKind != JsonValueKind.Object
            || !TryGet(about, "feedbackEmail", out var element)
            || element.ValueKind != JsonValueKind.String)
        {
            return Default.FeedbackEmail;
        }

        var email = element.GetString()?.Trim() ?? "";
        if (email.Length == 0)
        {
            return "";
        }

        if (email.Length > 120 || email.Contains(' ') || email.IndexOf('@') < 0)
        {
            return Default.FeedbackEmail;
        }

        return email;
    }

    private static bool TryGet(JsonElement parent, string name, out JsonElement value)
    {
        if (parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }
}
