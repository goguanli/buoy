using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Tests;

public class TaskLogViewModelTests
{
    private static readonly string[] StageOrder = ["待办", "进行中", "待验收", "阻塞", "已完成"];

    private static TaskLog Log(string text, string kind = TaskLogKind.Stage) =>
        new()
        {
            Id = Guid.NewGuid().ToString("N"),
            TaskId = "task-1",
            OccurredAt = DateTimeOffset.Now,
            Kind = kind,
            Text = text
        };

    private static TaskLog LogWithDetail(string text, string detail, string kind = TaskLogKind.Note) =>
        new()
        {
            Id = Guid.NewGuid().ToString("N"),
            TaskId = "task-1",
            OccurredAt = DateTimeOffset.Now,
            Kind = kind,
            Text = text,
            Detail = detail
        };

    [Fact]
    public void Forward_stage_change_parses_pills_and_arrow()
    {
        var vm = new TaskLogViewModel(Log("泳道：待办 → 进行中"), StageOrder);

        Assert.True(vm.IsStageChange);
        Assert.False(vm.IsBackward);
        Assert.Equal("待办", vm.FromText);
        Assert.Equal("进行中", vm.ToText);
        Assert.Equal("→", vm.Glyph);
    }

    [Fact]
    public void Backward_stage_change_flips_icon_and_tone()
    {
        var vm = new TaskLogViewModel(Log("泳道：进行中 → 待办"), StageOrder);

        Assert.True(vm.IsStageChange);
        Assert.True(vm.IsBackward);
        Assert.Equal("←", vm.Glyph);
    }

    [Fact]
    public void Done_log_keeps_pills_and_check_icon()
    {
        var vm = new TaskLogViewModel(Log("泳道：待验收 → 已完成", TaskLogKind.Done), StageOrder);

        Assert.True(vm.IsStageChange);
        Assert.Equal("待验收", vm.FromText);
        Assert.Equal("已完成", vm.ToText);
        Assert.Equal("✓", vm.Glyph);
    }

    [Fact]
    public void Note_log_keeps_original_text()
    {
        var vm = new TaskLogViewModel(Log("进度：78% → 36%", TaskLogKind.Note), StageOrder);

        Assert.False(vm.IsStageChange);
        Assert.Equal("进度：78% → 36%", vm.Text);
        Assert.Equal("✎", vm.Glyph);
    }

    [Fact]
    public void Unknown_stage_names_are_not_marked_backward()
    {
        var vm = new TaskLogViewModel(Log("泳道：自定义甲 → 自定义乙"), StageOrder);

        Assert.True(vm.IsStageChange);
        Assert.False(vm.IsBackward);
    }

    [Fact]
    public void Missing_stage_order_still_renders_pills()
    {
        var vm = new TaskLogViewModel(Log("泳道：待办 → 进行中"));

        Assert.True(vm.IsStageChange);
        Assert.False(vm.IsBackward);
        Assert.Equal("→", vm.Glyph);
    }

    [Fact]
    public void Progress_change_with_note_renders_as_change_row()
    {
        var vm = new TaskLogViewModel(
            LogWithDetail("进度：36% → 50%", "接口联调完成"));

        Assert.True(vm.IsStageChange);
        Assert.True(vm.IsProgressChange);
        Assert.Equal("进度", vm.ChangeLabel);
        Assert.Equal("36%", vm.FromText);
        Assert.Equal("50%", vm.ToText);
        Assert.Equal("↑", vm.Glyph);
        Assert.Equal("接口联调完成", vm.Detail);
    }

    [Fact]
    public void Decreased_progress_change_uses_down_glyph()
    {
        var vm = new TaskLogViewModel(
            LogWithDetail("进度：80% → 45%", "范围调整"));

        Assert.True(vm.IsProgressChange);
        Assert.Equal("↓", vm.Glyph);
    }

    [Fact]
    public void Progress_change_without_note_stays_plain_line()
    {
        var vm = new TaskLogViewModel(Log("进度：36% → 50%", TaskLogKind.Note));

        Assert.False(vm.IsStageChange);
        Assert.False(vm.IsProgressChange);
        Assert.Equal("进度：36% → 50%", vm.Text);
        Assert.Equal("✎", vm.Glyph);
    }
}
