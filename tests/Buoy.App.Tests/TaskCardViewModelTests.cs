using System;
using System.Threading;
using Buoy.App.ViewModels;
using Buoy.Core;

namespace Buoy.App.Tests;

public class TaskCardViewModelTests
{
    [Theory]
    [InlineData(0, true, false, false)]
    [InlineData(0, false, false, true)]
    [InlineData(0, false, true, false)]
    [InlineData(40, true, false, true)]
    [InlineData(100, false, true, true)]
    public void Progress_bar_shows_after_leaving_start_stage(
        double progress,
        bool startStage,
        bool doneStage,
        bool expected)
    {
        var card = RunSta(() => new TaskCardViewModel(
            new TaskItem
            {
                Id = "task-1",
                Title = "测试任务",
                Progress = progress,
                CreatedAt = DateTimeOffset.Now,
                UpdatedAt = DateTimeOffset.Now
            },
            "默认分组",
            startStage ? "待办" : doneStage ? "已完成" : "进行中",
            doneStage,
            "#4C8DFF",
            startStage));

        Assert.Equal(expected, card.ShowProgress);
    }

    [Fact]
    public void Subtask_card_shows_badge_locks_scrub_and_reports_counts()
    {
        var card = RunSta(() => new TaskCardViewModel(
            new TaskItem
            {
                Id = "task-1",
                Title = "测试任务",
                Progress = 40,
                CreatedAt = DateTimeOffset.Now,
                UpdatedAt = DateTimeOffset.Now,
                Subtasks =
                [
                    Subtask("sub-1", true, 1),
                    Subtask("sub-2", true, 2),
                    Subtask("sub-3", false, 3),
                    Subtask("sub-4", false, 4),
                    Subtask("sub-5", false, 5)
                ]
            },
            "默认分组",
            "待办",
            false,
            "#4C8DFF",
            stageIsStart: true));

        Assert.True(card.HasSubtasks);
        Assert.Equal(5, card.SubtaskTotal);
        Assert.Equal(2, card.SubtaskDoneCount);
        Assert.Equal("2/5", card.SubtaskBadge);
        Assert.Equal("2 / 5", card.SubtaskSummary);
        Assert.False(card.AllSubtasksDone);
        Assert.False(card.CanScrub);
        Assert.True(card.ShowProgress);
        Assert.Contains("2 / 5", card.ProgressTooltip);
        Assert.Contains("自动计算", card.ProgressTooltip);
    }

    [Fact]
    public void Subtask_card_marks_all_done_without_changing_manual_mode()
    {
        var card = RunSta(() => new TaskCardViewModel(
            new TaskItem
            {
                Id = "task-1",
                Title = "测试任务",
                Progress = 100,
                CreatedAt = DateTimeOffset.Now,
                UpdatedAt = DateTimeOffset.Now,
                Subtasks =
                [
                    Subtask("sub-1", true, 1),
                    Subtask("sub-2", true, 2)
                ]
            },
            "默认分组",
            "进行中",
            false));

        Assert.True(card.AllSubtasksDone);
        Assert.Equal("2/2", card.SubtaskBadge);
        Assert.Equal("2 / 2", card.SubtaskSummary);
        Assert.False(card.CanScrub);
        Assert.True(card.ShowProgress);
    }

    [Fact]
    public void Task_without_subtasks_keeps_manual_scrub_and_tooltip()
    {
        var card = RunSta(() => new TaskCardViewModel(
            new TaskItem
            {
                Id = "task-1",
                Title = "测试任务",
                Progress = 0,
                CreatedAt = DateTimeOffset.Now,
                UpdatedAt = DateTimeOffset.Now
            },
            "默认分组",
            "进行中",
            false));

        Assert.False(card.HasSubtasks);
        Assert.Equal("0/0", card.SubtaskBadge);
        Assert.False(card.AllSubtasksDone);
        Assert.True(card.CanScrub);
        Assert.Equal("拖动或点击调整进度", card.ProgressTooltip);
    }

    private static SubtaskItem Subtask(string id, bool isDone, int sortOrder) => new()
    {
        Id = id,
        TaskId = "task-1",
        Title = $"步骤{sortOrder}",
        IsDone = isDone,
        DoneAt = isDone ? DateTimeOffset.Now : null,
        SortOrder = sortOrder,
        CreatedAt = DateTimeOffset.Now,
        UpdatedAt = DateTimeOffset.Now
    };

    private static T RunSta<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            throw new InvalidOperationException("STA test body failed", error);
        }

        return result;
    }
}
