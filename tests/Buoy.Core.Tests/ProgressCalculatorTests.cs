using Buoy.Core;

namespace Buoy.Core.Tests;

public sealed class ProgressCalculatorTests
{
    [Fact]
    public void Overall_EmptyBoard_IsZero()
    {
        Assert.Equal(0, ProgressCalculator.Overall([]));
    }

    [Fact]
    public void Overall_AveragesTaskProgress()
    {
        var tasks = new[]
        {
            new TaskItem { Id = "a", Title = "A", Progress = 100 },
            new TaskItem { Id = "b", Title = "B", Progress = 0 },
            new TaskItem { Id = "c", Title = "C", Progress = 50 }
        };

        Assert.Equal(50, ProgressCalculator.Overall(tasks));
    }

    [Fact]
    public void Overall_CompletedTask_CountsAsFullProgress()
    {
        var tasks = new[]
        {
            new TaskItem { Id = "a", Title = "A", Progress = 40, CompletedAt = DateTimeOffset.UtcNow }
        };

        Assert.Equal(100, ProgressCalculator.Overall(tasks));
    }

    [Fact]
    public void Summarize_CountsTaskInDoneStageAsCompleted()
    {
        var stages = new[]
        {
            new Stage { Id = 1, Name = "待办" },
            new Stage { Id = 2, Name = "已完成", IsDone = true }
        };
        var tasks = new[]
        {
            new TaskItem { Id = "a", Title = "A", StageId = 2, Progress = 30 },
            new TaskItem { Id = "b", Title = "B", StageId = 1, Progress = 50 }
        };

        var summary = ProgressCalculator.Summarize(tasks, stages);

        Assert.Equal(2, summary.Total);
        Assert.Equal(1, summary.Completed);
        Assert.Equal(1, summary.InProgress);
        Assert.Equal(75, summary.OverallProgress);
    }
}