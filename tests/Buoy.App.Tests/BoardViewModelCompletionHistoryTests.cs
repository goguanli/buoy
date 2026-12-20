using System;
using System.IO;
using System.Linq;
using System.Threading;
using Buoy.App.ViewModels;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.Tests;

public sealed class BoardViewModelCompletionHistoryTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-vm-history-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void ArchivingCompletedTask_KeepsCompletionCalendarAndWeekStats()
    {
        var result = RunSta(() =>
        {
            var (viewModel, first, _) = CreateBoardWithCompletedTasks();
            var archived = viewModel.ArchiveTask(first.Id);
            var today = DateTime.Today;

            return (
                archived,
                viewModel.TotalTasks,
                viewModel.ArchivedCount,
                TodayCount: viewModel.CalendarDays.Single(day => day.Date == today).Count,
                Titles: viewModel.CalendarTasks.Select(task => task.Title).OrderBy(title => title, StringComparer.Ordinal).ToArray(),
                viewModel.WeekSummary);
        });

        Assert.True(result.archived);
        Assert.Equal(1, result.TotalTasks);
        Assert.Equal(1, result.ArchivedCount);
        Assert.Equal(2, result.TodayCount);
        Assert.Equal(["已归档完成", "看板完成"], result.Titles);
        Assert.Equal("近 7 天完成 2 项", result.WeekSummary);
    }

    [Fact]
    public void RestoringAndDeletingArchivedTask_KeepsCalendarWithoutDuplicates()
    {
        var result = RunSta(() =>
        {
            var (viewModel, first, second) = CreateBoardWithCompletedTasks();
            var today = DateTime.Today;

            viewModel.ArchiveTask(first.Id);
            var restored = viewModel.RestoreTask(first.Id);
            var afterRestore = (
                viewModel.TotalTasks,
                viewModel.ArchivedCount,
                Count: viewModel.CalendarDays.Single(day => day.Date == today).Count,
                Titles: viewModel.CalendarTasks.Select(task => task.Title).Count());

            var archivedAll = viewModel.ArchiveCompletedTasks();
            var afterArchiveAll = (
                viewModel.TotalTasks,
                viewModel.ArchivedCount,
                Count: viewModel.CalendarDays.Single(day => day.Date == today).Count,
                Titles: viewModel.CalendarTasks.Select(task => task.Title).OrderBy(title => title, StringComparer.Ordinal).ToArray(),
                viewModel.WeekSummary);

            viewModel.DeleteArchivedTask(first.Id);
            var afterDelete = (
                viewModel.TotalTasks,
                viewModel.ArchivedCount,
                Count: viewModel.CalendarDays.Single(day => day.Date == today).Count,
                Titles: viewModel.CalendarTasks.Select(task => task.Title).ToArray(),
                viewModel.WeekSummary);

            return (restored, afterRestore, archivedAll, afterArchiveAll, afterDelete, secondTitle: second.Title);
        });

        Assert.True(result.restored);
        Assert.Equal(2, result.afterRestore.TotalTasks);
        Assert.Equal(0, result.afterRestore.ArchivedCount);
        Assert.Equal(2, result.afterRestore.Count);
        Assert.Equal(2, result.afterRestore.Titles);

        Assert.Equal(2, result.archivedAll);
        Assert.Equal(0, result.afterArchiveAll.TotalTasks);
        Assert.Equal(2, result.afterArchiveAll.ArchivedCount);
        Assert.Equal(2, result.afterArchiveAll.Count);
        Assert.Equal(["已归档完成", "看板完成"], result.afterArchiveAll.Titles);
        Assert.Equal("近 7 天完成 2 项", result.afterArchiveAll.WeekSummary);

        Assert.Equal(0, result.afterDelete.TotalTasks);
        Assert.Equal(1, result.afterDelete.ArchivedCount);
        Assert.Equal(1, result.afterDelete.Count);
        Assert.Equal([result.secondTitle], result.afterDelete.Titles);
        Assert.Equal("近 7 天完成 1 项", result.afterDelete.WeekSummary);
    }

    [Fact]
    public void DeletingPerson_ReportsArchivedReferencesAndKeepsCalendarStats()
    {
        var result = RunSta(() =>
        {
            var database = new BuoyDatabase(_databasePath);
            database.Initialize();
            var repository = new BoardRepository(database);
            var board = repository.LoadBoard();
            var done = board.Stages.Single(stage => stage.IsDone);
            var open = board.Stages.First(stage => !stage.IsDone);
            var person = repository.AddPerson("张三", "#4C8DFF");
            repository.AddTask(new TaskEdit(
                "在板任务", 0, null, TaskPriority.Normal,
                board.Lanes[0].Id, open.Id,
                null, null, person.Id, [], null));
            var archivedTask = repository.AddTask(new TaskEdit(
                "归档任务", 0, null, TaskPriority.Normal,
                board.Lanes[0].Id, done.Id,
                null, null, person.Id, [], null));
            repository.ArchiveTask(archivedTask.Id);

            var viewModel = new BoardViewModel(
                repository,
                new ItemRepository(database),
                new SettingsRepository(database));
            viewModel.Reload();
            var today = DateTime.Today;
            var personViewModel = viewModel.Persons.Single(item => item.Id == person.Id);
            var before = (
                personViewModel.TaskCount,
                personViewModel.ArchivedTaskCount,
                TodayCount: viewModel.CalendarDays.Single(day => day.Date == today).Count,
                viewModel.TotalTasks,
                viewModel.WeekSummary);

            var affected = viewModel.DeletePerson(personViewModel);

            return (
                affected,
                before,
                Persons: viewModel.Persons.Count,
                viewModel.TotalTasks,
                viewModel.ArchivedCount,
                TodayCount: viewModel.CalendarDays.Single(day => day.Date == today).Count,
                viewModel.WeekSummary,
                ArchivedMeta: viewModel.ArchivedTasks.Single().MetaText,
                ArchivedOwner: repository.LoadArchivedTasks().Single().Owner,
                ActiveOwner: repository.LoadBoard().Tasks.Single().Owner);
        });

        Assert.Equal(2, result.affected);
        Assert.Equal(1, result.before.TaskCount);
        Assert.Equal(1, result.before.ArchivedTaskCount);
        Assert.Equal(1, result.before.TodayCount);
        Assert.Equal(1, result.before.TotalTasks);
        Assert.Equal("近 7 天完成 1 项", result.before.WeekSummary);
        Assert.Equal(0, result.Persons);
        Assert.Equal(1, result.TotalTasks);
        Assert.Equal(1, result.ArchivedCount);
        Assert.Equal(1, result.TodayCount);
        Assert.Equal("近 7 天完成 1 项", result.WeekSummary);
        Assert.DoesNotContain("张三", result.ArchivedMeta);
        Assert.Null(result.ArchivedOwner);
        Assert.Null(result.ActiveOwner);
    }

    private (BoardViewModel ViewModel, TaskItem First, TaskItem Second) CreateBoardWithCompletedTasks()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var done = board.Stages.Single(stage => stage.IsDone);
        var first = repository.AddTask("已归档完成", board.Lanes[0].Id, done.Id);
        var second = repository.AddTask("看板完成", board.Lanes[0].Id, done.Id);
        var viewModel = new BoardViewModel(
            repository,
            new ItemRepository(database),
            new SettingsRepository(database));
        viewModel.Reload();
        return (viewModel, first, second);
    }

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
