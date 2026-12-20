using System;
using System.IO;
using System.Linq;
using System.Threading;
using Buoy.App.ViewModels;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.Tests;

public sealed class BoardViewModelStageOrderTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-vm-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void MoveStage_ReordersMiddleStages()
    {
        var order = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var block = viewModel.Stages.Single(stage => stage.Name == "阻塞");
            var doing = viewModel.Stages.Single(stage => stage.Name == "进行中");

            viewModel.MoveStage(block.Id, doing.Id, afterTarget: false);

            return Names(viewModel);
        });

        Assert.Equal(["待办", "阻塞", "进行中", "待验收", "已完成"], order);
    }

    [Fact]
    public void MoveStage_DroppingOnStartStage_InsertsAfterIt()
    {
        var order = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var check = viewModel.Stages.Single(stage => stage.Name == "待验收");
            var todo = viewModel.Stages.Single(stage => stage.Name == "待办");

            viewModel.MoveStage(check.Id, todo.Id, afterTarget: true);

            return Names(viewModel);
        });

        Assert.Equal(["待办", "待验收", "进行中", "阻塞", "已完成"], order);
    }

    [Fact]
    public void MoveStage_KeepsLockedStagesInPlace()
    {
        var order = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var todo = viewModel.Stages.Single(stage => stage.Name == "待办");
            var done = viewModel.Stages.Single(stage => stage.Name == "已完成");

            viewModel.MoveStage(todo.Id, done.Id, afterTarget: false);
            viewModel.MoveStage(done.Id, todo.Id, afterTarget: true);
            viewModel.MoveStage(todo.Id, done.Id, afterTarget: false);

            return Names(viewModel);
        });

        Assert.Equal(["待办", "进行中", "阻塞", "待验收", "已完成"], order);
    }

    private BoardViewModel CreateBoard()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var todo = board.Stages[0];
        var doing = board.Stages[1];
        var block = board.Stages.Single(stage => stage.Name == "阻塞");
        var done = board.Stages.Single(stage => stage.IsDone);

        repository.SaveStages(
        [
            new StageDraft(todo.Id, todo.Name, todo.Color, todo.IsLocked, todo.IsDone),
            new StageDraft(doing.Id, doing.Name, doing.Color, false, false),
            new StageDraft(block.Id, block.Name, block.Color, false, false, block.RequiresReason),
            new StageDraft(0, "待验收", "#B07CFF", false, false),
            new StageDraft(done.Id, done.Name, done.Color, done.IsLocked, done.IsDone)
        ]);

        var viewModel = new BoardViewModel(
            repository,
            new ItemRepository(database),
            new SettingsRepository(database));
        viewModel.Reload();
        return viewModel;
    }

    private static string[] Names(BoardViewModel viewModel) =>
        viewModel.Stages.Select(stage => stage.Name).ToArray();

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
