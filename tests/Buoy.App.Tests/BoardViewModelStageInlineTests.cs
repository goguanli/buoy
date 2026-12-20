using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using Buoy.App.ViewModels;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.Tests;

public sealed class BoardViewModelStageInlineTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-vm-stage-inline-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void AddStage_ValidatesNameInsertsBeforeDoneAndPersists()
    {
        var result = RunSta(() =>
        {
            var board = CreateBoard();
            var viewModel = board.ViewModel;
            var empty = viewModel.ValidateStageName("   ");
            var duplicate = viewModel.ValidateStageName("待办");
            var self = viewModel.ValidateStageName(" 进行中 ", board.DoingId);
            var blankError = viewModel.AddStage("   ", "#7FB0FF", false);
            var duplicateError = viewModel.AddStage("待办", "#7FB0FF", false);
            var longName = new string('长', 24);
            var addError = viewModel.AddStage(longName, "#33d69f", true);
            var added = viewModel.Stages.Single(stage => stage.Name.Length == 20);
            var afterAdd = (
                Names: viewModel.Stages.Select(stage => stage.Name).ToArray(),
                Added: SnapshotStage(added),
                Saved: board.Repository.LoadBoard().Stages
                    .Single(stage => stage.Id == added.Id));
            var duplicateAfterAdd = viewModel.AddStage(new string('长', 20), "#7FB0FF", false);
            var secondError = viewModel.AddStage("复核", "#B07CFF", true);
            var afterSecondNames = viewModel.Stages.Select(stage => stage.Name).ToArray();
            return (empty, duplicate, self, blankError, duplicateError, addError, afterAdd, duplicateAfterAdd, secondError, afterSecondNames);
        });

        Assert.Equal(("", "泳道名称不能为空"), result.empty);
        Assert.Equal(("待办", "已有同名泳道「待办」"), result.duplicate);
        Assert.Equal(("进行中", (string?)null), result.self);
        Assert.Equal("泳道名称不能为空", result.blankError);
        Assert.Equal("已有同名泳道「待办」", result.duplicateError);
        Assert.Null(result.addError);
        Assert.Equal(["待办", "进行中", "阻塞", new string('长', 20), "已完成"], result.afterAdd.Names);
        Assert.Equal("#33D69F", result.afterAdd.Added.ColorHex);
        Assert.True(result.afterAdd.Added.RequiresReason);
        Assert.False(result.afterAdd.Added.IsLocked);
        Assert.False(result.afterAdd.Added.IsDone);
        Assert.Equal(0, result.afterAdd.Added.Count);
        Assert.Equal("#33D69F", result.afterAdd.Saved.Color);
        Assert.True(result.afterAdd.Saved.RequiresReason);
        Assert.Equal($"已有同名泳道「{new string('长', 20)}」", result.duplicateAfterAdd);
        Assert.Null(result.secondError);
        Assert.Equal(["待办", "进行中", "阻塞", new string('长', 20), "复核", "已完成"], result.afterSecondNames);
    }

    [Fact]
    public void StageCapacity_UpdatesSlotAndBlocksNinth()
    {
        var result = RunSta(() =>
        {
            var board = CreateBoard();
            var viewModel = board.ViewModel;
            var initial = (viewModel.CanAddStage, viewModel.AddStageSlotText, viewModel.AddStageSlotTooltip);
            var errors = new[]
                {
                    "补一", "补二", "补三", "补四"
                }
                .Select(name => viewModel.AddStage(name, viewModel.NextStageColor(), false))
                .ToArray();
            var full = (
                Count: viewModel.Stages.Count,
                viewModel.CanAddStage,
                viewModel.AddStageSlotText,
                viewModel.AddStageSlotTooltip,
                Names: viewModel.Stages.Select(stage => stage.Name).ToArray());
            var ninth = viewModel.AddStage("第九", "#7FB0FF", false);
            var afterNinthCount = viewModel.Stages.Count;
            var removedId = viewModel.Stages.Single(stage => stage.Name == "补一").Id;
            var deleteError = viewModel.DeleteStage(removedId);
            var reopened = (viewModel.CanAddStage, viewModel.AddStageSlotText, viewModel.AddStageSlotTooltip);
            var ninthRetry = viewModel.AddStage("第九", viewModel.NextStageColor(), false);
            var finalNames = viewModel.Stages.Select(stage => stage.Name).ToArray();
            return (initial, errors, full, ninth, afterNinthCount, deleteError, reopened, ninthRetry, finalNames);
        });

        Assert.Equal((true, "＋ 添加泳道", "添加泳道（最多 8 条）"), result.initial);
        Assert.All(result.errors, error => Assert.Null(error));
        Assert.Equal(8, result.full.Count);
        Assert.False(result.full.CanAddStage);
        Assert.Equal("已满 8 条", result.full.AddStageSlotText);
        Assert.Equal("泳道最多 8 条，先删除一条", result.full.AddStageSlotTooltip);
        Assert.Equal(["待办", "进行中", "阻塞", "补一", "补二", "补三", "补四", "已完成"], result.full.Names);
        Assert.Equal("泳道最多 8 条，请先删除或合并一条", result.ninth);
        Assert.Equal(8, result.afterNinthCount);
        Assert.Null(result.deleteError);
        Assert.Equal((true, "＋ 添加泳道", "添加泳道（最多 8 条）"), result.reopened);
        Assert.Null(result.ninthRetry);
        Assert.Equal(["待办", "进行中", "阻塞", "补二", "补三", "补四", "第九", "已完成"], result.finalNames);
    }

    [Fact]
    public void NextStageColor_PicksFirstUnusedPaletteColor()
    {
        var result = RunSta(() =>
        {
            var board = CreateBoard();
            var viewModel = board.ViewModel;
            var initial = viewModel.NextStageColor();
            var firstError = viewModel.AddStage("甲", "#FF5D6C", false);
            var afterUnrelated = viewModel.NextStageColor();
            var secondError = viewModel.AddStage("乙", "#7fb0ff", false);
            var afterUsed = viewModel.NextStageColor();
            var secondColor = viewModel.Stages.Single(stage => stage.Name == "乙").ColorHex;
            return (initial, firstError, afterUnrelated, secondError, afterUsed, secondColor);
        });

        Assert.Equal("#7FB0FF", result.initial);
        Assert.Null(result.firstError);
        Assert.Equal("#7FB0FF", result.afterUnrelated);
        Assert.Null(result.secondError);
        Assert.Equal("#B07CFF", result.afterUsed);
        Assert.Equal("#7FB0FF", result.secondColor);
    }

    [Fact]
    public void RenameStage_ValidatesTrimsPersistsAndKeepsSync()
    {
        var result = RunSta(() =>
        {
            var board = CreateBoard();
            var viewModel = board.ViewModel;
            viewModel.PinBarStage(board.DoingId);
            viewModel.BoardStageFilter = board.DoingId.ToString();
            var unchangedError = viewModel.RenameStage(board.DoingId, " 进行中 ");
            var emptyError = viewModel.RenameStage(board.DoingId, "   ");
            var duplicateError = viewModel.RenameStage(board.DoingId, "待办");
            var lockedRename = viewModel.RenameStage(board.TodoId, "起点");
            var lockedDoneRename = viewModel.RenameStage(board.DoneId, "终点");
            var unchangedNames = viewModel.Stages.Select(stage => stage.Name).ToArray();
            var longError = viewModel.RenameStage(board.DoingId, new string('名', 24));
            var afterCap = viewModel.Stages.Single(stage => stage.Id == board.DoingId).Name;
            var validError = viewModel.RenameStage(board.DoingId, "  推进中  ");
            var afterValid = (
                StageName: viewModel.Stages.Single(stage => stage.Id == board.DoingId).Name,
                FilterName: viewModel.StageFilters.Single(item => item.Id == board.DoingId.ToString()).Name,
                Selected: viewModel.BoardStageFilter,
                ExpectedSelected: board.DoingId.ToString(),
                BarName: viewModel.BarStages.Single().Name,
                SavedName: board.Repository.LoadBoard().Stages
                    .Single(stage => stage.Id == board.DoingId).Name,
                Valid: viewModel.HasBoardFilter == (viewModel.BoardStageFilter != "all"));
            return (UnchangedError: unchangedError, EmptyError: emptyError, DuplicateError: duplicateError,
                LockedRename: lockedRename, LockedDoneRename: lockedDoneRename, UnchangedNames: unchangedNames,
                LongError: longError, AfterCap: afterCap, ValidError: validError, AfterValid: afterValid);
        });

        Assert.Null(result.UnchangedError);
        Assert.Equal("泳道名称不能为空", result.EmptyError);
        Assert.Equal("已有同名泳道「待办」", result.DuplicateError);
        Assert.Null(result.LockedRename);
        Assert.Null(result.LockedDoneRename);
        Assert.Equal(["待办", "进行中", "阻塞", "已完成"], result.UnchangedNames);
        Assert.Null(result.LongError);
        Assert.Equal(new string('名', 20), result.AfterCap);
        Assert.Null(result.ValidError);
        Assert.Equal("推进中", result.AfterValid.StageName);
        Assert.Equal("推进中", result.AfterValid.FilterName);
        Assert.Equal(result.AfterValid.ExpectedSelected, result.AfterValid.Selected);
        Assert.Equal("推进中", result.AfterValid.BarName);
        Assert.Equal("推进中", result.AfterValid.SavedName);
        Assert.True(result.AfterValid.Valid);
    }

    [Fact]
    public void SetStageColorAndRequiresReason_UpdateAndPersist()
    {
        var result = RunSta(() =>
        {
            var board = CreateBoard();
            var viewModel = board.ViewModel;
            viewModel.PinBarStage(board.DoingId);
            var todoColorBefore = viewModel.Stages.Single(stage => stage.Id == board.TodoId).ColorHex;
            var colorChanged = viewModel.SetStageColor(board.DoingId, "#b07cff");
            var afterColor = (
                StageColor: viewModel.Stages.Single(stage => stage.Id == board.DoingId).ColorHex,
                BarColor: ((SolidColorBrush)viewModel.BarStages.Single().ColorBrush).Color.ToString(),
                SavedColor: board.Repository.LoadBoard().Stages
                    .Single(stage => stage.Id == board.DoingId).Color);
            var sameColor = viewModel.SetStageColor(board.DoingId, "#B07CFF");
            var lockedColor = viewModel.SetStageColor(board.TodoId, "#FF5D6C");
            var todoColorAfter = viewModel.Stages.Single(stage => stage.Id == board.TodoId).ColorHex;
            var reasonChanged = viewModel.SetStageRequiresReason(board.DoingId, true);
            var afterReasonOn = (
                StageReason: viewModel.Stages.Single(stage => stage.Id == board.DoingId).RequiresReason,
                CellReason: viewModel.Lanes[0].Cells.Single(cell => cell.StageId == board.DoingId).RequiresReason,
                SavedReason: board.Repository.LoadBoard().Stages
                    .Single(stage => stage.Id == board.DoingId).RequiresReason);
            var sameReason = viewModel.SetStageRequiresReason(board.DoingId, true);
            var lockedReason = viewModel.SetStageRequiresReason(board.TodoId, true);
            var todoReasonAfter = viewModel.Stages.Single(stage => stage.Id == board.TodoId).RequiresReason;
            var reasonCleared = viewModel.SetStageRequiresReason(board.DoingId, false);
            var afterReasonOff = (
                StageReason: viewModel.Stages.Single(stage => stage.Id == board.DoingId).RequiresReason,
                CellReason: viewModel.Lanes[0].Cells.Single(cell => cell.StageId == board.DoingId).RequiresReason,
                SavedReason: board.Repository.LoadBoard().Stages
                    .Single(stage => stage.Id == board.DoingId).RequiresReason);
            return (todoColorBefore, colorChanged, afterColor, sameColor, lockedColor, todoColorAfter,
                reasonChanged, afterReasonOn, sameReason, lockedReason, todoReasonAfter, reasonCleared, afterReasonOff);
        });

        Assert.Equal("#8B97AB", result.todoColorBefore);
        Assert.True(result.colorChanged);
        Assert.Equal("#B07CFF", result.afterColor.StageColor);
        Assert.Equal("#FFB07CFF", result.afterColor.BarColor);
        Assert.Equal("#B07CFF", result.afterColor.SavedColor);
        Assert.False(result.sameColor);
        Assert.False(result.lockedColor);
        Assert.Equal("#8B97AB", result.todoColorAfter);
        Assert.True(result.reasonChanged);
        Assert.True(result.afterReasonOn.StageReason);
        Assert.True(result.afterReasonOn.CellReason);
        Assert.True(result.afterReasonOn.SavedReason);
        Assert.False(result.sameReason);
        Assert.False(result.lockedReason);
        Assert.False(result.todoReasonAfter);
        Assert.True(result.reasonCleared);
        Assert.False(result.afterReasonOff.StageReason);
        Assert.False(result.afterReasonOff.CellReason);
        Assert.False(result.afterReasonOff.SavedReason);
    }

    [Fact]
    public void DeleteStage_MovesTasksToStartUpdatesFiltersAndBar()
    {
        var result = RunSta(() =>
        {
            var board = CreateBoard();
            var viewModel = board.ViewModel;
            var taskA = board.Repository.AddTask("甲", board.LaneId, board.TodoId);
            var taskB = board.Repository.AddTask("乙", board.LaneId, board.TodoId);
            var taskC = board.Repository.AddTask("丙", board.LaneId, board.DoingId);
            viewModel.Reload();
            viewModel.SetStageRequiresReason(board.DoingId, true);
            board.Repository.MoveTask(taskA.Id, board.LaneId, board.DoingId, "等接口");
            board.Repository.MoveTask(taskB.Id, board.LaneId, board.DoingId, "等设计");
            viewModel.Reload();
            var pinned = viewModel.PinBarStage(board.DoingId);
            viewModel.BoardSearch = "丙";
            var countWithSearch = viewModel.StageTaskCount(board.DoingId);
            var visibleCount = viewModel.Lanes.Sum(row => row.Cells.Sum(cell => cell.Tasks.Count));
            viewModel.BoardSearch = "";
            viewModel.BoardStageFilter = board.DoingId.ToString();
            var pinnedBefore = viewModel.BarStages.Select(stage => stage.Name).ToArray();
            var lockedDelete = viewModel.DeleteStage(board.TodoId);
            var doneDelete = viewModel.DeleteStage(board.DoneId);
            var deleteError = viewModel.DeleteStage(board.DoingId);
            var afterStages = viewModel.Stages.Select(stage => stage.Name).ToArray();
            var barAfter = viewModel.BarStages.Select(stage => stage.Name).ToArray();
            var tasksAfter = new[] { taskA.Id, taskB.Id, taskC.Id }
                .Select(id => board.Repository.LoadTask(id)!)
                .ToArray();
            var logs = board.Repository.LoadTaskLogs(taskA.Id).Select(log => log.Text).ToArray();
            var filterIds = viewModel.StageFilters.Select(item => item.Id).ToArray();
            var afterFilterReset = (
                Selected: viewModel.BoardStageFilter,
                viewModel.HasBoardFilter,
                viewModel.BoardFilterSummary);
            var remainingCount = viewModel.StageTaskCount(board.DoingId);
            return (Pinned: pinned, CountWithSearch: countWithSearch, VisibleCount: visibleCount,
                PinnedBefore: pinnedBefore, LockedDelete: lockedDelete, DoneDelete: doneDelete,
                DeleteError: deleteError, AfterStages: afterStages, BarAfter: barAfter,
                TasksAfter: tasksAfter, Logs: logs, FilterIds: filterIds,
                AfterFilterReset: afterFilterReset, RemainingCount: remainingCount,
                TodoId: board.TodoId, BlockId: board.BlockId, DoneId: board.DoneId, DoingId: board.DoingId);
        });

        Assert.True(result.Pinned);
        Assert.Equal(3, result.CountWithSearch);
        Assert.Equal(1, result.VisibleCount);
        Assert.Equal(["进行中"], result.PinnedBefore);
        Assert.Null(result.LockedDelete);
        Assert.Null(result.DoneDelete);
        Assert.Null(result.DeleteError);
        Assert.Equal(["待办", "阻塞", "已完成"], result.AfterStages);
        Assert.Empty(result.BarAfter);
        Assert.All(result.TasksAfter, task =>
        {
            Assert.Equal(result.TodoId, task.StageId);
            Assert.Null(task.StageReason);
        });
        Assert.Contains("泳道「进行中」已删除，任务移入待办", result.Logs);
        Assert.DoesNotContain(result.DoingId.ToString(), result.FilterIds);
        Assert.Equal(
            ["all", "open", result.TodoId.ToString(), result.BlockId.ToString(), result.DoneId.ToString()],
            result.FilterIds);
        Assert.Equal(("all", false, ""), result.AfterFilterReset);
        Assert.Equal(0, result.RemainingCount);
    }

    [Fact]
    public void StageHeaderViewModel_TransientStateRaisesPropertyChanged()
    {
        var changed = RunSta(() =>
        {
            var board = CreateBoard();
            var stage = board.ViewModel.Stages.Single(item => item.Id == board.DoingId);
            var names = new System.Collections.Generic.List<string?>();
            stage.PropertyChanged += (_, e) => names.Add(e.PropertyName);
            stage.IsRenaming = true;
            stage.IsRenaming = true;
            stage.IsRenaming = false;
            stage.IsPopoverOpen = true;
            stage.IsPopoverOpen = false;
            return names;
        });

        Assert.Equal(["IsRenaming", "IsRenaming", "IsPopoverOpen", "IsPopoverOpen"], changed);
    }

    private BoardFixture CreateBoard()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var viewModel = new BoardViewModel(
            repository,
            new ItemRepository(database),
            new SettingsRepository(database));
        viewModel.Reload();
        return new BoardFixture(
            viewModel,
            repository,
            board.Lanes[0].Id,
            board.Stages.Single(stage => stage.Name == "待办").Id,
            board.Stages.Single(stage => stage.Name == "进行中").Id,
            board.Stages.Single(stage => stage.Name == "阻塞").Id,
            board.Stages.Single(stage => stage.IsDone).Id);
    }

    private static StageSnapshot SnapshotStage(StageHeaderViewModel stage) =>
        new(stage.ColorHex, stage.RequiresReason, stage.IsLocked, stage.IsDone, stage.Count);

    private sealed record BoardFixture(
        BoardViewModel ViewModel,
        BoardRepository Repository,
        long LaneId,
        long TodoId,
        long DoingId,
        long BlockId,
        long DoneId);

    private sealed record StageSnapshot(
        string ColorHex,
        bool RequiresReason,
        bool IsLocked,
        bool IsDone,
        int Count);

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
