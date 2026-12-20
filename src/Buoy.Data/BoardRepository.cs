using System.Globalization;
using System.Text.Json;
using Buoy.Core;
using Microsoft.Data.Sqlite;

namespace Buoy.Data;

public sealed class BoardRepository(BuoyDatabase database)
{
    public Board LoadBoard()
    {
        using var connection = database.OpenConnection();
        return new Board
        {
            Lanes = LoadLanes(connection),
            Stages = LoadStages(connection),
            // 归档任务是“移出看板”而不是删除，活动视图只加载未归档任务
            Tasks = LoadTasks(connection, "WHERE t.archived_at IS NULL")
        };
    }

    /// <summary>归档列表，按归档时间倒序；仍然保留分组/泳道/负责人等全部信息。</summary>
    public IReadOnlyList<TaskItem> LoadArchivedTasks()
    {
        using var connection = database.OpenConnection();
        return LoadTasks(connection, "WHERE t.archived_at IS NOT NULL", null, "t.archived_at DESC");
    }

    /// <summary>按 id 取单个任务（包含已归档），供详情窗口与日志跳转使用。</summary>
    public TaskItem? LoadTask(string taskId)
    {
        using var connection = database.OpenConnection();
        return LoadTasks(
                connection,
                "WHERE t.id = $task",
                command => command.Parameters.AddWithValue("$task", taskId),
                null)
            .FirstOrDefault();
    }

    public TaskItem AddTask(
        string title,
        long laneId,
        long stageId,
        TaskPriority priority = TaskPriority.Normal,
        DateTimeOffset? endAt = null,
        string? sourceLog = null)
    {
        var now = DateTimeOffset.UtcNow;
        var task = new TaskItem
        {
            Id = Guid.NewGuid().ToString("N"),
            Title = title,
            LaneId = laneId,
            StageId = stageId,
            Priority = priority,
            EndAt = endAt,
            CreatedAt = now,
            UpdatedAt = now
        };

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO tasks
                    (id, title, lane_id, stage_id, progress, note, priority,
                     created_at, updated_at, end_at, sort_order)
                VALUES
                    ($id, $title, $lane, $stage, 0, NULL, $priority,
                     $created, $updated, $end,
                     (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM tasks))
                """;
            command.Parameters.AddWithValue("$id", task.Id);
            command.Parameters.AddWithValue("$title", task.Title);
            command.Parameters.AddWithValue("$lane", task.LaneId);
            command.Parameters.AddWithValue("$stage", task.StageId);
            command.Parameters.AddWithValue("$priority", (int)task.Priority);
            command.Parameters.AddWithValue("$created", FormatTime(task.CreatedAt));
            command.Parameters.AddWithValue("$updated", FormatTime(task.UpdatedAt));
            command.Parameters.AddWithValue("$end", task.EndAt is null ? DBNull.Value : FormatTime(task.EndAt.Value));
            command.ExecuteNonQuery();
        }

        InsertLog(connection, transaction, task.Id, TaskLogKind.Created, sourceLog ?? "创建任务", null);
        transaction.Commit();
        return task;
    }

    /// <summary>
    /// 按任务详情的完整表单一次性创建任务（泳道里“添加任务”走这条路径）。
    /// </summary>
    public TaskItem AddTask(TaskEdit edit, string? sourceLog = null)
    {
        var title = (edit.Title ?? string.Empty).Trim();
        if (title.Length == 0)
        {
            throw new ArgumentException("任务主题不能为空。", nameof(edit));
        }

        var now = DateTimeOffset.UtcNow;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        var stage = ReadStage(connection, transaction, edit.StageId);
        var ownerId = string.IsNullOrWhiteSpace(edit.OwnerId) ? null : edit.OwnerId.Trim();
        var memberIds = edit.MemberIds
            .Where(id => id != ownerId)
            .Distinct()
            .ToList();
        var membersJson = memberIds.Count == 0 ? null : JsonSerializer.Serialize(memberIds);
        var tags = TaskTags.Normalize(edit.Tags);
        var tagsText = string.Join(",", tags);
        var cardColor = NormalizeCardColor(edit.CardColor);
        var note = string.IsNullOrWhiteSpace(edit.Note) ? null : edit.Note.Trim();
        var progress = stage.IsDone ? 100 : Math.Clamp(edit.Progress, 0, 100);
        var reason = stage.RequiresReason ? "等待中" : null;
        var id = Guid.NewGuid().ToString("N");

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO tasks
                    (id, title, lane_id, stage_id, progress, note, priority,
                     created_at, updated_at, start_at, end_at, owner_id, members,
                     tags, reason, card_color, completed_at, sort_order)
                VALUES
                    ($id, $title, $lane, $stage, $progress, $note, $priority,
                     $created, $updated, $start, $end, $ownerId, $members,
                     $tags, $reason, $cardColor, $completed,
                     (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM tasks))
                """;
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$lane", edit.LaneId);
            command.Parameters.AddWithValue("$stage", edit.StageId);
            command.Parameters.AddWithValue("$progress", progress);
            command.Parameters.AddWithValue("$note", (object?)note ?? DBNull.Value);
            command.Parameters.AddWithValue("$priority", (int)edit.Priority);
            command.Parameters.AddWithValue("$created", FormatTime(now));
            command.Parameters.AddWithValue("$updated", FormatTime(now));
            command.Parameters.AddWithValue("$start", edit.StartAt is null ? DBNull.Value : FormatTime(edit.StartAt.Value));
            command.Parameters.AddWithValue("$end", edit.EndAt is null ? DBNull.Value : FormatTime(edit.EndAt.Value));
            command.Parameters.AddWithValue("$ownerId", (object?)ownerId ?? DBNull.Value);
            command.Parameters.AddWithValue("$members", (object?)membersJson ?? DBNull.Value);
            command.Parameters.AddWithValue("$tags", tags.Count == 0 ? DBNull.Value : tagsText);
            command.Parameters.AddWithValue("$reason", reason is null ? DBNull.Value : reason);
            command.Parameters.AddWithValue("$cardColor", cardColor is null ? DBNull.Value : cardColor);
            command.Parameters.AddWithValue("$completed", stage.IsDone ? FormatTime(now) : DBNull.Value);
            command.ExecuteNonQuery();
        }

        InsertLog(connection, transaction, id, TaskLogKind.Created, sourceLog ?? "创建任务", null);
        transaction.Commit();

