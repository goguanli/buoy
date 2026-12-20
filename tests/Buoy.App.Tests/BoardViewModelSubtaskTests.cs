using System;
using System.IO;
using System.Linq;
using System.Threading;
using Buoy.App.ViewModels;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.Tests;

public sealed class BoardViewModelSubtaskTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-vm-subtask-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void SubtaskActions_UpdateCardAndProgressImmediately()
    {
        var result = RunSta(() =>
        {
            var (viewModel, taskId) = CreateBoardWithTask();
            var first = viewModel.AddSubtask(taskId, "甲");
            var afterFirst = (
                Card: Snapshot(first),
                Visible: VisibleCards(viewModel).Select(Snapshot).ToArray());

            var second = viewModel.AddSubtask(taskId, "乙");
            var secondId = second!.Subtasks[1].Id;
            var afterSecond = Snapshot(second);

            var checkedCard = viewModel.SetSubtaskDone(taskId, secondId, true);
            var afterCheck = Snapshot(checkedCard);
            var visibleAfterCheck = VisibleCards(viewModel).Select(Snapshot).ToArray();

            var uncheckedCard = viewModel.SetSubtaskDone(taskId, secondId, false);
            var afterUncheck = Snapshot(uncheckedCard);

            var renamedCard = viewModel.RenameSubtask(taskId, first!.Subtasks[0].Id, "甲改名");
            var renamedTitle = renamedCard!.Subtasks[0].Title;

            var afterDeleteFirst = Snapshot(viewModel.DeleteSubtask(taskId, first.Subtasks[0].Id));
            var afterDeleteLast = Snapshot(viewModel.DeleteSubtask(taskId, secondId));

            return (afterFirst, afterSecond, afterCheck, visibleAfterCheck, afterUncheck, renamedTitle, afterDeleteFirst, afterDeleteLast);
        });

        Assert.Equal(1, result.afterFirst.Card.Total);
        Assert.Equal(0, result.afterFirst.Card.Done);
        Assert.Equal(0, result.afterFirst.Card.Progress);
        Assert.Equal("0/1", result.afterFirst.Card.Badge);
        Assert.True(result.afterFirst.Card.HasSubtasks);
        Assert.False(result.afterFirst.Card.CanScrub);
        var visibleFirst = Assert.Single(result.afterFirst.Visible);
        Assert.Equal(result.afterFirst.Card, visibleFirst);

        Assert.Equal(2, result.afterSecond.Total);
        Assert.Equal("0/2", result.afterSecond.Badge);
        Assert.Equal(0, result.afterSecond.Progress);

        Assert.Equal(1, result.afterCheck.Done);
        Assert.Equal(50, result.afterCheck.Progress);
        Assert.Equal("1/2", result.afterCheck.Badge);
        Assert.False(result.afterCheck.CanScrub);
        Assert.Equal(result.afterCheck, Assert.Single(result.visibleAfterCheck));

        Assert.Equal(0, result.afterUncheck.Done);
        Assert.Equal(0, result.afterUncheck.Progress);
        Assert.Equal("0/2", result.afterUncheck.Badge);

        Assert.Equal("甲改名", result.renamedTitle);

        Assert.Equal(1, result.afterDeleteFirst.Total);
        Assert.Equal("0/1", result.afterDeleteFirst.Badge);
        Assert.Equal(0, result.afterDeleteFirst.Progress);

        Assert.Equal(0, result.afterDeleteLast.Total);
        Assert.False(result.afterDeleteLast.HasSubtasks);
        Assert.Equal(0, result.afterDeleteLast.Progress);
        Assert.Equal("0/0", result.afterDeleteLast.Badge);
        Assert.True(result.afterDeleteLast.CanScrub);
    }

    [Fact]
    public void BoardSearch_MatchesSubtaskTitle()
    {
        var result = RunSta(() =>
        {
            var (viewModel, goalId, _, otherId) = CreateBoardWithTwoTasks();
            viewModel.AddSubtask(goalId, "整理下周计划与风险");
            viewModel.Reload();

            viewModel.BoardSearch = "整理下周";
            var bySubtask = VisibleTitles(viewModel);

            viewModel.BoardSearch = "写周报 风险";
            var byMixedTerms = VisibleTitles(viewModel);

            viewModel.BoardSearch = "没有这个词";
            var byMiss = VisibleTitles(viewModel);

            viewModel.BoardSearch = "";
            var all = VisibleTitles(viewModel);
            return (bySubtask, byMixedTerms, byMiss, all, goalId, otherId);
        });

        Assert.Equal(["写周报"], result.bySubtask);
        Assert.Equal(["写周报"], result.byMixedTerms);
        Assert.Empty(result.byMiss);
        Assert.Equal(2, result.all.Length);
        Assert.Contains("买咖啡", result.all);
        Assert.NotEqual(result.goalId, result.otherId);
    }

    [Fact]
    public void ArchiveSearch_MatchesSubtaskTitle()
    {
        var result = RunSta(() =>
        {
            var (viewModel, taskId) = CreateBoardWithTask();
            viewModel.AddSubtask(taskId, "发给组长确认");
            viewModel.CompleteTask(taskId);
            var archived = viewModel.ArchiveTask(taskId);

            viewModel.ArchiveSearch = "组长确认";
            var hit = (
                Titles: viewModel.ArchivedTasks.Select(item => item.Title).ToArray(),
                SearchText: viewModel.ArchivedTasks.SingleOrDefault()?.SearchText ?? "");

            viewModel.ArchiveSearch = "没有这个词";
            var miss = (
                Count: viewModel.ArchivedTasks.Count,
                ArchivedCount: viewModel.ArchivedCount,
                Summary: viewModel.ArchiveSummaryText);

            return (archived, hit, miss);
        });

        Assert.True(result.archived);
        Assert.Equal(["写周报"], result.hit.Titles);
        Assert.Contains("发给组长确认", result.hit.SearchText);
        Assert.Equal(0, result.miss.Count);
        Assert.Equal(1, result.miss.ArchivedCount);
        Assert.Equal("筛出 0 / 1 项", result.miss.Summary);
    }

    [Fact]
    public void CompleteTask_AutoChecksSubtasksAndCardReflects()
    {
        var result = RunSta(() =>
        {
            var (viewModel, taskId, doingId, _) = CreateBoardWithTwoTasks();
            viewModel.AddSubtask(taskId, "甲");
            var card = viewModel.AddSubtask(taskId, "乙")!;
            var firstId = card.Subtasks[0].Id;
            viewModel.SetSubtaskDone(taskId, firstId, true);
            var beforeComplete = Snapshot(viewModel.FindTask(taskId));

            viewModel.CompleteTask(taskId);
            var completed = Snapshot(viewModel.FindTask(taskId));
            var completedVisible = VisibleCards(viewModel).Single(item => item.Id == taskId);

            var cardInDone = viewModel.FindTask(taskId)!;
            var doingCell = viewModel.Lanes[0].Cells.Single(cell => cell.StageId == doingId);
            viewModel.MoveTask(cardInDone, doingCell);
            var reopened = Snapshot(viewModel.FindTask(taskId));
            var afterUncheck = Snapshot(viewModel.SetSubtaskDone(taskId, firstId, false));

            return (beforeComplete, completed, CompletedVisible: completedVisible.IsDone, reopened, afterUncheck);
        });

        Assert.Equal(1, result.beforeComplete.Done);
        Assert.Equal(50, result.beforeComplete.Progress);
        Assert.False(result.beforeComplete.CanScrub);

        Assert.Equal(2, result.completed.Done);
        Assert.Equal(100, result.completed.Progress);
        Assert.Equal("2/2", result.completed.Badge);
        Assert.True(result.completed.IsDone);
        Assert.True(result.completed.AllDone);
        Assert.False(result.completed.CanScrub);
        Assert.True(result.CompletedVisible);

        Assert.False(result.reopened.IsDone);
        Assert.Equal(100, result.reopened.Progress);
        Assert.Equal(2, result.reopened.Done);

        Assert.Equal(1, result.afterUncheck.Done);
        Assert.Equal(50, result.afterUncheck.Progress);
        Assert.False(result.afterUncheck.IsDone);
    }

    private (BoardViewModel ViewModel, string TaskId) CreateBoardWithTask()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var task = repository.AddTask(new TaskEdit(
            "写周报", 40, null, TaskPriority.Normal,
            board.Lanes[0].Id, doing.Id, null, null, null, [], null));

        var viewModel = new BoardViewModel(
            repository,
            new ItemRepository(database),
            new SettingsRepository(database));
        viewModel.Reload();
        return (viewModel, task.Id);
    }

    private (BoardViewModel ViewModel, string GoalId, long DoingId, string OtherId) CreateBoardWithTwoTasks()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var goal = repository.AddTask(new TaskEdit(
            "写周报", 40, null, TaskPriority.Normal,
            board.Lanes[0].Id, doing.Id, null, null, null, [], null));
        var other = repository.AddTask("买咖啡", board.Lanes[0].Id, doing.Id);

        var viewModel = new BoardViewModel(
            repository,
            new ItemRepository(database),
            new SettingsRepository(database));
        viewModel.Reload();
        return (viewModel, goal.Id, doing.Id, other.Id);
    }

    private static CardSnapshot Snapshot(TaskCardViewModel? card)
    {
        var value = card ?? throw new InvalidOperationException("card missing");
        return new CardSnapshot(
            value.Id,
            value.Progress,
            value.HasSubtasks,
            value.SubtaskTotal,
            value.SubtaskDoneCount,
            value.SubtaskBadge,
            value.AllSubtasksDone,
            value.CanScrub,
            value.IsDone);
    }

    private static TaskCardViewModel[] VisibleCards(BoardViewModel viewModel) =>
        viewModel.Lanes
            .SelectMany(row => row.Cells)
            .SelectMany(cell => cell.Tasks)
            .OrderBy(task => task.Title, StringComparer.Ordinal)
            .ToArray();

    private static string[] VisibleTitles(BoardViewModel viewModel) =>
        VisibleCards(viewModel).Select(task => task.Title).ToArray();

    private sealed record CardSnapshot(
        string Id,
        double Progress,
        bool HasSubtasks,
        int Total,
        int Done,
        string Badge,
        bool AllDone,
        bool CanScrub,
        bool IsDone);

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
