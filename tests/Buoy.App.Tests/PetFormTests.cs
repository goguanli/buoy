using System;
using System.IO;
using System.Linq;
using System.Threading;
using Buoy.App.Services;
using Buoy.App.ViewModels;
using Buoy.Core;
using Buoy.Data;

namespace Buoy.App.Tests;

/// <summary>桌宠形态：设置键、盯住、情绪、开心、主动提醒，以及段子袋和提醒记忆的纯逻辑。</summary>
public sealed class PetFormTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-pet-form-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void Defaults_KeepPetFormAndSwitchPetOptionsOn()
    {
        var result = RunSta(() =>
        {
            var (viewModel, _, _, _) = CreateBoard();
            return (Form: viewModel.BarForm,
                viewModel.IsPetForm,
                NoPosition: double.IsNaN(viewModel.PetLeft) && double.IsNaN(viewModel.PetTop),
                viewModel.PetTopmost,
                viewModel.PetRemind,
                viewModel.PetQuips,
                Focus: viewModel.FocusTaskId,
                viewModel.FocusTask,
                State: viewModel.PetState);
        });

        Assert.Equal("pet", result.Form);
        Assert.True(result.IsPetForm);
        Assert.True(result.NoPosition);
        Assert.True(result.PetTopmost);
        Assert.True(result.PetRemind);
        Assert.True(result.PetQuips);
        Assert.Null(result.Focus);
        Assert.Null(result.FocusTask);
        Assert.Equal(PetState.Empty, result.State);
    }

    [Fact]
    public void BarForm_PersistsAndIgnoresUnknownValues()
    {
        var result = RunSta(() =>
        {
            var (viewModel, repository, items, settings) = CreateBoard();
            viewModel.BarForm = "edge";
            var afterEdge = (viewModel.BarForm, viewModel.IsPetForm, Stored: settings.Get("bar.form"));
            viewModel.BarForm = "bogus";
            var afterBogus = viewModel.BarForm;

            settings.Set("bar.form", "whatever");
            var invalidOnLoad = new BoardViewModel(repository, items, settings).BarForm;
            settings.Set("bar.form", "edge");
            var edgeOnLoad = new BoardViewModel(repository, items, settings).IsPetForm;
            settings.Set("bar.form", "pet");
            var petOnLoad = new BoardViewModel(repository, items, settings).IsPetForm;
            return (afterEdge, afterBogus, invalidOnLoad, edgeOnLoad, petOnLoad);
        });

        Assert.Equal(("edge", false, "edge"), result.afterEdge);
        Assert.Equal("edge", result.afterBogus);
        Assert.Equal("pet", result.invalidOnLoad);
        Assert.False(result.edgeOnLoad);
        Assert.True(result.petOnLoad);
    }

    [Fact]
    public void PetPositionAndSwitches_PersistAsSettings()
    {
        var result = RunSta(() =>
        {
            var (viewModel, repository, items, settings) = CreateBoard();
            viewModel.SetPetPosition(123.4567, 89.1);
            viewModel.PetTopmost = false;
            viewModel.PetRemind = false;
            viewModel.PetQuips = false;
            var stored = (settings.Get("bar.pet.left"), settings.Get("bar.pet.top"),
                settings.Get("bar.pet.topmost"), settings.Get("bar.pet.remind"), settings.Get("bar.pet.quips"));
            var fresh = new BoardViewModel(repository, items, settings);
            return (stored, fresh.PetLeft, fresh.PetTop, fresh.PetTopmost, fresh.PetRemind, fresh.PetQuips);
        });

        Assert.Equal(("123.46", "89.1", "0", "0", "0"), result.stored);
        Assert.Equal(123.46, result.PetLeft, 3);
        Assert.Equal(89.1, result.PetTop, 3);
        Assert.False(result.PetTopmost);
        Assert.False(result.PetRemind);
        Assert.False(result.PetQuips);
    }

    [Fact]
    public void PetState_FollowsTasks_AlertWinsThenWorkingThenCalmThenEmpty()
    {
        var result = RunSta(() =>
        {
            var (viewModel, repository, _, _) = CreateBoard();
            var board = repository.LoadBoard();
            var laneId = board.Lanes[0].Id;
            var startId = board.Stages.First(stage => stage.IsLocked && !stage.IsDone).Id;
            var doingId = board.Stages.First(stage => !stage.IsLocked && !stage.IsDone).Id;

            var empty = viewModel.PetState;
            var plain = repository.AddTask("普通", laneId, startId);
            viewModel.Reload();
            var calm = viewModel.PetState;

            repository.MoveTask(plain.Id, laneId, doingId);
            viewModel.Reload();
            var working = viewModel.PetState;

            var urgent = repository.AddTask("紧急", laneId, startId, TaskPriority.Urgent);
            viewModel.Reload();
            var alert = viewModel.PetState;

            repository.MoveTask(urgent.Id, laneId, doingId);
            viewModel.Reload();
            var stillAlert = viewModel.PetState;

            repository.DeleteTask(urgent.Id);
            viewModel.Reload();
            var backToWorking = viewModel.PetState;

            repository.MoveTask(plain.Id, laneId, startId);
            viewModel.Reload();
            var backToCalm = viewModel.PetState;

            viewModel.CompleteTask(plain.Id);
            var backToEmpty = viewModel.PetState;
            return (empty, calm, working, alert, stillAlert, backToWorking, backToCalm, backToEmpty);
        });

        Assert.Equal(PetState.Empty, result.empty);
        Assert.Equal(PetState.Calm, result.calm);
        Assert.Equal(PetState.Working, result.working);
        Assert.Equal(PetState.Alert, result.alert);
        Assert.Equal(PetState.Alert, result.stillAlert);
        Assert.Equal(PetState.Working, result.backToWorking);
        Assert.Equal(PetState.Calm, result.backToCalm);
        Assert.Equal(PetState.Empty, result.backToEmpty);
    }

    [Fact]
    public void NewAlerts_AreQueuedOnce_OverdueFirst_AndNeverRepeated()
    {
        var result = RunSta(() =>
        {
            var (viewModel, repository, _, _) = CreateBoard();
            var board = repository.LoadBoard();
            var laneId = board.Lanes[0].Id;
            var startId = board.Stages.First(stage => stage.IsLocked && !stage.IsDone).Id;

            var urgent = repository.AddTask("上线检查清单", laneId, startId, TaskPriority.Urgent);
            var overdue = repository.AddTask("周报", laneId, startId, TaskPriority.Normal, DateTimeOffset.Now.AddDays(-2));
            viewModel.Reload();
            var queued = viewModel.HasPetAlerts;
            var first = viewModel.TakePetAlert();
            var stillQueued = viewModel.HasPetAlerts;
            var second = viewModel.TakePetAlert();
            var none = viewModel.TakePetAlert();

            // 同样的任务再刷新多少次都不再说
            viewModel.Reload();
            viewModel.Reload();
            var afterReload = viewModel.HasPetAlerts;
            return (Queued: queued, First: first, StillQueued: stillQueued, Second: second, None: none,
                AfterReload: afterReload, OverdueId: overdue.Id, UrgentId: urgent.Id);
        });

        Assert.True(result.Queued);
        Assert.Equal(new PetAlertLine(result.OverdueId, "「周报」已经逾期 2 天了"), result.First);
        Assert.True(result.StillQueued);
        Assert.Equal(new PetAlertLine(result.UrgentId, "「上线检查清单」是紧急任务"), result.Second);
        Assert.Null(result.None);
        Assert.False(result.AfterReload);
    }

    [Fact]
    public void AlertsAlreadyThereAtStartup_AreNotAnnounced()
    {
        var result = RunSta(() =>
        {
            // 先有逾期任务，再启动：老任务不算「刚出现」
            var database = new BuoyDatabase(_databasePath);
            database.Initialize();
            var repository = new BoardRepository(database);
            var board = repository.LoadBoard();
            var laneId = board.Lanes[0].Id;
            var startId = board.Stages.First(stage => stage.IsLocked && !stage.IsDone).Id;
            repository.AddTask("周报", laneId, startId, TaskPriority.Normal, DateTimeOffset.Now.AddDays(-1));
            var viewModel = new BoardViewModel(repository, new ItemRepository(database), new SettingsRepository(database));
            viewModel.Reload();
            var queuedAtStartup = viewModel.HasPetAlerts;

            repository.AddTask("新紧急", laneId, startId, TaskPriority.Urgent);
            viewModel.Reload();
            var queuedAfter = viewModel.HasPetAlerts;
            var line = viewModel.TakePetAlert();
            return (queuedAtStartup, queuedAfter, line, viewModel.HasPetAlerts);
        });

        Assert.False(result.Item1);
        Assert.True(result.Item2);
        Assert.Equal("「新紧急」是紧急任务", result.line?.Text);
        Assert.False(result.Item4);
    }

    [Fact]
    public void TurningRemindOff_DropsQueuedAlertsAndDoesNotReplayThemLater()
    {
        var result = RunSta(() =>
        {
            var (viewModel, repository, _, _) = CreateBoard();
            var board = repository.LoadBoard();
            var laneId = board.Lanes[0].Id;
            var startId = board.Stages.First(stage => stage.IsLocked && !stage.IsDone).Id;

            repository.AddTask("甲", laneId, startId, TaskPriority.Urgent);
            viewModel.Reload();
            var queuedBefore = viewModel.HasPetAlerts;

            viewModel.PetRemind = false;
            var queuedAfterOff = viewModel.HasPetAlerts;
            repository.AddTask("乙", laneId, startId, TaskPriority.Urgent);
            viewModel.Reload();
            var queuedWhileOff = viewModel.HasPetAlerts;

            viewModel.PetRemind = true;
            viewModel.Reload();
            var queuedAfterOn = viewModel.HasPetAlerts;
            return (queuedBefore, queuedAfterOff, queuedWhileOff, queuedAfterOn);
        });

        Assert.True(result.queuedBefore);
        Assert.False(result.queuedAfterOff);
        Assert.False(result.queuedWhileOff);
        Assert.False(result.queuedAfterOn);
    }

    [Fact]
    public void CompletingTasks_RaisesHappyOncePerCompletion()
    {
        var result = RunSta(() =>
        {
            var (viewModel, repository, _, _) = CreateBoard();
            var board = repository.LoadBoard();
            var laneId = board.Lanes[0].Id;
            var startId = board.Stages.First(stage => stage.IsLocked && !stage.IsDone).Id;
            var doneId = board.Stages.Last(stage => stage.IsDone).Id;

            var happy = 0;
            viewModel.PetHappy += (_, _) => happy++;
            var task = repository.AddTask("做一件事", laneId, startId);
            viewModel.Reload();
            var afterLoad = happy;

            repository.MoveTask(task.Id, laneId, doneId);
            viewModel.Reload();
            var afterComplete = happy;
            viewModel.Reload();
            var afterPlainReload = happy;

            repository.MoveTask(task.Id, laneId, startId);
            viewModel.Reload();
            var afterUndo = happy;

            viewModel.CompleteTask(task.Id);
            var afterCompleteAgain = happy;
            return (afterLoad, afterComplete, afterPlainReload, afterUndo, afterCompleteAgain, viewModel.PetState);
        });

        Assert.Equal(0, result.afterLoad);
        Assert.Equal(1, result.afterComplete);
        Assert.Equal(1, result.afterPlainReload);
        Assert.Equal(1, result.afterUndo);
        Assert.Equal(2, result.afterCompleteAgain);
        Assert.Equal(PetState.Empty, result.Item6);
    }

    [Fact]
    public void FocusTask_PersistsAndClearsWhenTaskIsCompletedOrDeleted()
    {
        var result = RunSta(() =>
        {
            var (viewModel, repository, items, settings) = CreateBoard();
            var board = repository.LoadBoard();
            var laneId = board.Lanes[0].Id;
            var startId = board.Stages.First(stage => stage.IsLocked && !stage.IsDone).Id;

            var task = repository.AddTask("盯我", laneId, startId);
            viewModel.Reload();
            viewModel.SetFocusTask(task.Id);
            var focused = (viewModel.FocusTaskId, viewModel.FocusTask?.Title, Stored: settings.Get("bar.pet.focus"));

            var fresh = new BoardViewModel(repository, items, settings);
            var loaded = fresh.FocusTaskId;
            fresh.Reload();
            var loadedTitle = fresh.FocusTask?.Title;

            viewModel.CompleteTask(task.Id);
            var afterComplete = (viewModel.FocusTaskId, viewModel.FocusTask, Stored: settings.Get("bar.pet.focus"));

            var second = repository.AddTask("再盯我", laneId, startId);
            viewModel.Reload();
            viewModel.SetFocusTask(second.Id);
            repository.DeleteTask(second.Id);
            viewModel.Reload();
            var afterDelete = viewModel.FocusTaskId;
            return (focused, loaded, loadedTitle, afterComplete, afterDelete);
        });

        Assert.Equal(result.focused.Item1, result.focused.Item3);
        Assert.Equal("盯我", result.focused.Title);
        Assert.Equal(result.focused.Item1, result.loaded);
        Assert.Equal("盯我", result.loadedTitle);
        Assert.Null(result.afterComplete.Item1);
        Assert.Null(result.afterComplete.Item2);
        Assert.Equal("", result.afterComplete.Stored);
        Assert.Null(result.afterDelete);
    }

    [Fact]
    public void QuipBag_NeverRepeatsUntilTheBagIsEmpty()
    {
        var bag = new QuipBag(new Random(7));
        IReadOnlyList<string> pool = PetQuips.Pool(new DateTime(2026, 12, 27, 10, 0, 0), false);
        var drawn = Enumerable.Range(0, pool.Count * 2 + 3).Select(_ => bag.Next(pool)).ToArray();

        // 第一袋、第二袋各自正好是整个池子的一个排列；交界处也不和上一条相同
        Assert.Equal(pool.OrderBy(text => text, StringComparer.Ordinal), drawn.Take(pool.Count).OrderBy(text => text, StringComparer.Ordinal));
        Assert.Equal(pool.OrderBy(text => text, StringComparer.Ordinal), drawn.Skip(pool.Count).Take(pool.Count).OrderBy(text => text, StringComparer.Ordinal));
        for (var i = 1; i < drawn.Length; i++)
        {
            Assert.NotEqual(drawn[i - 1], drawn[i]);
        }
    }

    [Fact]
    public void QuipBag_SkipsWhatWasAlreadySaidWhenThePoolChanges()
    {
        var bag = new QuipBag(new Random(1));
        string[] morning = ["x1", "x2", "s1"];
        string[] noon = ["x1", "x2", "s2"];

        // 上午说了一条就过了时段：换池子后，已经说过的那条要等整袋抽完才回来
        var said = bag.Next(morning);
        var second = new[] { bag.Next(noon), bag.Next(noon) };
        Assert.DoesNotContain(said, second);
        Assert.NotEqual(second[0], second[1]);
        Assert.All(second, text => Assert.Contains(text, noon));
        Assert.Equal("", new QuipBag().Next([]));
    }

    [Fact]
    public void QuipPool_FollowsTimeSlotAndEmptyState()
    {
        var morning = PetQuips.Pool(new DateTime(2026, 12, 27, 10, 0, 0), false);
        Assert.Contains(PetQuips.Morning[0], morning);
        Assert.Contains(PetQuips.Any[0], morning);
        Assert.DoesNotContain(PetQuips.Night[0], morning);
        Assert.DoesNotContain(PetQuips.Empty[0], morning);
        Assert.Equal(PetQuips.Any.Length + PetQuips.Morning.Length, morning.Count);

        var empty = PetQuips.Pool(new DateTime(2026, 12, 27, 23, 30, 0), true);
        Assert.Contains(PetQuips.Night[0], empty);
        Assert.Contains(PetQuips.Empty[0], empty);
        Assert.Equal(PetQuips.Any.Length + PetQuips.Night.Length + PetQuips.Empty.Length, empty.Count);

        Assert.Equal("night", PetQuips.SlotName(new DateTime(2026, 12, 27, 2, 0, 0)));
        Assert.Equal("深夜", PetQuips.SlotLabel(new DateTime(2026, 12, 27, 2, 0, 0)));
        Assert.Equal("night", PetQuips.SlotName(new DateTime(2026, 12, 27, 4, 59, 0)));
        Assert.Equal("morning", PetQuips.SlotName(new DateTime(2026, 12, 27, 5, 0, 0)));
        Assert.Equal("morning", PetQuips.SlotName(new DateTime(2026, 12, 27, 11, 29, 0)));
        Assert.Equal("noon", PetQuips.SlotName(new DateTime(2026, 12, 27, 11, 30, 0)));
        Assert.Equal("noon", PetQuips.SlotName(new DateTime(2026, 12, 27, 13, 59, 0)));
        Assert.Equal("afternoon", PetQuips.SlotName(new DateTime(2026, 12, 27, 14, 0, 0)));
        Assert.Equal("afternoon", PetQuips.SlotName(new DateTime(2026, 12, 27, 17, 59, 0)));
        Assert.Equal("evening", PetQuips.SlotName(new DateTime(2026, 12, 27, 18, 0, 0)));
        Assert.Equal("evening", PetQuips.SlotName(new DateTime(2026, 12, 27, 22, 59, 0)));
        Assert.Equal("night", PetQuips.SlotName(new DateTime(2026, 12, 27, 23, 0, 0)));
    }

    [Fact]
    public void AlertMemory_SpeaksOncePerTaskUntilItClears()
    {
        var memory = new PetAlertMemory();
        Assert.Equal(new[] { "a", "b" }, memory.Take(["a", "b"]));
        Assert.Empty(memory.Take(["a", "b"]));
        Assert.Equal(new[] { "c" }, memory.Take(["a", "b", "c"]));
        Assert.Empty(memory.Take(["a"]));
        Assert.Equal(new[] { "b" }, memory.Take(["a", "b"]));
    }

    private (BoardViewModel ViewModel, BoardRepository Repository, ItemRepository Items, SettingsRepository Settings) CreateBoard()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var items = new ItemRepository(database);
        var settings = new SettingsRepository(database);
        var viewModel = new BoardViewModel(repository, items, settings);
        viewModel.Reload();
        return (viewModel, repository, items, settings);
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