        return new TaskItem
        {
            Id = id,
            Title = title,
            LaneId = edit.LaneId,
            StageId = edit.StageId,
            Progress = progress,
            Note = note,
            Priority = edit.Priority,
            CreatedAt = now,
            UpdatedAt = now,
            StartAt = edit.StartAt,
            EndAt = edit.EndAt,
            OwnerId = ownerId,
            MemberIds = memberIds,
            Tags = tags,
            CardColor = cardColor,
            CompletedAt = stage.IsDone ? now : null,
            StageReason = reason
        };
    }

    public void UpdateTask(string taskId, TaskEdit edit)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        var current = ReadState(connection, transaction, taskId);
        if (current is null)
        {
            return;
        }

        var laneChanged = current.Value.LaneId != edit.LaneId;
        var stageChanged = current.Value.StageId != edit.StageId;
        var priorityChanged = current.Value.Priority != edit.Priority;
        var startChanged = !SameDay(current.Value.StartAt, edit.StartAt);
        var endChanged = !SameDay(current.Value.EndAt, edit.EndAt);
        var ownerId = edit.OwnerId;
        var memberIds = edit.MemberIds
            .Where(id => id != ownerId)
            .Distinct()
            .ToList();
        var membersJson = memberIds.Count == 0 ? null : JsonSerializer.Serialize(memberIds);
        var ownerIdChanged = current.Value.OwnerId != ownerId;
        var membersChanged = current.Value.MembersJson != membersJson;
        var personNames = LoadPersonNames(connection, transaction);
        string PersonName(string? id) =>
            id is null ? "未指派" : personNames.TryGetValue(id, out var name) ? name : "已移除";
        string MembersText(IReadOnlyList<string> ids) =>
            ids.Count == 0 ? "无" : string.Join("、", ids.Select(PersonName));
        var tags = TaskTags.Normalize(edit.Tags);
        var tagsText = string.Join(",", tags);
        var tagsChanged = current.Value.TagsText != tagsText;
        var cardColor = NormalizeCardColor(edit.CardColor);

        var target = ReadStage(connection, transaction, edit.StageId);
        var laneName = laneChanged ? ReadLaneName(connection, transaction, edit.LaneId) : current.Value.LaneName;
        var targetStageName = stageChanged ? target.Name : current.Value.StageName;
        var done = target.IsDone;
        // 有子任务时进度只由子任务派生，忽略表单里可能过期的滑杆值
        var derivedProgress = done ? null : DeriveSubtaskProgress(connection, transaction, taskId);
        var progress = done ? 100 : (derivedProgress ?? Math.Clamp(edit.Progress, 0, 100));
        var progressChanged = !stageChanged && Math.Abs(current.Value.Progress - progress) > 0.0001;
        var now = DateTimeOffset.UtcNow;
        var changeNote = string.IsNullOrWhiteSpace(edit.ChangeNote) ? null : edit.ChangeNote.Trim();
        var reason = target.RequiresReason
            ? (stageChanged ? changeNote ?? "等待中" : current.Value.StageReason ?? "等待中")
            : null;

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            // owner 是人物卡之前遗留的纯文本列；保存时一并清空，避免负责人清空后回退显示旧名字
            command.CommandText =
                """
                UPDATE tasks
                SET title = $title,
                    lane_id = $lane,
                    stage_id = $stage,
                    progress = $progress,
                    note = $note,
                    priority = $priority,
                    start_at = $start,
                    end_at = $end,
                    owner_id = $ownerId,
                    owner = NULL,
                    members = $members,
                    tags = $tags,
                    reason = $reason,
                    card_color = $cardColor,
                    updated_at = $updated,
                    completed_at = CASE WHEN $isDone = 1 THEN COALESCE(completed_at, $updated) ELSE NULL END,
                    archived_at = CASE WHEN $isDone = 1 THEN archived_at ELSE NULL END
                WHERE id = $id
                """;
            command.Parameters.AddWithValue("$title", edit.Title.Trim());
            command.Parameters.AddWithValue("$lane", edit.LaneId);
            command.Parameters.AddWithValue("$stage", edit.StageId);
            command.Parameters.AddWithValue("$progress", progress);
            command.Parameters.AddWithValue("$note", NullIfBlank(edit.Note));
            command.Parameters.AddWithValue("$priority", (int)edit.Priority);
            command.Parameters.AddWithValue("$start", edit.StartAt is null ? DBNull.Value : FormatTime(edit.StartAt.Value));
            command.Parameters.AddWithValue("$end", edit.EndAt is null ? DBNull.Value : FormatTime(edit.EndAt.Value));
            command.Parameters.AddWithValue("$ownerId", (object?)ownerId ?? DBNull.Value);
            command.Parameters.AddWithValue("$members", (object?)membersJson ?? DBNull.Value);
            command.Parameters.AddWithValue("$tags", tags.Count == 0 ? DBNull.Value : tagsText);
            command.Parameters.AddWithValue("$reason", reason is null ? DBNull.Value : reason);
            command.Parameters.AddWithValue("$cardColor", cardColor is null ? DBNull.Value : cardColor);
            command.Parameters.AddWithValue("$updated", FormatTime(now));
            command.Parameters.AddWithValue("$isDone", done ? 1 : 0);
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }

        if (done)
        {
            CompleteAllSubtasks(connection, transaction, taskId, now);
        }

        if (laneChanged)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Stage,
                $"分组：{current.Value.LaneName} → {laneName}", stageChanged ? null : changeNote);
            changeNote = null;
        }

        if (stageChanged)
        {
            InsertLog(connection, transaction, taskId, done ? TaskLogKind.Done : TaskLogKind.Stage,
                $"泳道：{current.Value.StageName} → {targetStageName}", reason ?? changeNote);
            changeNote = null;
        }

        if (progressChanged)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note,
                $"进度：{FormatPct(current.Value.Progress)} → {FormatPct(progress)}", null);
        }

        if (priorityChanged)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note,
                $"优先级：{TaskPriorityInfo.Label(current.Value.Priority)} → {TaskPriorityInfo.Label(edit.Priority)}", null);
        }

        if (startChanged)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note,
                $"开始：{FormatDueShort(current.Value.StartAt)} → {FormatDueShort(edit.StartAt)}", null);
        }

        if (endChanged)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note,
                $"结束：{FormatDueShort(current.Value.EndAt)} → {FormatDueShort(edit.EndAt)}", null);
        }

        if (ownerIdChanged)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note,
                $"负责人：{PersonName(current.Value.OwnerId)} → {PersonName(ownerId)}", null);
        }

        if (membersChanged)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note,
                $"参与人：{MembersText(current.Value.MemberIds)} → {MembersText(memberIds)}", null);
        }

        if (tagsChanged)
        {
            var before = current.Value.TagsText.Length == 0 ? "无" : current.Value.TagsText.Replace(",", "、");
            var after = tags.Count == 0 ? "无" : string.Join("、", tags);
            InsertLog(connection, transaction, taskId, TaskLogKind.Note, $"标签：{before} → {after}", null);
        }

        if (changeNote is not null)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note, changeNote, null);
        }

        transaction.Commit();
    }

    public void UpdateTaskNote(string taskId, string? note)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE tasks
            SET note = $note, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$note", NullIfBlank(note));
        command.Parameters.AddWithValue("$updated", FormatTime(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$id", taskId);
        command.ExecuteNonQuery();
    }

    public void UpdateProgress(string taskId, double progress, string? note = null)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        var current = ReadState(connection, transaction, taskId);
        if (current is null)
        {
            return;
        }

        // 有子任务时进度由子任务派生，卡片上也不可拖动，这里不再接受手动覆盖
        if (DeriveSubtaskProgress(connection, transaction, taskId) is not null)
        {
            return;
        }

        var next = Math.Clamp(progress, 0, 100);
        if (Math.Abs(current.Value.Progress - next) < 0.0001)
        {
            return;
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE tasks
                SET progress = $progress, updated_at = $updated
                WHERE id = $id
                """;
            command.Parameters.AddWithValue("$progress", next);
            command.Parameters.AddWithValue("$updated", FormatTime(DateTimeOffset.UtcNow));
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }

        InsertLog(connection, transaction, taskId, TaskLogKind.Note,
            $"进度：{FormatPct(current.Value.Progress)} → {FormatPct(next)}",
            string.IsNullOrWhiteSpace(note) ? null : note.Trim());
        transaction.Commit();
    }

    public void MoveTask(string taskId, long laneId, long stageId, string? reason = null)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        var current = ReadState(connection, transaction, taskId);
        if (current is null || (current.Value.LaneId == laneId && current.Value.StageId == stageId))
        {
            return;
        }

        var target = ReadStage(connection, transaction, stageId);
        var laneName = ReadLaneName(connection, transaction, laneId);
        var now = DateTimeOffset.UtcNow;
        var nextReason = target.RequiresReason
            ? (string.IsNullOrWhiteSpace(reason) ? "等待中" : reason.Trim())
            : null;

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE tasks
                SET lane_id = $lane,
                    stage_id = $stage,
                    progress = CASE WHEN $done = 1 THEN 100 ELSE progress END,
                    reason = $reason,
                    updated_at = $updated,
                    completed_at = CASE WHEN $done = 1 THEN COALESCE(completed_at, $updated) ELSE NULL END
                WHERE id = $id
                """;
            command.Parameters.AddWithValue("$lane", laneId);
            command.Parameters.AddWithValue("$stage", stageId);
            command.Parameters.AddWithValue("$done", target.IsDone ? 1 : 0);
            command.Parameters.AddWithValue("$reason", nextReason is null ? DBNull.Value : nextReason);
            command.Parameters.AddWithValue("$updated", FormatTime(now));
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }

        if (target.IsDone)
        {
            CompleteAllSubtasks(connection, transaction, taskId, now);
        }

        if (current.Value.LaneId != laneId)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Stage,
                $"分组：{current.Value.LaneName} → {laneName}", null);
        }

        if (current.Value.StageId != stageId)
        {
            InsertLog(connection, transaction, taskId, target.IsDone ? TaskLogKind.Done : TaskLogKind.Stage,
                $"泳道：{current.Value.StageName} → {target.Name}", nextReason);
        }

        transaction.Commit();
    }

    public void RenameLane(long laneId, string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            return;
        }

        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE lanes SET name = $name WHERE id = $id";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$id", laneId);
        command.ExecuteNonQuery();
    }

    public void AddTaskLog(string taskId, string text, string kind = TaskLogKind.Note)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        InsertLog(connection, transaction, taskId, kind, text, null);
        transaction.Commit();
    }

    public void DeleteTask(string taskId)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM subtasks WHERE task_id = $id";
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM tasks WHERE id = $id";
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public SubtaskItem? AddSubtask(string taskId, string title)
    {
        var normalized = NormalizeSubtaskTitle(title);
        if (normalized.Length == 0)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        var stageDone = TaskStageIsDone(connection, transaction, taskId);
        if (stageDone is null || stageDone.Value)
        {
            transaction.Rollback();
            return null;
        }

        int sortOrder;
        using (var next = connection.CreateCommand())
        {
            next.Transaction = transaction;
            next.CommandText = "SELECT COALESCE(MAX(sort_order), 0) + 1 FROM subtasks WHERE task_id = $task";
            next.Parameters.AddWithValue("$task", taskId);
            sortOrder = Convert.ToInt32(next.ExecuteScalar());
        }

        var item = new SubtaskItem
        {
            Id = Guid.NewGuid().ToString("N"),
            TaskId = taskId,
            Title = normalized,
            IsDone = false,
            SortOrder = sortOrder,
            CreatedAt = now,
            UpdatedAt = now
        };

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO subtasks (id, task_id, title, is_done, done_at, sort_order, created_at, updated_at)
                VALUES ($id, $task, $title, 0, NULL, $order, $created, $updated)
                """;
            command.Parameters.AddWithValue("$id", item.Id);
            command.Parameters.AddWithValue("$task", item.TaskId);
            command.Parameters.AddWithValue("$title", item.Title);
            command.Parameters.AddWithValue("$order", item.SortOrder);
            command.Parameters.AddWithValue("$created", FormatTime(item.CreatedAt));
            command.Parameters.AddWithValue("$updated", FormatTime(item.UpdatedAt));
            command.ExecuteNonQuery();
        }

        ApplyDerivedSubtaskProgress(connection, transaction, taskId, now);
        transaction.Commit();
        return item;
    }

    public bool RenameSubtask(string subtaskId, string title)
    {
        var normalized = NormalizeSubtaskTitle(title);
        if (normalized.Length == 0)
        {
            return false;
        }

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var owner = ReadSubtaskOwner(connection, transaction, subtaskId);
        if (owner is null || owner.Value.StageDone)
        {
            transaction.Rollback();
            return false;
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE subtasks
                SET title = $title, updated_at = $updated
                WHERE id = $id AND title <> $title
                """;
            command.Parameters.AddWithValue("$title", normalized);
            command.Parameters.AddWithValue("$updated", FormatTime(DateTimeOffset.UtcNow));
            command.Parameters.AddWithValue("$id", subtaskId);
            if (command.ExecuteNonQuery() == 0)
            {
                transaction.Rollback();
                return false;
            }
        }

        transaction.Commit();
        return true;
    }

    public bool SetSubtaskDone(string subtaskId, bool isDone)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var owner = ReadSubtaskOwner(connection, transaction, subtaskId);
        if (owner is null || owner.Value.StageDone)
        {
            transaction.Rollback();
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE subtasks
                SET is_done = $done,
                    done_at = CASE WHEN $done = 1 THEN COALESCE(done_at, $now) ELSE NULL END,
                    updated_at = $now
                WHERE id = $id AND is_done <> $done
                """;
            command.Parameters.AddWithValue("$done", isDone ? 1 : 0);
            command.Parameters.AddWithValue("$now", FormatTime(now));
            command.Parameters.AddWithValue("$id", subtaskId);
            if (command.ExecuteNonQuery() == 0)
            {
                transaction.Rollback();
                return false;
            }
        }

        ApplyDerivedSubtaskProgress(connection, transaction, owner.Value.TaskId, now);
        transaction.Commit();
        return true;
    }

    public bool DeleteSubtask(string subtaskId)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var owner = ReadSubtaskOwner(connection, transaction, subtaskId);
        if (owner is null || owner.Value.StageDone)
        {
            transaction.Rollback();
            return false;
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM subtasks WHERE id = $id";
            command.Parameters.AddWithValue("$id", subtaskId);
            if (command.ExecuteNonQuery() == 0)
            {
                transaction.Rollback();
                return false;
            }
        }

        ApplyDerivedSubtaskProgress(connection, transaction, owner.Value.TaskId, DateTimeOffset.UtcNow);
        transaction.Commit();
        return true;
    }

    /// <summary>把一条已完成任务移入归档；未完成或已归档的返回 false。</summary>
    public bool ArchiveTask(string taskId)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var now = FormatTime(DateTimeOffset.UtcNow);
        int affected;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE tasks
                SET archived_at = $now, updated_at = $now
                WHERE id = $id
                  AND archived_at IS NULL
                  AND stage_id IN (SELECT id FROM stages WHERE is_done = 1)
                """;
            command.Parameters.AddWithValue("$now", now);
            command.Parameters.AddWithValue("$id", taskId);
            affected = command.ExecuteNonQuery();
        }

        if (affected == 0)
        {
            transaction.Rollback();
            return false;
        }

        InsertLog(connection, transaction, taskId, TaskLogKind.Note, "归档任务", null);
        transaction.Commit();
        return true;
    }

    /// <summary>一键归档所有已完成任务，返回归档条数。</summary>
    public int ArchiveCompletedTasks()
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var now = FormatTime(DateTimeOffset.UtcNow);
        var ids = new List<string>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText =
                """
                SELECT id FROM tasks
                WHERE archived_at IS NULL
                  AND stage_id IN (SELECT id FROM stages WHERE is_done = 1)
                """;
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                ids.Add(reader.GetString(0));
            }
        }

        if (ids.Count == 0)
        {
            transaction.Rollback();
            return 0;
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE tasks
                SET archived_at = $now, updated_at = $now
                WHERE archived_at IS NULL
                  AND stage_id IN (SELECT id FROM stages WHERE is_done = 1)
                """;
            command.Parameters.AddWithValue("$now", now);
            command.ExecuteNonQuery();
        }

        foreach (var id in ids)
        {
            InsertLog(connection, transaction, id, TaskLogKind.Note, "归档任务", null);
        }

        transaction.Commit();
        return ids.Count;
    }

    /// <summary>把归档任务恢复到看板（仍在已完成泳道）。</summary>
    public bool RestoreTask(string taskId)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        int affected;
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE tasks
                SET archived_at = NULL, updated_at = $now
                WHERE id = $id AND archived_at IS NOT NULL
                """;
            command.Parameters.AddWithValue("$now", FormatTime(DateTimeOffset.UtcNow));
            command.Parameters.AddWithValue("$id", taskId);
            affected = command.ExecuteNonQuery();
        }

        if (affected == 0)
        {
            transaction.Rollback();
            return false;
        }

        InsertLog(connection, transaction, taskId, TaskLogKind.Note, "从归档恢复", null);
        transaction.Commit();
        return true;
    }

    public IReadOnlyList<TaskAttachment> LoadTaskAttachments(string taskId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, task_id, file_name, file_path, size, created_at, is_folder
            FROM task_attachments
            WHERE task_id = $task
            ORDER BY created_at, rowid
            """;
        command.Parameters.AddWithValue("$task", taskId);

        using var reader = command.ExecuteReader();
        var attachments = new List<TaskAttachment>();
        while (reader.Read())
        {
            attachments.Add(new TaskAttachment
            {
                Id = reader.GetString(0),
                TaskId = reader.GetString(1),
                FileName = reader.GetString(2),
                FilePath = reader.GetString(3),
                Size = reader.GetInt64(4),
                CreatedAt = ParseTime(reader.GetString(5)),
                IsFolder = reader.GetInt64(6) != 0
            });
        }

        return attachments;
    }

    public TaskAttachment AddTaskAttachment(string taskId, string fileName, string filePath, long size, bool isFolder = false)
    {
        var attachment = new TaskAttachment
        {
            Id = Guid.NewGuid().ToString("N"),
            TaskId = taskId,
            FileName = fileName,
            FilePath = filePath,
            Size = size,
            IsFolder = isFolder,
            CreatedAt = DateTimeOffset.UtcNow
        };

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO task_attachments (id, task_id, file_name, file_path, size, is_folder, created_at)
                VALUES ($id, $task, $name, $path, $size, $isFolder, $created)
                """;
            command.Parameters.AddWithValue("$id", attachment.Id);
            command.Parameters.AddWithValue("$task", attachment.TaskId);
            command.Parameters.AddWithValue("$name", attachment.FileName);
            command.Parameters.AddWithValue("$path", attachment.FilePath);
            command.Parameters.AddWithValue("$size", attachment.Size);
            command.Parameters.AddWithValue("$isFolder", attachment.IsFolder ? 1 : 0);
            command.Parameters.AddWithValue("$created", FormatTime(attachment.CreatedAt));
            command.ExecuteNonQuery();
        }

        InsertLog(connection, transaction, taskId, TaskLogKind.Note,
            $"附件：添加「{attachment.FileName}」", null);
        transaction.Commit();
        return attachment;
    }

    public void DeleteTaskAttachment(TaskAttachment attachment)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM task_attachments WHERE id = $id AND task_id = $task";
            command.Parameters.AddWithValue("$id", attachment.Id);
            command.Parameters.AddWithValue("$task", attachment.TaskId);
            command.ExecuteNonQuery();
        }

        InsertLog(connection, transaction, attachment.TaskId, TaskLogKind.Note,
            $"附件：移除「{attachment.FileName}」", null);
        transaction.Commit();
    }

    public IReadOnlyList<Person> LoadPersons()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, name, color, note, title, department, phone, email, avatar_path,
                   sort_order, created_at, updated_at
            FROM persons
            ORDER BY sort_order, rowid
            """;

        using var reader = command.ExecuteReader();
        var persons = new List<Person>();
        while (reader.Read())
        {
            persons.Add(new Person
            {
                Id = reader.GetString(0),
                Name = reader.GetString(1),
                Color = reader.GetString(2),
                Note = reader.IsDBNull(3) ? null : reader.GetString(3),
                Title = reader.IsDBNull(4) ? null : reader.GetString(4),
                Department = reader.IsDBNull(5) ? null : reader.GetString(5),
                Phone = reader.IsDBNull(6) ? null : reader.GetString(6),
                Email = reader.IsDBNull(7) ? null : reader.GetString(7),
                AvatarPath = reader.IsDBNull(8) ? null : reader.GetString(8),
                SortOrder = reader.GetInt32(9),
                CreatedAt = ParseTime(reader.GetString(10)),
                UpdatedAt = ParseTime(reader.GetString(11))
            });
        }

        return persons;
    }

    public Person AddPerson(string name, string color, string? note = null) =>
        AddPerson(new PersonEdit(name, color, Note: note));

    public Person AddPerson(PersonEdit edit)
    {
        using var connection = database.OpenConnection();
        var person = new Person
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = edit.Name.Trim(),
            Color = edit.Color,
            Note = Clean(edit.Note),
            AvatarPath = Clean(edit.AvatarPath),
            Title = Clean(edit.Title),
            Department = Clean(edit.Department),
            Phone = Clean(edit.Phone),
            Email = Clean(edit.Email),
            SortOrder = 0,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO persons (id, name, color, note, avatar_path, title, department, phone, email,
                                 sort_order, created_at, updated_at)
            VALUES ($id, $name, $color, $note, $avatar, $title, $department, $phone, $email,
                    (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM persons),
                    $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", person.Id);
        command.Parameters.AddWithValue("$name", person.Name);
        command.Parameters.AddWithValue("$color", person.Color);
        command.Parameters.AddWithValue("$note", (object?)person.Note ?? DBNull.Value);
        command.Parameters.AddWithValue("$avatar", (object?)person.AvatarPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$title", (object?)person.Title ?? DBNull.Value);
        command.Parameters.AddWithValue("$department", (object?)person.Department ?? DBNull.Value);
        command.Parameters.AddWithValue("$phone", (object?)person.Phone ?? DBNull.Value);
        command.Parameters.AddWithValue("$email", (object?)person.Email ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", FormatTime(person.CreatedAt));
        command.Parameters.AddWithValue("$updated", FormatTime(person.UpdatedAt));
        command.ExecuteNonQuery();
        return person;
    }

    public void UpdatePerson(string personId, string name, string color, string? note) =>
        UpdatePerson(personId, new PersonEdit(name, color, Note: note));

    public void UpdatePerson(string personId, PersonEdit edit)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE persons
            SET name = $name,
                color = $color,
                note = $note,
                avatar_path = $avatar,
                title = $title,
                department = $department,
                phone = $phone,
                email = $email,
                updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$name", edit.Name.Trim());
        command.Parameters.AddWithValue("$color", edit.Color);
        command.Parameters.AddWithValue("$note", (object?)Clean(edit.Note) ?? DBNull.Value);
        command.Parameters.AddWithValue("$avatar", (object?)Clean(edit.AvatarPath) ?? DBNull.Value);
        command.Parameters.AddWithValue("$title", (object?)Clean(edit.Title) ?? DBNull.Value);
        command.Parameters.AddWithValue("$department", (object?)Clean(edit.Department) ?? DBNull.Value);
        command.Parameters.AddWithValue("$phone", (object?)Clean(edit.Phone) ?? DBNull.Value);
        command.Parameters.AddWithValue("$email", (object?)Clean(edit.Email) ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", FormatTime(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$id", personId);
        command.ExecuteNonQuery();
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>删除人物卡并清空在板与已归档任务的引用（含旧版遗留的负责人文本）；返回受影响的任务数（每个任务写一条流程）。</summary>
    public int DeletePerson(string personId, string personName)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        var affected = new List<string>();

        // 旧版遗留的纯文本负责人（owner 列）同样属于对该人物的引用，按 owner_id 或同名旧文本一并算作受影响任务
        var legacyName = personName.Trim();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                """
                SELECT id FROM tasks
                WHERE owner_id = $id OR (owner_id IS NULL AND $name <> '' AND TRIM(COALESCE(owner, '')) = $name)
                """;
            command.Parameters.AddWithValue("$id", personId);
            command.Parameters.AddWithValue("$name", legacyName);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                affected.Add(reader.GetString(0));
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT id, members FROM tasks";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var taskId = reader.GetString(0);
                var membersJson = reader.IsDBNull(1) ? null : reader.GetString(1);
                var ids = ParseMemberIds(membersJson);
                if (ids.Contains(personId) && !affected.Contains(taskId))
                {
                    affected.Add(taskId);
                }
            }
        }

        foreach (var taskId in affected)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Note,
                $"人员：移除人物卡「{personName}」，相关引用已清空", null);
        }

        using (var clearOwner = connection.CreateCommand())
        {
            clearOwner.Transaction = transaction;
            clearOwner.CommandText =
                """
                UPDATE tasks SET owner_id = NULL, owner = NULL
                WHERE owner_id = $id OR (owner_id IS NULL AND $name <> '' AND TRIM(COALESCE(owner, '')) = $name)
                """;
            clearOwner.Parameters.AddWithValue("$id", personId);
            clearOwner.Parameters.AddWithValue("$name", legacyName);
            clearOwner.ExecuteNonQuery();
        }

        foreach (var taskId in affected)
        {
            List<string>? ids = null;
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT members FROM tasks WHERE id = $id";
                read.Parameters.AddWithValue("$id", taskId);
                ids = ParseMemberIds(read.ExecuteScalar() as string);
            }

            if (ids is { Count: > 0 } && ids.Contains(personId))
            {
                ids.Remove(personId);
                using var write = connection.CreateCommand();
                write.Transaction = transaction;
                write.CommandText = "UPDATE tasks SET members = $members WHERE id = $id";
                write.Parameters.AddWithValue(
                    "$members", ids.Count == 0 ? DBNull.Value : JsonSerializer.Serialize(ids));
                write.Parameters.AddWithValue("$id", taskId);
                write.ExecuteNonQuery();
            }
        }

        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM persons WHERE id = $id";
            delete.Parameters.AddWithValue("$id", personId);
            delete.ExecuteNonQuery();
        }

        transaction.Commit();
        return affected.Count;
    }

    public IReadOnlyList<TaskLog> LoadTaskLogs(string taskId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, task_id, occurred_at, kind, text, detail
            FROM task_logs
            WHERE task_id = $task
            ORDER BY occurred_at, rowid
            """;
        command.Parameters.AddWithValue("$task", taskId);

        using var reader = command.ExecuteReader();
        var logs = new List<TaskLog>();
        while (reader.Read())
        {
            logs.Add(new TaskLog
            {
                Id = reader.GetString(0),
                TaskId = reader.GetString(1),
                OccurredAt = ParseTime(reader.GetString(2)),
                Kind = reader.GetString(3),
                Text = reader.GetString(4),
                Detail = reader.IsDBNull(5) ? null : reader.GetString(5)
            });
        }

        return logs;
    }

    public IReadOnlyList<TaskLogView> LoadRecentLogs(int limit = 400)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT l.id, l.task_id, l.occurred_at, l.kind, l.text, l.detail,
                   t.title, ln.name, s.name
            FROM task_logs l
            JOIN tasks t ON t.id = l.task_id
            JOIN lanes ln ON ln.id = t.lane_id
            JOIN stages s ON s.id = t.stage_id
            ORDER BY l.occurred_at DESC, l.rowid DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$limit", limit);

        using var reader = command.ExecuteReader();
        var logs = new List<TaskLogView>();
        while (reader.Read())
        {
            logs.Add(new TaskLogView
            {
                Log = new TaskLog
                {
                    Id = reader.GetString(0),
                    TaskId = reader.GetString(1),
                    OccurredAt = ParseTime(reader.GetString(2)),
                    Kind = reader.GetString(3),
                    Text = reader.GetString(4),
                    Detail = reader.IsDBNull(5) ? null : reader.GetString(5)
                },
                TaskTitle = reader.GetString(6),
                LaneName = reader.GetString(7),
                StageName = reader.GetString(8)
            });
        }

        return logs;
    }

    public const int MaxStages = 8;

    public void SaveStages(IReadOnlyList<StageDraft> drafts)
    {
        var active = drafts.Where(draft => !draft.Removed).ToList();
        if (active.Count > MaxStages)
        {
            throw new InvalidOperationException($"泳道最多 {MaxStages} 条，请先删除或合并一条");
        }

        if (!active.Any(draft => !draft.IsDone) || !active.Any(draft => draft.IsDone))
        {
            throw new InvalidOperationException("必须保留一条起点泳道和一条完成泳道");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var draft in active)
        {
            var name = draft.Name.Trim();
            if (name.Length == 0)
            {
                throw new InvalidOperationException("泳道名称不能为空");
            }

            if (!names.Add(name))
            {
                throw new InvalidOperationException($"已有同名泳道「{name}」");
            }
        }

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        foreach (var draft in drafts.Where(d => d.Id > 0 && !d.IsLocked && d.Removed))
        {
            DeleteStage(connection, transaction, draft.Id);
        }

        foreach (var draft in active.Where(d => d.Id > 0 && !d.IsLocked))
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                UPDATE stages
                SET name = $name, color = $color, requires_reason = $reason
                WHERE id = $id AND is_locked = 0
                """;
            command.Parameters.AddWithValue("$name", draft.Name.Trim());
            command.Parameters.AddWithValue("$color", draft.Color);
            command.Parameters.AddWithValue("$reason", draft.RequiresReason ? 1 : 0);
            command.Parameters.AddWithValue("$id", draft.Id);
            command.ExecuteNonQuery();
        }

        var ordered = new List<(StageDraft Draft, long Id)>();
        foreach (var draft in active)
        {
            if (draft.Id > 0)
            {
                ordered.Add((draft, draft.Id));
                continue;
            }

            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                """
                INSERT INTO stages (name, color, sort_order, is_done, is_locked, requires_reason)
                VALUES ($name, $color, $order, 0, 0, $reason);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$name", draft.Name.Trim());
            insert.Parameters.AddWithValue("$color", draft.Color);
            insert.Parameters.AddWithValue("$order", ordered.Count + 1);
            insert.Parameters.AddWithValue("$reason", draft.RequiresReason ? 1 : 0);
            var id = Convert.ToInt64(insert.ExecuteScalar());
            ordered.Add((draft, id));
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE stages SET sort_order = $order WHERE id = $id";
            command.Parameters.AddWithValue("$order", index + 1);
            command.Parameters.AddWithValue("$id", ordered[index].Id);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static void DeleteStage(SqliteConnection connection, SqliteTransaction transaction, long stageId)
    {
        string stageName;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT name, is_locked FROM stages WHERE id = $id";
            read.Parameters.AddWithValue("$id", stageId);
            using var reader = read.ExecuteReader();
            if (!reader.Read() || reader.GetInt64(1) != 0)
            {
                return;
            }

            stageName = reader.GetString(0);
        }

        long? todoId = null;
        string todoName = "待办";
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText =
                """
                SELECT id, name FROM stages
                WHERE is_done = 0
                ORDER BY sort_order, id
                LIMIT 1
                """;
            using var reader = read.ExecuteReader();
            if (reader.Read())
            {
                todoId = reader.GetInt64(0);
                todoName = reader.GetString(1);
            }
        }

        if (todoId is null || todoId == stageId)
        {
            return;
        }

        var taskIds = new List<string>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT id FROM tasks WHERE stage_id = $stage";
            read.Parameters.AddWithValue("$stage", stageId);
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                taskIds.Add(reader.GetString(0));
            }
        }

        using (var move = connection.CreateCommand())
        {
            move.Transaction = transaction;
            move.CommandText =
                "UPDATE tasks SET stage_id = $todo, reason = NULL, updated_at = $now WHERE stage_id = $stage";
            move.Parameters.AddWithValue("$todo", todoId.Value);
            move.Parameters.AddWithValue("$now", FormatTime(DateTimeOffset.UtcNow));
            move.Parameters.AddWithValue("$stage", stageId);
            move.ExecuteNonQuery();
        }

        foreach (var taskId in taskIds)
        {
            InsertLog(connection, transaction, taskId, TaskLogKind.Stage,
                $"泳道「{stageName}」已删除，任务移入{todoName}", null);
        }

        using var delete = connection.CreateCommand();
        delete.Transaction = transaction;
        delete.CommandText = "DELETE FROM stages WHERE id = $id AND is_locked = 0";
        delete.Parameters.AddWithValue("$id", stageId);
        delete.ExecuteNonQuery();
    }

    private static StageState ReadStage(
        SqliteConnection connection,
        SqliteTransaction transaction,
        long stageId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT id, name, sort_order, is_done, requires_reason FROM stages WHERE id = $id";
        command.Parameters.AddWithValue("$id", stageId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return new StageState(stageId, "未知泳道", 0, false, false);
        }

        return new StageState(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetInt64(3) != 0,
            reader.GetInt64(4) != 0);
    }

    private static StageState ReadDoneStage(
        SqliteConnection connection,
        SqliteTransaction transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT id, name, sort_order, is_done, requires_reason
            FROM stages
            WHERE is_done = 1
            ORDER BY sort_order DESC, id DESC
            LIMIT 1
            """;
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return new StageState(0, "已完成", int.MaxValue, true, false);
        }

        return new StageState(reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2), true, false);
    }

    private static string ReadLaneName(SqliteConnection connection, SqliteTransaction transaction, long laneId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT name FROM lanes WHERE id = $id";
        command.Parameters.AddWithValue("$id", laneId);
        return command.ExecuteScalar() as string ?? "未知分组";
    }

    private static TaskState? ReadState(SqliteConnection connection, SqliteTransaction transaction, string taskId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT t.lane_id, t.stage_id, t.progress, t.priority,
                   t.start_at, t.end_at, t.owner, t.members,
                   l.name, s.name, t.reason, t.tags, t.owner_id
            FROM tasks t
            JOIN lanes l ON l.id = t.lane_id
            JOIN stages s ON s.id = t.stage_id
            WHERE t.id = $id
            """;
        command.Parameters.AddWithValue("$id", taskId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var membersJson = reader.IsDBNull(7) ? null : reader.GetString(7);
        return new TaskState(
            reader.GetInt64(0),
            reader.GetInt64(1),
            reader.GetString(8),
            reader.GetString(9),
            reader.GetDouble(2),
            (TaskPriority)reader.GetInt32(3),
            reader.IsDBNull(4) ? null : ParseTime(reader.GetString(4)),
            reader.IsDBNull(5) ? null : ParseTime(reader.GetString(5)),
            reader.IsDBNull(12) ? null : reader.GetString(12),
            membersJson,
            ParseMemberIds(membersJson),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.IsDBNull(11) ? "" : reader.GetString(11));
    }

    private static void InsertLog(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string taskId,
        string kind,
        string text,
        string? detail)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO task_logs (id, task_id, occurred_at, kind, text, detail)
            VALUES ($id, $task, $at, $kind, $text, $detail)
            """;
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$task", taskId);
        command.Parameters.AddWithValue("$at", FormatTime(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$text", text);
        command.Parameters.AddWithValue("$detail", detail is null ? DBNull.Value : detail);
        command.ExecuteNonQuery();
    }

    private static string NormalizeSubtaskTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var singleLine = title.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length > SubtaskItem.MaxTitleLength
            ? singleLine[..SubtaskItem.MaxTitleLength]
            : singleLine;
    }

    private static bool? TaskStageIsDone(SqliteConnection connection, SqliteTransaction transaction, string taskId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT s.is_done FROM tasks t JOIN stages s ON s.id = t.stage_id WHERE t.id = $id";
        command.Parameters.AddWithValue("$id", taskId);
        var result = command.ExecuteScalar();
        return result is null or DBNull ? null : Convert.ToInt64(result) != 0;
    }

    private static (string TaskId, bool StageDone)? ReadSubtaskOwner(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string subtaskId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT st.task_id, s.is_done
            FROM subtasks st
            JOIN tasks t ON t.id = st.task_id
            JOIN stages s ON s.id = t.stage_id
            WHERE st.id = $id
            """;
        command.Parameters.AddWithValue("$id", subtaskId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return (reader.GetString(0), reader.GetInt64(1) != 0);
    }

    // 子任务增 / 勾 / 删后重算进度写回 tasks.progress；一条不剩时返回 null，保留删除前的进度数字（回到手动模式）。
    private static double? DeriveSubtaskProgress(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string taskId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            SELECT COUNT(*),
                   COALESCE(SUM(CASE WHEN is_done = 1 THEN 1 ELSE 0 END), 0)
            FROM subtasks
            WHERE task_id = $task
            """;
        command.Parameters.AddWithValue("$task", taskId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var total = reader.GetInt32(0);
        if (total == 0)
        {
            return null;
        }

        var done = reader.GetInt32(1);
        return Math.Round(done * 100.0 / total, MidpointRounding.AwayFromZero);
    }

    private static void ApplyDerivedSubtaskProgress(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string taskId,
        DateTimeOffset now)
    {
        var derived = DeriveSubtaskProgress(connection, transaction, taskId);
        if (derived is null)
        {
            return;
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE tasks SET progress = $progress, updated_at = $updated WHERE id = $id";
        command.Parameters.AddWithValue("$progress", derived.Value);
        command.Parameters.AddWithValue("$updated", FormatTime(now));
        command.Parameters.AddWithValue("$id", taskId);
        command.ExecuteNonQuery();
    }

    // 主任务进入已完成泳道时，同一事务把未勾子任务全部勾上并记完成时间
    private static void CompleteAllSubtasks(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string taskId,
        DateTimeOffset now)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            UPDATE subtasks
            SET is_done = 1,
                done_at = COALESCE(done_at, $now),
                updated_at = $now
            WHERE task_id = $task AND is_done = 0
            """;
        command.Parameters.AddWithValue("$now", FormatTime(now));
        command.Parameters.AddWithValue("$task", taskId);
        command.ExecuteNonQuery();
    }

    private static List<Lane> LoadLanes(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, color, sort_order FROM lanes ORDER BY sort_order, id";

        using var reader = command.ExecuteReader();
        var lanes = new List<Lane>();
        while (reader.Read())
        {
            lanes.Add(new Lane
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                Color = reader.GetString(2),
                SortOrder = reader.GetInt32(3)
            });
        }

        return lanes;
    }

    private static List<Stage> LoadStages(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, name, sort_order, is_done, color, is_locked, requires_reason
            FROM stages
            ORDER BY sort_order, id
            """;

        using var reader = command.ExecuteReader();
        var stages = new List<Stage>();
        while (reader.Read())
        {
            stages.Add(new Stage
            {
                Id = reader.GetInt64(0),
                Name = reader.GetString(1),
                SortOrder = reader.GetInt32(2),
                IsDone = reader.GetInt64(3) != 0,
                Color = reader.GetString(4),
                IsLocked = reader.GetInt64(5) != 0,
                RequiresReason = reader.GetInt64(6) != 0
            });
        }

        return stages;
    }

    private static List<TaskItem> LoadTasks(
        SqliteConnection connection,
        string filter,
        Action<SqliteCommand>? bind = null,
        string? orderBy = null)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            SELECT id, title, lane_id, stage_id, progress, note,
                   created_at, updated_at, start_at, end_at, owner, members,
                   completed_at, sort_order, priority,
                   (SELECT text FROM task_logs l WHERE l.task_id = t.id ORDER BY occurred_at DESC, rowid DESC LIMIT 1),
                   reason, tags, t.owner_id, t.card_color, t.archived_at
            FROM tasks t
            {filter}
            ORDER BY {orderBy ?? "sort_order, created_at"}
            """;
        bind?.Invoke(command);

        var persons = LoadPersonsDict(connection);
        var subtasks = LoadSubtasksByTask(connection);
        using var reader = command.ExecuteReader();
        var tasks = new List<TaskItem>();
        while (reader.Read())
        {
            var taskId = reader.GetString(0);
            tasks.Add(new TaskItem
            {
                Id = taskId,
                Title = reader.GetString(1),
                LaneId = reader.GetInt64(2),
                StageId = reader.GetInt64(3),
                Progress = reader.GetDouble(4),
                Note = reader.IsDBNull(5) ? null : reader.GetString(5),
                CreatedAt = ParseTime(reader.GetString(6)),
                UpdatedAt = ParseTime(reader.GetString(7)),
                StartAt = reader.IsDBNull(8) ? null : ParseTime(reader.GetString(8)),
                EndAt = reader.IsDBNull(9) ? null : ParseTime(reader.GetString(9)),
                OwnerId = reader.IsDBNull(18) ? null : reader.GetString(18),
                OwnerColor = reader.IsDBNull(18) ? null
                    : persons.TryGetValue(reader.GetString(18), out var ownerCard) ? ownerCard.Color : null,
                OwnerAvatarPath = reader.IsDBNull(18) ? null
                    : persons.TryGetValue(reader.GetString(18), out var ownerAvatarCard) ? ownerAvatarCard.AvatarPath : null,
                Owner = ResolveName(persons, reader.IsDBNull(18) ? null : reader.GetString(18),
                    reader.IsDBNull(10) ? null : reader.GetString(10)),
                MemberIds = ParseMemberIds(reader.IsDBNull(11) ? null : reader.GetString(11)),
                Members = ResolveMemberNames(persons, ParseMemberIds(reader.IsDBNull(11) ? null : reader.GetString(11))),
                CompletedAt = reader.IsDBNull(12) ? null : ParseTime(reader.GetString(12)),
                SortOrder = reader.GetInt32(13),
                Priority = (TaskPriority)reader.GetInt32(14),
                LatestLogText = reader.IsDBNull(15) ? null : reader.GetString(15),
                StageReason = reader.IsDBNull(16) ? null : reader.GetString(16),
                Tags = reader.IsDBNull(17) ? [] : TaskTags.Split(reader.GetString(17)),
                CardColor = reader.IsDBNull(19) ? null : reader.GetString(19),
                ArchivedAt = reader.IsDBNull(20) ? null : ParseTime(reader.GetString(20)),
                Subtasks = subtasks.TryGetValue(taskId, out var taskSubtasks) ? taskSubtasks : []
            });
        }

        return tasks;
    }

    private static Dictionary<string, IReadOnlyList<SubtaskItem>> LoadSubtasksByTask(SqliteConnection connection)
    {
        var grouped = new Dictionary<string, List<SubtaskItem>>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, task_id, title, is_done, done_at, sort_order, created_at, updated_at
            FROM subtasks
            ORDER BY task_id, sort_order, rowid
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var item = new SubtaskItem
            {
                Id = reader.GetString(0),
                TaskId = reader.GetString(1),
                Title = reader.GetString(2),
                IsDone = reader.GetInt64(3) != 0,
                DoneAt = reader.IsDBNull(4) ? null : ParseTime(reader.GetString(4)),
                SortOrder = reader.GetInt32(5),
                CreatedAt = ParseTime(reader.GetString(6)),
                UpdatedAt = ParseTime(reader.GetString(7))
            };
            if (!grouped.TryGetValue(item.TaskId, out var items))
            {
                items = [];
                grouped[item.TaskId] = items;
            }

            items.Add(item);
        }

        var result = new Dictionary<string, IReadOnlyList<SubtaskItem>>(StringComparer.Ordinal);
        foreach (var (taskId, items) in grouped)
        {
            result[taskId] = items;
        }

        return result;
    }

    private static List<string> ParseMemberIds(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static Dictionary<string, string> LoadPersonNames(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        if (transaction is not null)
        {
            command.Transaction = transaction;
        }

        command.CommandText = "SELECT id, name FROM persons";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names[reader.GetString(0)] = reader.GetString(1);
        }

        return names;
    }

    private static Dictionary<string, Person> LoadPersonsDict(SqliteConnection connection)
    {
        var persons = new Dictionary<string, Person>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, color, avatar_path FROM persons";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            persons[reader.GetString(0)] = new Person
            {
                Id = reader.GetString(0),
                Name = reader.GetString(1),
                Color = reader.GetString(2),
                AvatarPath = reader.IsDBNull(3) ? null : reader.GetString(3)
            };
        }

        return persons;
    }

    private static string? ResolveName(Dictionary<string, Person> persons, string? ownerId, string? legacyOwner) =>
        ownerId is null
            ? (string.IsNullOrEmpty(legacyOwner) ? null : legacyOwner)
            : persons.TryGetValue(ownerId, out var card) ? card.Name : legacyOwner;

    private static List<string> ResolveMemberNames(Dictionary<string, Person> persons, IReadOnlyList<string> ids)
    {
        var names = new List<string>();
        foreach (var id in ids)
        {
            if (persons.TryGetValue(id, out var card))
            {
                names.Add(card.Name);
            }
        }

        return names;
    }

    private static string FormatTime(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static string FormatPct(double value) =>
        value.ToString("0.#", CultureInfo.InvariantCulture) + "%";

    private static string FormatDueShort(DateTimeOffset? value) =>
        value is null ? "未设" : value.Value.ToLocalTime().ToString("MM-dd", CultureInfo.InvariantCulture);

    private static bool SameDay(DateTimeOffset? left, DateTimeOffset? right) =>
        left?.ToLocalTime().Date == right?.ToLocalTime().Date;

    private static object NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    private static string? NormalizeCardColor(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length != 7 || text[0] != '#')
        {
            return null;
        }

        for (var i = 1; i < text.Length; i++)
        {
            if (!Uri.IsHexDigit(text[i]))
            {
                return null;
            }
        }

        return text.ToUpperInvariant();
    }

    private readonly record struct TaskState(
        long LaneId,
        long StageId,
        string LaneName,
        string StageName,
        double Progress,
        TaskPriority Priority,
        DateTimeOffset? StartAt,
        DateTimeOffset? EndAt,
        string? OwnerId,
        string? MembersJson,
        IReadOnlyList<string> MemberIds,
        string? StageReason,
        string TagsText);

    private readonly record struct StageState(
        long Id,
        string Name,
        int SortOrder,
        bool IsDone,
        bool RequiresReason);
}