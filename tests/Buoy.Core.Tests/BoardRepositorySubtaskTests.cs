using System;
using System.IO;
using System.Linq;
using Buoy.Core;
using Buoy.Data;
using Microsoft.Data.Sqlite;

namespace Buoy.Core.Tests;

public sealed class BoardRepositorySubtaskTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-subtask-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void AddSubtask_FirstReplacesManualProgress_AndAddsInOrder()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask(Edit("写周报", 40, board, doing.Id));
        Assert.Equal(40, task.Progress);

        var first = repository.AddSubtask(task.Id, "汇总本周完成的事项");
        var second = repository.AddSubtask(task.Id, "整理下周计划与风险");
        var third = repository.AddSubtask(task.Id, "发给组长确认");

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(third);
        Assert.False(first!.IsDone);
        Assert.Null(first.DoneAt);

        var loaded = repository.LoadTask(task.Id)!;
        Assert.Equal([1, 2, 3], loaded.Subtasks.Select(item => item.SortOrder));
        Assert.Equal(
            ["汇总本周完成的事项", "整理下周计划与风险", "发给组长确认"],
            loaded.Subtasks.Select(item => item.Title));
        Assert.Equal(0, loaded.Progress);

        Assert.True(repository.SetSubtaskDone(second!.Id, true));
        Assert.Equal(33, repository.LoadTask(task.Id)!.Progress);
        Assert.True(repository.SetSubtaskDone(third!.Id, true));
        Assert.Equal(67, repository.LoadTask(task.Id)!.Progress);

        var boardTask = repository.LoadBoard().Tasks.Single();
        Assert.Equal([false, true, true], boardTask.Subtasks.Select(item => item.IsDone));
        Assert.NotNull(boardTask.Subtasks[1].DoneAt);
        Assert.Null(boardTask.Subtasks[0].DoneAt);
    }

    [Fact]
    public void SubtaskProgress_RoundsHalfAwayFromZero()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask("写周报", board.Lanes[0].Id, doing.Id);
        var items = Enumerable.Range(1, 8)
            .Select(index => repository.AddSubtask(task.Id, $"步骤{index}")!)
            .ToList();

        var expected = new double[] { 13, 25, 38, 50, 63, 75, 88, 100 };
        for (var index = 0; index < items.Count; index++)
        {
            Assert.True(repository.SetSubtaskDone(items[index].Id, true));
            Assert.Equal(expected[index], repository.LoadTask(task.Id)!.Progress);
        }
    }

    [Fact]
    public void DeleteLastSubtask_KeepsProgressAndRestoresManualMode()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask(Edit("写周报", 40, board, doing.Id));
        var first = repository.AddSubtask(task.Id, "甲")!;
        var second = repository.AddSubtask(task.Id, "乙")!;
        repository.SetSubtaskDone(first.Id, true);
        Assert.Equal(50, repository.LoadTask(task.Id)!.Progress);

        Assert.True(repository.DeleteSubtask(second.Id));
        Assert.Equal(100, repository.LoadTask(task.Id)!.Progress);

        Assert.True(repository.DeleteSubtask(first.Id));
        var emptied = repository.LoadTask(task.Id)!;
        Assert.Empty(emptied.Subtasks);
        Assert.Equal(100, emptied.Progress);

        repository.UpdateProgress(task.Id, 55);
        Assert.Equal(55, repository.LoadTask(task.Id)!.Progress);

        Assert.NotNull(repository.AddSubtask(task.Id, "重新开始"));
        Assert.Equal(0, repository.LoadTask(task.Id)!.Progress);
    }

    [Fact]
    public void MoveTaskIntoDone_ChecksAllSubtasks_AndMovingBackKeepsThemDone()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var done = board.Stages.Single(stage => stage.IsDone);
        var task = repository.AddTask("写周报", board.Lanes[0].Id, doing.Id);
        var first = repository.AddSubtask(task.Id, "甲")!;
        var second = repository.AddSubtask(task.Id, "乙")!;
        repository.SetSubtaskDone(first.Id, true);
        var doneBefore = repository.LoadTask(task.Id)!.Subtasks.Single(item => item.Id == first.Id).DoneAt;

        repository.MoveTask(task.Id, board.Lanes[0].Id, done.Id);

        var completed = repository.LoadTask(task.Id)!;
        Assert.Equal(100, completed.Progress);
        Assert.NotNull(completed.CompletedAt);
        Assert.All(completed.Subtasks, item => Assert.True(item.IsDone));
        Assert.All(completed.Subtasks, item => Assert.NotNull(item.DoneAt));
        Assert.Equal(doneBefore, completed.Subtasks.Single(item => item.Id == first.Id).DoneAt);
        Assert.DoesNotContain(
            repository.LoadTaskLogs(task.Id),
            log => log.Text.Contains("子任务") || log.Text.Contains("进度："));

        repository.MoveTask(task.Id, board.Lanes[0].Id, doing.Id);
        var reopened = repository.LoadTask(task.Id)!;
        Assert.Equal(100, reopened.Progress);
        Assert.Null(reopened.CompletedAt);
        Assert.All(reopened.Subtasks, item => Assert.True(item.IsDone));

        Assert.True(repository.SetSubtaskDone(second.Id, false));
        var afterUncheck = repository.LoadTask(task.Id)!;
        Assert.Equal(50, afterUncheck.Progress);
        Assert.False(afterUncheck.Subtasks.Single(item => item.Id == second.Id).IsDone);
    }

    [Fact]
    public void UpdateTask_UsesDerivedSubtaskProgress_AndCompletionChecksAll()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var done = board.Stages.Single(stage => stage.IsDone);
        var task = repository.AddTask(Edit("写周报", 40, board, doing.Id));
        repository.AddSubtask(task.Id, "甲");
        repository.AddSubtask(task.Id, "乙");
        var logCount = repository.LoadTaskLogs(task.Id).Count;

        repository.UpdateTask(task.Id, Edit("写周报", 88, board, doing.Id));
        Assert.Equal(0, repository.LoadTask(task.Id)!.Progress);
        Assert.Equal(logCount, repository.LoadTaskLogs(task.Id).Count);

        repository.UpdateTask(task.Id, Edit("写周报", 30, board, done.Id));
        var completed = repository.LoadTask(task.Id)!;
        Assert.Equal(100, completed.Progress);
        Assert.NotNull(completed.CompletedAt);
        Assert.All(completed.Subtasks, item =>
        {
            Assert.True(item.IsDone);
            Assert.NotNull(item.DoneAt);
        });
        Assert.DoesNotContain(repository.LoadTaskLogs(task.Id), log => log.Text.Contains("子任务"));

        repository.UpdateTask(task.Id, Edit("写周报", 30, board, doing.Id));
        var reopened = repository.LoadTask(task.Id)!;
        Assert.Equal(100, reopened.Progress);
        Assert.Null(reopened.CompletedAt);
        Assert.All(reopened.Subtasks, item => Assert.True(item.IsDone));
    }

    [Fact]
    public void UpdateProgress_IsIgnoredWhileTaskHasSubtasks()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask(Edit("写周报", 40, board, doing.Id));
        var first = repository.AddSubtask(task.Id, "甲")!;
        var logCount = repository.LoadTaskLogs(task.Id).Count;

        repository.UpdateProgress(task.Id, 75, "手动改一下");
        Assert.Equal(0, repository.LoadTask(task.Id)!.Progress);
        Assert.Equal(logCount, repository.LoadTaskLogs(task.Id).Count);

        Assert.True(repository.DeleteSubtask(first.Id));
        Assert.Equal(0, repository.LoadTask(task.Id)!.Progress);
        repository.UpdateProgress(task.Id, 55, "现在可以手动");
        Assert.Equal(55, repository.LoadTask(task.Id)!.Progress);
        Assert.Contains(
            repository.LoadTaskLogs(task.Id),
            log => log.Text.Contains("进度：") && log.Detail == "现在可以手动");
    }

    [Fact]
    public void DoneTask_RejectsSubtaskChanges_UntilMovedBack()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var done = board.Stages.Single(stage => stage.IsDone);
        var task = repository.AddTask("写周报", board.Lanes[0].Id, doing.Id);
        var first = repository.AddSubtask(task.Id, "甲")!;
        repository.MoveTask(task.Id, board.Lanes[0].Id, done.Id);

        Assert.Null(repository.AddSubtask(task.Id, "不该加进去"));
        Assert.False(repository.RenameSubtask(first.Id, "改名"));
        Assert.False(repository.SetSubtaskDone(first.Id, false));
        Assert.False(repository.DeleteSubtask(first.Id));
        var locked = repository.LoadTask(task.Id)!;
        var only = Assert.Single(locked.Subtasks);
        Assert.Equal("甲", only.Title);
        Assert.True(only.IsDone);
        Assert.Equal(100, locked.Progress);

        repository.MoveTask(task.Id, board.Lanes[0].Id, doing.Id);
        Assert.True(repository.RenameSubtask(first.Id, "改名成功"));
        Assert.True(repository.SetSubtaskDone(first.Id, false));
        Assert.Equal(0, repository.LoadTask(task.Id)!.Progress);
        var added = repository.AddSubtask(task.Id, "移回后可加");
        Assert.NotNull(added);
        Assert.True(repository.DeleteSubtask(added!.Id));
    }

    [Fact]
    public void SubtaskTitles_AreNormalizedAndCapped()
    {
        var (_, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask("写周报", board.Lanes[0].Id, doing.Id);

        Assert.Null(repository.AddSubtask(task.Id, "   "));
        Assert.Null(repository.AddSubtask("missing-task", "无主任务"));

        var multiline = repository.AddSubtask(task.Id, "第一行\n第二行");
        Assert.NotNull(multiline);
        Assert.Equal("第一行 第二行", multiline!.Title);

        var capped = repository.AddSubtask(task.Id, new string('长', 100));
        Assert.NotNull(capped);
        Assert.Equal(new string('长', 80), capped!.Title);
        Assert.Equal(SubtaskItem.MaxTitleLength, capped.Title.Length);

        Assert.False(repository.RenameSubtask(capped.Id, "   "));
        Assert.False(repository.RenameSubtask(capped.Id, capped.Title));
        Assert.True(repository.RenameSubtask(capped.Id, "  改名  "));
        Assert.Equal("改名", repository.LoadTask(task.Id)!.Subtasks.Single(item => item.Id == capped.Id).Title);
    }

    [Fact]
    public void DeleteTask_RemovesItsSubtasks()
    {
        var (database, repository, board) = Create();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask("要删除的任务", board.Lanes[0].Id, doing.Id);
        repository.AddSubtask(task.Id, "甲");
        repository.AddSubtask(task.Id, "乙");
        var other = repository.AddTask("保留任务", board.Lanes[0].Id, doing.Id);
        repository.AddSubtask(other.Id, "保留子任务");

        repository.DeleteTask(task.Id);

        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM subtasks WHERE task_id = $task";
        command.Parameters.AddWithValue("$task", task.Id);
        Assert.Equal(0L, Convert.ToInt64(command.ExecuteScalar()));
        Assert.Single(repository.LoadTask(other.Id)!.Subtasks);
    }

    [Fact]
    public void Initialize_CreatesSubtasksTableAndIndexOnExistingDatabase()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask("旧任务", board.Lanes[0].Id, doing.Id);

        // 模拟升级前的数据库：没有 subtasks 表与索引
        using (var connection = database.OpenConnection())
        {
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE subtasks;";
            drop.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var upgraded = new BuoyDatabase(_databasePath);
        upgraded.Initialize();

        Assert.True(TableOrIndexExists(upgraded, "table", "subtasks"));
        Assert.True(TableOrIndexExists(upgraded, "index", "ix_subtasks_task"));
        var upgradedRepository = new BoardRepository(upgraded);
        var old = upgradedRepository.LoadTask(task.Id)!;
        Assert.Equal("旧任务", old.Title);
        Assert.Empty(old.Subtasks);

        Assert.NotNull(upgradedRepository.AddSubtask(task.Id, "升级后第一条"));
        Assert.Equal(0, upgradedRepository.LoadTask(task.Id)!.Progress);
    }

    private (BuoyDatabase Database, BoardRepository Repository, Board Board) Create()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        return (database, repository, repository.LoadBoard());
    }

    private static TaskEdit Edit(string title, double progress, Board board, long stageId) =>
        new(title, progress, null, TaskPriority.Normal, board.Lanes[0].Id, stageId, null, null, null, [], null);

    private static bool TableOrIndexExists(BuoyDatabase database, string type, string name)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = $type AND name = $name";
        command.Parameters.AddWithValue("$type", type);
        command.Parameters.AddWithValue("$name", name);
        return Convert.ToInt64(command.ExecuteScalar()) > 0;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            File.Delete(_databasePath + suffix);
        }
    }
}
