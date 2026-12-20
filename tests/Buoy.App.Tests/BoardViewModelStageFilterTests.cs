using System;
using System.IO;
using System.Linq;
using System.Threading;
using Buoy.App.ViewModels;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.Tests;

public sealed class BoardViewModelStageFilterTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-vm-stage-filter-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void StageFilters_ListAllOpenAndStagesInBoardOrder()
    {
        var result = RunSta(() =>
        {
            var (viewModel, _, _, _) = CreateBoardWithTasks();
            return (
                Ids: viewModel.StageFilters.Select(item => item.Id).ToArray(),
                Names: viewModel.StageFilters.Select(item => item.Name).ToArray(),
                StageIds: viewModel.Stages.Select(stage => stage.Id.ToString()).ToArray());
        });

        Assert.Equal(["all", "open", .. result.StageIds], result.Ids);
        Assert.Equal(["全部泳道", "未完成", "待办", "进行中", "阻塞", "已完成"], result.Names);
    }

    [Fact]
    public void StageFilter_OpenExcludesDoneStage_AndStageIdShowsSingleStage()
    {
        var result = RunSta(() =>
        {
            var (viewModel, _, doingId, _) = CreateBoardWithTasks();

            viewModel.BoardStageFilter = "open";
            var open = (
                Count: VisibleCount(viewModel),
                viewModel.HasBoardFilter,
                viewModel.BoardFilterSummary);

            viewModel.BoardStageFilter = doingId.ToString();
            var stage = (
                Count: VisibleCount(viewModel),
                Titles: VisibleTitles(viewModel));

            viewModel.ClearBoardFilter();
            var cleared = (
                Count: VisibleCount(viewModel),
                viewModel.HasBoardFilter,
                viewModel.BoardFilterSummary,
                viewModel.BoardStageFilter);

            return (open, stage, cleared);
        });

        Assert.Equal(3, result.open.Count);
        Assert.True(result.open.HasBoardFilter);
        Assert.Equal("筛出 3 / 4 项", result.open.BoardFilterSummary);

        Assert.Equal(1, result.stage.Count);
        Assert.Equal(["进行中任务"], result.stage.Titles);

        Assert.Equal(4, result.cleared.Count);
        Assert.False(result.cleared.HasBoardFilter);
        Assert.Equal("", result.cleared.BoardFilterSummary);
        Assert.Equal("all", result.cleared.BoardStageFilter);
    }

    [Fact]
    public void UrgentPreset_CombinesUrgentWithOpenStage_SoCountMatchesBarBadge()
    {
        var result = RunSta(() =>
        {
            var (viewModel, _, _, _) = CreateBoardWithTasks();
            viewModel.ClearBoardFilter();
            viewModel.BoardPriorityFilter = "urgent";
            viewModel.BoardStageFilter = "open";
            return (
                Count: VisibleCount(viewModel),
                Titles: VisibleTitles(viewModel),
                viewModel.UrgentCount,
                viewModel.BoardFilterSummary);
        });

        Assert.Equal(1, result.Count);
        Assert.Equal(["紧急未完成"], result.Titles);
        Assert.Equal(result.UrgentCount, result.Count);
        Assert.Equal("筛出 1 / 4 项", result.BoardFilterSummary);
    }

    [Fact]
    public void CombinedPriority_MatchesUrgentAndHighFilters_AndHasOwnStatsRow()
    {
        var result = RunSta(() =>
        {
            var database = new BuoyDatabase(_databasePath);
            database.Initialize();
            var repository = new BoardRepository(database);
            var board = repository.LoadBoard();
            var laneId = board.Lanes[0].Id;
            var todoId = board.Stages.Single(stage => stage.Name == "待办").Id;
            repository.AddTask("紧急且重要", laneId, todoId, TaskPriorityInfo.UrgentAndHigh);
            repository.AddTask("仅重要", laneId, todoId, TaskPriority.High);
            repository.AddTask("普通任务", laneId, todoId, TaskPriority.Normal);

            var viewModel = new BoardViewModel(
                repository,
                new ItemRepository(database),
                new SettingsRepository(database));
            viewModel.Reload();

            viewModel.BoardPriorityFilter = "urgent";
            var urgentTitles = VisibleTitles(viewModel);
            viewModel.BoardPriorityFilter = "high";
            var highTitles = VisibleTitles(viewModel);
            viewModel.BoardPriorityFilter = "normal";
            var normalTitles = VisibleTitles(viewModel);

            return (
                UrgentCount: viewModel.UrgentCount,
                UrgentTitles: urgentTitles,
                HighTitles: highTitles,
                NormalTitles: normalTitles,
                Stats: viewModel.PriorityStats.Select(stat => (stat.Label, stat.CountText)).ToArray());
        });

        Assert.Equal(1, result.UrgentCount);
        Assert.Equal(["紧急且重要"], result.UrgentTitles);
        Assert.Equal(["仅重要", "紧急且重要"], result.HighTitles);
        Assert.Equal(["普通任务"], result.NormalTitles);
        Assert.Equal(
            [("紧急 · 重要", "1 项"), ("紧急", "0 项"), ("重要", "1 项"), ("普通", "1 项")],
            result.Stats);
    }

    [Fact]
    public void StageFilter_SyncsRenameAndResetsWhenSelectedStageDeleted()
    {
        var result = RunSta(() =>
        {
            var (viewModel, _, doingId, _) = CreateBoardWithTasks();
            viewModel.BoardStageFilter = doingId.ToString();
            var beforeRename = Valid(viewModel);

            var drafts = viewModel.CreateStageDrafts()
                .Select(draft => draft.Id == doingId ? draft with { Name = "推进中" } : draft)
                .ToList();
            viewModel.SaveStages(drafts);
            var afterRename = (
                Name: viewModel.StageFilters.Single(item => item.Id == doingId.ToString()).Name,
                Selected: viewModel.BoardStageFilter,
                Valid: Valid(viewModel));

            var removed = viewModel.CreateStageDrafts()
                .Select(draft => draft.Id == doingId ? draft with { Removed = true } : draft)
                .ToList();
            viewModel.SaveStages(removed);
            var afterDelete = (
                StillListed: viewModel.StageFilters.Any(item => item.Id == doingId.ToString()),
                viewModel.BoardStageFilter,
                viewModel.HasBoardFilter,
                Valid: Valid(viewModel));

            return (beforeRename, afterRename, afterDelete, doingId);
        });

        Assert.True(result.beforeRename);
        Assert.Equal("推进中", result.afterRename.Name);
        Assert.Equal(result.doingId.ToString(), result.afterRename.Selected);
        Assert.True(result.afterRename.Valid);
        Assert.False(result.afterDelete.StillListed);
        Assert.Equal("all", result.afterDelete.BoardStageFilter);
        Assert.False(result.afterDelete.HasBoardFilter);
        Assert.True(result.afterDelete.Valid);
    }

    private (BoardViewModel ViewModel, long TodoId, long DoingId, long DoneId) CreateBoardWithTasks()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var laneId = board.Lanes[0].Id;
        var todo = board.Stages.Single(stage => stage.Name == "待办");
        var doing = board.Stages.Single(stage => stage.Name == "进行中");
        var done = board.Stages.Single(stage => stage.IsDone);
        repository.AddTask("待办普通", laneId, todo.Id);
        repository.AddTask(new TaskEdit(
            "紧急未完成", 0, null, TaskPriority.Urgent,
            laneId, todo.Id, null, null, null, [], null));
        repository.AddTask("进行中任务", laneId, doing.Id);
        repository.AddTask(new TaskEdit(
            "已完成紧急", 0, null, TaskPriority.Urgent,
            laneId, done.Id, null, null, null, [], null));

        var viewModel = new BoardViewModel(
            repository,
            new ItemRepository(database),
            new SettingsRepository(database));
        viewModel.Reload();
        return (viewModel, todo.Id, doing.Id, done.Id);
    }

    private static int VisibleCount(BoardViewModel viewModel) =>
        viewModel.Lanes.Sum(row => row.Cells.Sum(cell => cell.Tasks.Count));

    private static string[] VisibleTitles(BoardViewModel viewModel) =>
        viewModel.Lanes
            .SelectMany(row => row.Cells)
            .SelectMany(cell => cell.Tasks)
            .Select(task => task.Title)
            .OrderBy(title => title, StringComparer.Ordinal)
            .ToArray();

    private static bool Valid(BoardViewModel viewModel) =>
        viewModel.HasBoardFilter == (viewModel.BoardStageFilter != "all");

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
