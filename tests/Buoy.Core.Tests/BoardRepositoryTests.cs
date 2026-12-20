using System;
using System.IO;
using Buoy.Core;
using Buoy.Data;
using Microsoft.Data.Sqlite;

namespace Buoy.Core.Tests;

public sealed class BoardRepositoryTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-test-{Guid.NewGuid():N}.db");

    [Fact]
    public void Initialize_SeedsDefaultLaneAndStages()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        database.Initialize();

        var board = new BoardRepository(database).LoadBoard();

        Assert.Single(board.Lanes);
        Assert.Equal(4, board.Stages.Count);
        Assert.Equal("待办", board.Stages[0].Name);
        Assert.True(board.Stages[0].IsStart);
        Assert.False(board.Stages[0].RequiresReason);
        Assert.Equal("进行中", board.Stages[1].Name);
        Assert.False(board.Stages[1].IsLocked);
        Assert.False(board.Stages[1].RequiresReason);
        Assert.Equal("阻塞", board.Stages[2].Name);
        Assert.Equal("#FF7A5C", board.Stages[2].Color);
        Assert.True(board.Stages[2].RequiresReason);
        Assert.False(board.Stages[2].IsLocked);
        Assert.False(board.Stages[2].IsDone);
        Assert.Single(board.Stages, stage => stage.Name == "阻塞");
        Assert.Equal("已完成", board.Stages[3].Name);
        Assert.True(board.Stages[3].IsEnd);
        Assert.False(board.Stages[3].RequiresReason);
        Assert.DoesNotContain(board.Stages, stage => stage.RequiresReason && stage.Name != "阻塞");
        Assert.Empty(board.Tasks);
    }

    [Fact]
    public void AddTask_PersistsToDatabase()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();

        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var reloaded = repository.LoadBoard();

        Assert.Single(reloaded.Tasks);
        Assert.Equal(created.Id, reloaded.Tasks[0].Id);
        Assert.Equal("写周报", reloaded.Tasks[0].Title);
    }

    [Fact]
    public void UpdateTask_PersistsEditedFields()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var owner = repository.AddPerson("张三", "#4C8DFF");
        var liSi = repository.AddPerson("李四", "#F5A524");
        var wangWu = repository.AddPerson("王五", "#33D69F");
        var start = new DateTimeOffset(2026, 11, 16, 9, 0, 0, TimeSpan.FromHours(8));
        var end = new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.FromHours(8));

        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写月报",
                66.5,
                "改到周五",
                TaskPriority.High,
                board.Lanes[0].Id,
                board.Stages[0].Id,
                start,
                end,
                owner.Id,
                [liSi.Id, wangWu.Id],
                null));

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal("写月报", task.Title);
        Assert.Equal(66.5, task.Progress);
        Assert.Equal("改到周五", task.Note);
        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.Equal(start, task.StartAt);
        Assert.Equal(end, task.EndAt);
        Assert.Equal(owner.Id, task.OwnerId);
        Assert.Equal("#4C8DFF", task.OwnerColor);
        Assert.Equal("张三", task.Owner);
        Assert.Equal(["李四", "王五"], task.Members);
    }

    [Fact]
    public void UpdateTaskNote_OnlyChangesNote()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        repository.UpdateTaskNote(created.Id, "便签里补充的详情");

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal("写周报", task.Title);
        Assert.Equal("便签里补充的详情", task.Note);
    }

    [Fact]
    public void DeletePerson_ClearsTaskReferencesAndLogs()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var owner = repository.AddPerson("张三", "#4C8DFF");
        var member = repository.AddPerson("李四", "#F5A524");

        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报", 0, null, TaskPriority.Normal,
                board.Lanes[0].Id, board.Stages[0].Id,
                null, null, owner.Id, [member.Id], null));

        var affected = repository.DeletePerson(owner.Id, "张三");

        Assert.Equal(1, affected);
        var task = repository.LoadBoard().Tasks.Single();
        Assert.Null(task.OwnerId);
        Assert.Null(task.Owner);
        Assert.Equal(["李四"], task.Members);
        Assert.Contains("移除人物卡「张三」", repository.LoadTaskLogs(created.Id).Last().Text);
        Assert.DoesNotContain(repository.LoadPersons(), person => person.Id == owner.Id);
    }

    [Fact]
    public void DeletePerson_ClearsArchivedTaskReferencesAndKeepsCompletion()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var doneStage = board.Stages.Single(stage => stage.IsDone);
        var owner = repository.AddPerson("张三", "#4C8DFF");
        var created = repository.AddTask(new TaskEdit(
            "写周报", 0, null, TaskPriority.Normal,
            board.Lanes[0].Id, doneStage.Id,
            null, null, owner.Id, [], null));
        Assert.True(repository.ArchiveTask(created.Id));

        var affected = repository.DeletePerson(owner.Id, "张三");

        Assert.Equal(1, affected);
        var archived = Assert.Single(repository.LoadArchivedTasks());
        Assert.Null(archived.OwnerId);
        Assert.Null(archived.Owner);
        Assert.NotNull(archived.CompletedAt);
        Assert.NotNull(archived.ArchivedAt);
        Assert.Contains(repository.LoadTaskLogs(created.Id), log => log.Text.Contains("移除人物卡「张三」"));
    }

    [Fact]
    public void DeletePerson_ClearsLegacyOwnerText()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var owner = repository.AddPerson("张三", "#4C8DFF");
        var linked = repository.AddTask("迁移过的旧任务", board.Lanes[0].Id, board.Stages[0].Id);
        var legacyOnly = repository.AddTask("只剩旧文本的任务", board.Lanes[0].Id, board.Stages[0].Id);
        repository.UpdateTask(
            linked.Id,
            new TaskEdit(
                "迁移过的旧任务", 0, null, TaskPriority.Normal,
                board.Lanes[0].Id, board.Stages[0].Id,
                null, null, owner.Id, [], null));

        // 模拟旧版本升级后遗留的纯文本负责人列：一条挂人物卡，一条只有旧文本
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                UPDATE tasks SET owner = '张三' WHERE id = $linked;
                UPDATE tasks SET owner = ' 张三 ' WHERE id = $legacyOnly;
                """;
            command.Parameters.AddWithValue("$linked", linked.Id);
            command.Parameters.AddWithValue("$legacyOnly", legacyOnly.Id);
            command.ExecuteNonQuery();
        }

        var before = repository.LoadBoard().Tasks;
        Assert.Equal("张三", before.Single(task => task.Id == linked.Id).Owner);
        Assert.Equal("张三", before.Single(task => task.Id == legacyOnly.Id).Owner!.Trim());

        var affected = repository.DeletePerson(owner.Id, "张三");

        Assert.Equal(2, affected);
        var tasks = repository.LoadBoard().Tasks;
        Assert.Null(tasks.Single(task => task.Id == linked.Id).Owner);
        Assert.Null(tasks.Single(task => task.Id == linked.Id).OwnerId);
        Assert.Null(tasks.Single(task => task.Id == legacyOnly.Id).Owner);
        Assert.Contains(repository.LoadTaskLogs(legacyOnly.Id), log => log.Text.Contains("移除人物卡「张三」"));
    }

    [Fact]
    public void ClearOwner_AlsoClearsLegacyOwnerText()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var owner = repository.AddPerson("张三", "#4C8DFF");
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报", 0, null, TaskPriority.Normal,
                board.Lanes[0].Id, board.Stages[0].Id,
                null, null, owner.Id, [], null));
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE tasks SET owner = '张三' WHERE id = $id";
            command.Parameters.AddWithValue("$id", created.Id);
            command.ExecuteNonQuery();
        }

        // 编辑窗手动清空负责人：旧文本不能再回退成负责人
        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报", 0, null, TaskPriority.Normal,
                board.Lanes[0].Id, board.Stages[0].Id,
                null, null, null, [], null));

        var task = Assert.Single(repository.LoadBoard().Tasks);
        Assert.Null(task.OwnerId);
        Assert.Null(task.Owner);
    }

    [Fact]
    public void Initialize_MigratesLegacyOwnerStringsIntoPersonCards()
    {
        // 造一个带 owner/members 字符串的旧库（无 persons.migrated 标记）
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(database.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                UPDATE tasks SET owner = '张三', members = '李四,王五', owner_id = NULL WHERE id = $id;
                DELETE FROM persons;
                DELETE FROM settings WHERE key = 'persons.migrated';
                """;
            command.Parameters.AddWithValue("$id", created.Id);
            command.ExecuteNonQuery();
        }

        var reopened = new BuoyDatabase(_databasePath);
        reopened.Initialize();
        var migrated = new BoardRepository(reopened).LoadBoard().Tasks.Single();

        Assert.Equal("张三", migrated.Owner);
        Assert.Equal(["李四", "王五"], migrated.Members);
        Assert.NotNull(migrated.OwnerId);
        Assert.Equal(3, new BoardRepository(reopened).LoadPersons().Count);
    }

    [Fact]
    public void UpdateTask_PersistsAndNormalizesTags()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报",
                0,
                null,
                TaskPriority.Normal,
                board.Lanes[0].Id,
                board.Stages[0].Id,
                null,
                null,
                null,
                [],
                null,
                ["视觉", " 视觉 ", "前端,后端"]));

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal(["视觉", "前端", "后端"], task.Tags);

        var logs = repository.LoadTaskLogs(created.Id);
        Assert.Contains(logs, log => log.Text == "标签：无 → 视觉、前端、后端");
    }

    [Fact]
    public void UpdateTask_LogsProgressAndPriorityChanges()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var secondStage = board.Stages.First(stage => !stage.IsDone && stage.Id != board.Stages[0].Id);

        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报",
                40,
                null,
                TaskPriority.Urgent,
                board.Lanes[0].Id,
                board.Stages[0].Id,
                null,
                null,
                null,
                [],
                "客户催了"));

        repository.MoveTask(created.Id, board.Lanes[0].Id, secondStage.Id);

        var logs = repository.LoadTaskLogs(created.Id);
        Assert.Contains(logs, log => log.Text.StartsWith("优先级：普通 → 紧急"));
        Assert.Contains(logs, log => log.Text == "进度：0% → 40%");
        Assert.Contains(logs, log => log.Text == $"泳道：{board.Stages[0].Name} → {secondStage.Name}");
        Assert.Contains(logs, log => log.Text == "客户催了");
    }

    [Fact]
    public void UpdateTask_LogsPeopleAndDateChanges()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var owner = repository.AddPerson("张三", "#4C8DFF");
        var member = repository.AddPerson("李四", "#F5A524");
        var end = new DateTimeOffset(2026, 11, 20, 23, 59, 0, TimeSpan.FromHours(8));

        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报",
                0,
                null,
                TaskPriority.Normal,
                board.Lanes[0].Id,
                board.Stages[0].Id,
                null,
                end,
                owner.Id,
                [member.Id, owner.Id, member.Id],
                null));

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal(["李四"], task.Members);

        var logs = repository.LoadTaskLogs(created.Id);
        Assert.Contains(logs, log => log.Text == "结束：未设 → 11-20");
        Assert.Contains(logs, log => log.Text == "负责人：未指派 → 张三");
        Assert.Contains(logs, log => log.Text == "参与人：无 → 李四");
    }

    [Fact]
    public void UpdateProgress_ClampsAndLogs()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        repository.UpdateProgress(created.Id, 60);
        repository.UpdateProgress(created.Id, 150);

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal(100, task.Progress);
        var logs = repository.LoadTaskLogs(created.Id);
        Assert.Contains(logs, log => log.Text == "进度：0% → 60%");
        Assert.Contains(logs, log => log.Text == "进度：60% → 100%");
    }

    [Fact]
    public void MoveTask_ToDoneStage_CompletesTask()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var doneStage = board.Stages.Single(stage => stage.IsDone);

        repository.MoveTask(created.Id, board.Lanes[0].Id, doneStage.Id);

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal(doneStage.Id, task.StageId);
        Assert.Equal(100, task.Progress);
        Assert.NotNull(task.CompletedAt);
    }

    [Fact]
    public void MoveTask_OutOfDoneStage_ClearsCompletion()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var todoStage = board.Stages.First(stage => !stage.IsDone);
        var doneStage = board.Stages.Single(stage => stage.IsDone);

        repository.MoveTask(created.Id, board.Lanes[0].Id, doneStage.Id);
        repository.MoveTask(created.Id, board.Lanes[0].Id, todoStage.Id);

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal(todoStage.Id, task.StageId);
        Assert.Null(task.CompletedAt);
    }

    [Fact]
    public void RenameLane_UpdatesName()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var lane = repository.LoadBoard().Lanes[0];

        repository.RenameLane(lane.Id, "  产品研发  ");

        Assert.Equal("产品研发", repository.LoadBoard().Lanes[0].Name);
    }

    [Fact]
    public void SaveStages_ReordersAndStoresSettings()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var todo = board.Stages[0];
        var doing = board.Stages[1];
        var blocked = board.Stages.Single(stage => stage.Name == "阻塞");
        var done = board.Stages.Single(stage => stage.IsDone);

        repository.SaveStages(
        [
            new StageDraft(todo.Id, "待办", todo.Color, todo.IsLocked, todo.IsDone),
            new StageDraft(doing.Id, "处理中", "#F5A524", false, false, true),
            new StageDraft(blocked.Id, "阻塞", "#FF7A5C", false, false, true),
            new StageDraft(0, "待验收", "#B07CFF", false, false),
            new StageDraft(done.Id, "已完成", done.Color, done.IsLocked, done.IsDone)
        ]);

        var stages = repository.LoadBoard().Stages;
        Assert.Equal(["待办", "处理中", "阻塞", "待验收", "已完成"], stages.Select(stage => stage.Name));
        Assert.Equal(["#8B97AB", "#F5A524", "#FF7A5C", "#B07CFF", "#33D69F"], stages.Select(stage => stage.Color));
        Assert.True(stages[1].RequiresReason);
        Assert.True(stages[2].RequiresReason);
        Assert.False(stages[3].RequiresReason);
        Assert.True(stages[0].IsStart);
        Assert.True(stages[4].IsEnd);
    }

    [Fact]
    public void SaveStages_RejectsTooManyOrDuplicateNames()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var todo = board.Stages[0];
        var done = board.Stages.Single(stage => stage.IsDone);

        var tooMany = new List<StageDraft> { new(todo.Id, todo.Name, todo.Color, true, false) };
        for (var index = 1; index <= 8; index++)
        {
            tooMany.Add(new StageDraft(0, $"阶段{index}", "#4C8DFF", false, false));
        }

        tooMany.Add(new StageDraft(done.Id, done.Name, done.Color, true, true));
        Assert.Throws<InvalidOperationException>(() => repository.SaveStages(tooMany));

        Assert.Throws<InvalidOperationException>(() => repository.SaveStages(
        [
            new StageDraft(todo.Id, todo.Name, todo.Color, true, false),
            new StageDraft(0, "重复", "#4C8DFF", false, false),
            new StageDraft(0, "重复", "#4C8DFF", false, false),
            new StageDraft(done.Id, done.Name, done.Color, true, true)
        ]));
    }

    [Fact]
    public void MoveTask_IntoReasonStage_StoresReasonAndClearsOnExit()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var lane = board.Lanes[0];
        var todo = board.Stages[0];
        var doing = board.Stages[1];
        var blocked = board.Stages.Single(stage => stage.Name == "阻塞");
        var done = board.Stages.Single(stage => stage.IsDone);
        repository.SaveStages(
        [
            new StageDraft(todo.Id, todo.Name, todo.Color, true, false),
            new StageDraft(doing.Id, doing.Name, doing.Color, false, false),
            new StageDraft(blocked.Id, blocked.Name, blocked.Color, false, false, blocked.RequiresReason),
            new StageDraft(done.Id, done.Name, done.Color, true, true)
        ]);
        var created = repository.AddTask("写周报", lane.Id, doing.Id);

        repository.MoveTask(created.Id, lane.Id, blocked.Id, "等设计确认");

        var task = repository.LoadBoard().Tasks.Single();
        Assert.Equal("等设计确认", task.StageReason);
        var logs = repository.LoadTaskLogs(created.Id);
        Assert.Contains(logs, log => log.Text == "泳道：进行中 → 阻塞" && log.Detail == "等设计确认");

        repository.MoveTask(created.Id, lane.Id, doing.Id);
        Assert.Null(repository.LoadBoard().Tasks.Single().StageReason);

        repository.MoveTask(created.Id, lane.Id, blocked.Id);
        Assert.Equal("等待中", repository.LoadBoard().Tasks.Single().StageReason);
    }

    [Fact]
    public void UpdateTask_IntoReasonStage_UsesChangeNoteAsReason()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var lane = board.Lanes[0];
        var todo = board.Stages[0];
        var doing = board.Stages[1];
        var blocked = board.Stages.Single(stage => stage.Name == "阻塞");
        var done = board.Stages.Single(stage => stage.IsDone);
        repository.SaveStages(
        [
            new StageDraft(todo.Id, todo.Name, todo.Color, true, false),
            new StageDraft(doing.Id, doing.Name, doing.Color, false, false),
            new StageDraft(blocked.Id, blocked.Name, blocked.Color, false, false, blocked.RequiresReason),
            new StageDraft(done.Id, done.Name, done.Color, true, true)
        ]);
        var created = repository.AddTask("写周报", lane.Id, doing.Id);

        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报",
                0,
                null,
                TaskPriority.Normal,
                lane.Id,
                blocked.Id,
                null,
                null,
                null,
                [],
                "客户在等"));

        Assert.Equal("客户在等", repository.LoadBoard().Tasks.Single().StageReason);
        var logs = repository.LoadTaskLogs(created.Id);
        Assert.Contains(logs, log => log.Text == "泳道：进行中 → 阻塞" && log.Detail == "客户在等");
    }

    [Fact]
    public void DeleteStage_MovesTasksToStartAndClearsReason()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var lane = board.Lanes[0];
        var todo = board.Stages[0];
        var doing = board.Stages[1];
        var blocked = board.Stages.Single(stage => stage.Name == "阻塞");
        var done = board.Stages.Single(stage => stage.IsDone);
        repository.SaveStages(
        [
            new StageDraft(todo.Id, todo.Name, todo.Color, true, false),
            new StageDraft(doing.Id, doing.Name, doing.Color, false, false),
            new StageDraft(blocked.Id, blocked.Name, blocked.Color, false, false, blocked.RequiresReason),
            new StageDraft(done.Id, done.Name, done.Color, true, true)
        ]);
        var created = repository.AddTask("写周报", lane.Id, doing.Id);
        repository.MoveTask(created.Id, lane.Id, blocked.Id, "等接口");

        repository.SaveStages(
            repository.LoadBoard().Stages
                .Select(stage => new StageDraft(
                    stage.Id,
                    stage.Name,
                    stage.Color,
                    stage.IsLocked,
                    stage.IsDone,
                    stage.RequiresReason,
                    stage.Name == "阻塞"))
                .ToList());

        var reloaded = repository.LoadBoard();
        var task = reloaded.Tasks.Single();
        Assert.Equal(reloaded.Stages[0].Id, task.StageId);
        Assert.Null(task.StageReason);
        Assert.Contains(repository.LoadTaskLogs(created.Id), log => log.Text.Contains("泳道「阻塞」已删除"));
    }

    [Fact]
    public void Initialize_MigratesLegacySchema()
    {
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE lanes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    color TEXT NOT NULL DEFAULT '#4C8DFF',
                    sort_order INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE stages (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    is_done INTEGER NOT NULL DEFAULT 0,
                    max_concurrent INTEGER
                );
                CREATE TABLE tasks (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    lane_id INTEGER NOT NULL,
                    stage_id INTEGER NOT NULL,
                    progress REAL NOT NULL DEFAULT 0,
                    planned_qty REAL NOT NULL DEFAULT 0,
                    done_qty REAL NOT NULL DEFAULT 0,
                    note TEXT,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL,
                    due_at TEXT,
                    completed_at TEXT,
                    sort_order INTEGER NOT NULL DEFAULT 0
                );
                INSERT INTO lanes (name, sort_order) VALUES ('默认泳道', 1);
                INSERT INTO stages (name, sort_order, is_done) VALUES ('待办', 1, 0), ('已完成', 2, 1);
                INSERT INTO tasks (id, title, lane_id, stage_id, progress, planned_qty, done_qty,
                                   created_at, updated_at, due_at, sort_order)
                VALUES ('legacy1', '旧任务', 1, 1, 40, 10, 4,
                        '2026-11-01T00:00:00.0000000+00:00', '2026-11-01T00:00:00.0000000+00:00',
                        '2026-11-20T15:59:00.0000000+00:00', 1);
                """;
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();

        var task = new BoardRepository(database).LoadBoard().Tasks.Single();
        Assert.Equal("legacy1", task.Id);
        Assert.Equal("旧任务", task.Title);
        Assert.Equal(40, task.Progress);
        Assert.Equal(TaskPriority.Normal, task.Priority);
        Assert.NotNull(task.EndAt);
        Assert.Equal(20, task.EndAt.Value.ToUniversalTime().Day);
        Assert.Null(task.StartAt);
        Assert.Null(task.Owner);
        Assert.Empty(task.Members);

        using var verify = database.OpenConnection();
        var columns = new List<string>();
        using (var check = verify.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(tasks)";
            using var reader = check.ExecuteReader();
            while (reader.Read())
            {
                columns.Add(reader.GetString(1));
            }
        }

        Assert.DoesNotContain("planned_qty", columns);
        Assert.DoesNotContain("done_qty", columns);
        Assert.DoesNotContain("due_at", columns);
        Assert.Contains("end_at", columns);
        Assert.Contains("start_at", columns);
        Assert.Contains("owner", columns);
        Assert.Contains("members", columns);
        Assert.Contains("reason", columns);

        var stageColumns = new List<string>();
        using (var stageCheck = verify.CreateCommand())
        {
            stageCheck.CommandText = "PRAGMA table_info(stages)";
            using var stageReader = stageCheck.ExecuteReader();
            while (stageReader.Read())
            {
                stageColumns.Add(stageReader.GetString(1));
            }
        }

        Assert.DoesNotContain("max_concurrent", stageColumns);
        Assert.Contains("requires_reason", stageColumns);
    }

    [Fact]
    public void PersonProfile_RoundTripsAndClearsOptionalFields()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);

        var created = repository.AddPerson(new PersonEdit(
            "张三", "#4C8DFF", "产品经理", "产品部", "13800001111", "zhang@example.com", "负责看板", "avatar.png"));

        var loaded = repository.LoadPersons().Single(person => person.Id == created.Id);
        Assert.Equal("产品经理", loaded.Title);
        Assert.Equal("产品部", loaded.Department);
        Assert.Equal("13800001111", loaded.Phone);
        Assert.Equal("zhang@example.com", loaded.Email);
        Assert.Equal("负责看板", loaded.Note);
        Assert.Equal("avatar.png", loaded.AvatarPath);

        repository.UpdatePerson(created.Id, new PersonEdit("张三", "#4C8DFF"));

        var cleared = repository.LoadPersons().Single(person => person.Id == created.Id);
        Assert.Null(cleared.Title);
        Assert.Null(cleared.Department);
        Assert.Null(cleared.Phone);
        Assert.Null(cleared.Email);
        Assert.Null(cleared.Note);
        Assert.Null(cleared.AvatarPath);
    }

    [Fact]
    public void Initialize_AddsPersonProfileColumnsToLegacyTable()
    {
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE persons (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    color TEXT NOT NULL DEFAULT '#4C8DFF',
                    note TEXT,
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                INSERT INTO persons (id, name, color, note, sort_order, created_at, updated_at)
                VALUES ('legacy-person', '老张', '#4C8DFF', '旧备注', 1,
                        '2026-01-01T00:00:00+08:00', '2026-01-01T00:00:00+08:00');
                """;
            command.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);

        var person = repository.LoadPersons().Single(item => item.Id == "legacy-person");
        Assert.Equal("老张", person.Name);
        Assert.Equal("旧备注", person.Note);
        Assert.Null(person.Title);
        Assert.Null(person.AvatarPath);

        repository.UpdatePerson(person.Id, new PersonEdit(
            "老张", "#4C8DFF", "主管", "运营部", "010-88886666", "laozhang@example.com", "旧备注", "legacy.png"));

        var updated = repository.LoadPersons().Single(item => item.Id == "legacy-person");
        Assert.Equal("主管", updated.Title);
        Assert.Equal("运营部", updated.Department);
        Assert.Equal("legacy.png", updated.AvatarPath);
    }

    [Fact]
    public void Attachments_AddLoadDelete_WithLogs()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var task = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        var first = repository.AddTaskAttachment(task.Id, "需求.docx", @"C:\资料\需求.docx", 2048);
        var second = repository.AddTaskAttachment(task.Id, "截图.png", @"D:\图片\截图.png", 4096);

        var attachments = repository.LoadTaskAttachments(task.Id);
        Assert.Equal([first.Id, second.Id], attachments.Select(item => item.Id));
        Assert.Equal("需求.docx", attachments[0].FileName);
        Assert.Equal(@"C:\资料\需求.docx", attachments[0].FilePath);
        Assert.Equal(4096, attachments[1].Size);
        Assert.Contains(repository.LoadTaskLogs(task.Id), log => log.Text == "附件：添加「需求.docx」");

        repository.DeleteTaskAttachment(first);

        var remaining = repository.LoadTaskAttachments(task.Id);
        Assert.Single(remaining);
        Assert.Equal(second.Id, remaining[0].Id);
        Assert.Contains(repository.LoadTaskLogs(task.Id), log => log.Text == "附件：移除「需求.docx」");
    }

    [Fact]
    public void Attachments_StoreFolderLink()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var task = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        repository.AddTaskAttachment(task.Id, "资料", @"D:\资料", 0, isFolder: true);
        repository.AddTaskAttachment(task.Id, "需求.docx", @"C:\资料\需求.docx", 2048);

        var attachments = repository.LoadTaskAttachments(task.Id);
        Assert.True(attachments[0].IsFolder);
        Assert.Equal(@"D:\资料", attachments[0].FilePath);
        Assert.False(attachments[1].IsFolder);
    }

    [Fact]
    public void DeleteTask_CascadesAttachments()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var task = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        repository.AddTaskAttachment(task.Id, "需求.docx", @"C:\资料\需求.docx", 2048);

        repository.DeleteTask(task.Id);

        Assert.Empty(repository.LoadTaskAttachments(task.Id));
    }

    [Fact]
    public void Attachments_MigrateLegacyStoredNameToFilePath()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var task = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        // 还原旧版“复制副本”表结构，模拟升级前的数据。
        using (var connection = database.OpenConnection())
        {
            using var rebuild = connection.CreateCommand();
            rebuild.CommandText =
                """
                DROP TABLE task_attachments;
                CREATE TABLE task_attachments (
                    id TEXT PRIMARY KEY,
                    task_id TEXT NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
                    file_name TEXT NOT NULL,
                    stored_name TEXT NOT NULL,
                    size INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL
                );
                """;
            rebuild.ExecuteNonQuery();

            using var insert = connection.CreateCommand();
            insert.CommandText =
                """
                INSERT INTO task_attachments (id, task_id, file_name, stored_name, size, created_at)
                VALUES ('legacy-1', $task, '旧文件.txt', 'copy.txt', 1234, '2026-01-01T00:00:00.0000000+00:00')
                """;
            insert.Parameters.AddWithValue("$task", task.Id);
            insert.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var reopened = new BuoyDatabase(_databasePath);
        reopened.Initialize();

        var migrated = new BoardRepository(reopened).LoadTaskAttachments(task.Id).Single();
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Buoy",
            "attachments",
            task.Id,
            "copy.txt");
        Assert.Equal(expected, migrated.FilePath);
        Assert.Equal("旧文件.txt", migrated.FileName);
        Assert.Equal(1234, migrated.Size);
    }

    [Fact]
    public void AddTask_FromEdit_PersistsDetailFields()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var owner = repository.AddPerson("张三", "#4C8DFF");
        var member = repository.AddPerson("李四", "#F5A524");
        var start = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.FromHours(8));
        var end = new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.FromHours(8));

        var created = repository.AddTask(new TaskEdit(
            Title: "泳道里直接建任务",
            Progress: 40,
            Note: "从任务详情创建",
            Priority: TaskPriority.High,
            LaneId: board.Lanes[0].Id,
            StageId: board.Stages[1].Id,
            StartAt: start,
            EndAt: end,
            OwnerId: owner.Id,
            MemberIds: [member.Id],
            ChangeNote: null,
            Tags: ["前端", "本周"],
            CardColor: "#33D69F"));

        var task = repository.LoadBoard().Tasks.Single(item => item.Id == created.Id);
        Assert.Equal("泳道里直接建任务", task.Title);
        Assert.Equal(40, task.Progress, 3);
        Assert.Equal("从任务详情创建", task.Note);
        Assert.Equal(TaskPriority.High, task.Priority);
        Assert.Equal(board.Stages[1].Id, task.StageId);
        Assert.Equal(start, task.StartAt);
        Assert.Equal(end, task.EndAt);
        Assert.Equal(owner.Id, task.OwnerId);
        Assert.Equal([member.Id], task.MemberIds);
        Assert.Equal(["前端", "本周"], task.Tags);
        Assert.Equal("#33D69F", task.CardColor);
        Assert.Contains(repository.LoadTaskLogs(task.Id), log => log.Text == "创建任务");
    }

    [Fact]
    public void AddTask_FromEdit_RejectsBlankTitle()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();

        Assert.Throws<ArgumentException>(() => repository.AddTask(new TaskEdit(
            Title: "   ",
            Progress: 0,
            Note: null,
            Priority: TaskPriority.Normal,
            LaneId: board.Lanes[0].Id,
            StageId: board.Stages[0].Id,
            StartAt: null,
            EndAt: null,
            OwnerId: null,
            MemberIds: [],
            ChangeNote: null)));

        Assert.Empty(repository.LoadBoard().Tasks);
    }

    [Fact]
    public void ArchiveTask_MovesCompletedTaskOutOfBoard()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);
        var doneStage = board.Stages.Single(stage => stage.IsDone);
        repository.MoveTask(created.Id, board.Lanes[0].Id, doneStage.Id);

        Assert.True(repository.ArchiveTask(created.Id));

        Assert.Empty(repository.LoadBoard().Tasks);
        var archived = Assert.Single(repository.LoadArchivedTasks());
        Assert.Equal(created.Id, archived.Id);
        Assert.NotNull(archived.ArchivedAt);
        Assert.NotNull(archived.CompletedAt);

        // 归档不是删除：详情与流程记录仍可取回
        var detail = repository.LoadTask(created.Id);
        Assert.NotNull(detail);
        Assert.NotNull(detail!.ArchivedAt);
        Assert.Contains(repository.LoadTaskLogs(created.Id), log => log.Text == "归档任务");

        // 重复归档返回 false
        Assert.False(repository.ArchiveTask(created.Id));
    }

    [Fact]
    public void ArchiveTask_RejectsUnfinishedTask()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var created = repository.AddTask("写周报", board.Lanes[0].Id, board.Stages[0].Id);

        Assert.False(repository.ArchiveTask(created.Id));
        Assert.Single(repository.LoadBoard().Tasks);
        Assert.Empty(repository.LoadArchivedTasks());
    }

    [Fact]
    public void ArchiveCompletedTasks_ArchivesOnlyDoneTasks()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var doneStage = board.Stages.Single(stage => stage.IsDone);
        var open = repository.AddTask("进行中", board.Lanes[0].Id, board.Stages[0].Id);
        var first = repository.AddTask("已完成一", board.Lanes[0].Id, doneStage.Id);
        var second = repository.AddTask("已完成二", board.Lanes[0].Id, doneStage.Id);

        var count = repository.ArchiveCompletedTasks();

        Assert.Equal(2, count);
        var remaining = repository.LoadBoard().Tasks;
        Assert.Equal(open.Id, Assert.Single(remaining).Id);
        var archived = repository.LoadArchivedTasks().Select(task => task.Id).OrderBy(id => id).ToList();
        Assert.Equal(new[] { first.Id, second.Id }.OrderBy(id => id), archived);
        Assert.Equal(0, repository.ArchiveCompletedTasks());
    }

    [Fact]
    public void RestoreTask_ReturnsArchivedTaskToBoard()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var doneStage = board.Stages.Single(stage => stage.IsDone);
        var created = repository.AddTask("写周报", board.Lanes[0].Id, doneStage.Id);
        repository.ArchiveTask(created.Id);

        Assert.True(repository.RestoreTask(created.Id));

        var restored = Assert.Single(repository.LoadBoard().Tasks);
        Assert.Equal(created.Id, restored.Id);
        Assert.Null(restored.ArchivedAt);
        Assert.Empty(repository.LoadArchivedTasks());
        Assert.Contains(repository.LoadTaskLogs(created.Id), log => log.Text == "从归档恢复");

        // 未归档任务无法再恢复
        Assert.False(repository.RestoreTask(created.Id));
    }

    [Fact]
    public void UpdateArchivedTask_IntoOpenStage_AutoRestores()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);
        var board = repository.LoadBoard();
        var todoStage = board.Stages.First(stage => !stage.IsDone);
        var doneStage = board.Stages.Single(stage => stage.IsDone);
        var created = repository.AddTask("写周报", board.Lanes[0].Id, doneStage.Id);
        repository.ArchiveTask(created.Id);

        repository.UpdateTask(
            created.Id,
            new TaskEdit(
                "写周报",
                40,
                null,
                TaskPriority.Normal,
                board.Lanes[0].Id,
                todoStage.Id,
                null,
                null,
                null,
                [],
                null));

        var task = Assert.Single(repository.LoadBoard().Tasks);
        Assert.Equal(created.Id, task.Id);
        Assert.Null(task.ArchivedAt);
        Assert.Null(task.CompletedAt);
        Assert.Empty(repository.LoadArchivedTasks());
    }

    [Fact]
    public void Initialize_UpgradesOldestSchemaWithOwnerStrings()
    {
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText =
                """
                CREATE TABLE lanes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    color TEXT NOT NULL DEFAULT '#4C8DFF',
                    sort_order INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE stages (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    color TEXT NOT NULL DEFAULT '#4C8DFF',
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    is_done INTEGER NOT NULL DEFAULT 0,
                    is_locked INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE tasks (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    lane_id INTEGER NOT NULL REFERENCES lanes(id),
                    stage_id INTEGER NOT NULL REFERENCES stages(id),
                    progress REAL NOT NULL DEFAULT 0,
                    note TEXT,
                    priority INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL,
                    start_at TEXT,
                    end_at TEXT,
                    owner TEXT,
                    members TEXT,
                    completed_at TEXT,
                    sort_order INTEGER NOT NULL DEFAULT 0
                );
                CREATE TABLE task_logs (
                    id TEXT PRIMARY KEY,
                    task_id TEXT NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
                    occurred_at TEXT NOT NULL,
                    kind TEXT NOT NULL DEFAULT 'note',
                    text TEXT NOT NULL,
                    detail TEXT
                );
                CREATE TABLE settings (
                    key TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                CREATE INDEX ix_tasks_lane_stage ON tasks(lane_id, stage_id);
                CREATE INDEX ix_task_logs_task ON task_logs(task_id, occurred_at);

                INSERT INTO lanes (name, color, sort_order) VALUES ('默认泳道', '#4C8DFF', 1);
                INSERT INTO stages (name, color, sort_order, is_done, is_locked) VALUES
                    ('待办', '#8B97AB', 1, 0, 1),
                    ('已完成', '#33D69F', 2, 1, 1);
                INSERT INTO tasks (id, title, lane_id, stage_id, progress, note, priority,
                                   created_at, updated_at, owner, members, completed_at, sort_order)
                VALUES ('t1', '旧任务', 1, 1, 40, '旧备注', 0,
                        '2026-11-20T00:00:00.0000000+00:00', '2026-11-20T00:00:00.0000000+00:00',
                        '张三', '李四,王五', NULL, 1);
                INSERT INTO task_logs (id, task_id, occurred_at, kind, text, detail)
                VALUES ('l1', 't1', '2026-11-20T00:00:00.0000000+00:00', 'note', '创建任务', NULL);
                """;
            create.ExecuteNonQuery();
        }

        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new BoardRepository(database);

        var task = Assert.Single(repository.LoadBoard().Tasks);
        Assert.Equal("旧任务", task.Title);
        Assert.Equal("张三", task.Owner);
        Assert.Equal(["李四", "王五"], task.Members);
        Assert.Equal("创建任务", Assert.Single(repository.LoadTaskLogs("t1")).Text);
        Assert.Equal(["张三", "李四", "王五"], repository.LoadPersons().Select(person => person.Name));

        // 迁移标记丢失时重跑：不重复建卡，也不能把 members 的 JSON 当姓名拆开
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var reset = connection.CreateCommand();
            reset.CommandText =
                """
                DELETE FROM settings WHERE key = 'persons.migrated';
                UPDATE tasks SET owner_id = NULL;
                """;
            reset.ExecuteNonQuery();
        }

        new BuoyDatabase(_databasePath).Initialize();
        Assert.Equal(["张三", "李四", "王五"], repository.LoadPersons().Select(person => person.Name));
        var rerun = Assert.Single(repository.LoadBoard().Tasks);
        Assert.Equal("张三", rerun.Owner);
        Assert.Equal(["李四", "王五"], rerun.Members);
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