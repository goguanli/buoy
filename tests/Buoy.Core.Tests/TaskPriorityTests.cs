using System;
using System.IO;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.Core.Tests;

public sealed class TaskPriorityTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-priority-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void CombinedFlags_ProduceJointLabelAndKeepLegacyKeys()
    {
        var combined = TaskPriority.Urgent | TaskPriority.High;

        Assert.Equal("紧急 · 重要", TaskPriorityInfo.Label(combined));
        Assert.Equal("urgent+high", TaskPriorityInfo.Key(combined));
        Assert.Equal(combined, TaskPriorityInfo.Parse("urgent+high"));
        Assert.Equal(combined, TaskPriorityInfo.Parse("high+urgent"));
        Assert.Equal("紧急", TaskPriorityInfo.Label(TaskPriority.Urgent));
        Assert.Equal("重要", TaskPriorityInfo.Label(TaskPriority.High));
        Assert.Equal("普通", TaskPriorityInfo.Label(TaskPriority.Normal));
        Assert.Equal("urgent", TaskPriorityInfo.Key(TaskPriority.Urgent));
        Assert.Equal("high", TaskPriorityInfo.Key(TaskPriority.High));
        Assert.Equal("normal", TaskPriorityInfo.Key(TaskPriority.Normal));
    }

    [Fact]
    public void Matches_UsesFlagMembership_WhileNormalOnlyMatchesUnflagged()
    {
        var combined = TaskPriority.Urgent | TaskPriority.High;

        Assert.True(TaskPriorityInfo.Matches(combined, TaskPriority.Urgent));
        Assert.True(TaskPriorityInfo.Matches(combined, TaskPriority.High));
        Assert.False(TaskPriorityInfo.Matches(combined, TaskPriority.Normal));
        Assert.True(TaskPriorityInfo.Matches(TaskPriority.Normal, TaskPriority.Normal));
        Assert.False(TaskPriorityInfo.Matches(TaskPriority.High, TaskPriority.Urgent));
        Assert.False(TaskPriorityInfo.Matches(TaskPriority.Urgent, TaskPriority.High));
    }

    [Fact]
    public void Repository_RoundTripsCombinedPriority()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var combined = TaskPriority.Urgent | TaskPriority.High;

        var created = repository.AddTask("双选任务", board.Lanes[0].Id, board.Stages[0].Id, combined);
        var task = repository.LoadBoard().Tasks.Single();

        Assert.Equal(created.Id, task.Id);
        Assert.Equal(combined, task.Priority);
        Assert.True(TaskPriorityInfo.HasUrgent(task.Priority));
        Assert.True(TaskPriorityInfo.HasHigh(task.Priority));
    }

    public void Dispose()
    {
        foreach (var path in new[] { _databasePath, _databasePath + "-wal", _databasePath + "-shm" })
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
        }
    }
}
