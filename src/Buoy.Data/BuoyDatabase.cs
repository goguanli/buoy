using System.Globalization;
using Buoy.Core;
using Microsoft.Data.Sqlite;

namespace Buoy.Data;

public sealed class BuoyDatabase
{
    public BuoyDatabase(string? databasePath = null)
    {
        DatabasePath = databasePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Buoy",
            "buoy.db");

        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            ForeignKeys = true,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public string DatabasePath { get; }
    public string ConnectionString { get; }

    public SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
        pragma.ExecuteNonQuery();

        return connection;
    }

    public void Initialize()
    {
        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = Schema;
        command.ExecuteNonQuery();

        Migrate(connection);
        CreateIndexes(connection);
        Seed(connection);
    }

    private static void Migrate(SqliteConnection connection)
    {
        EnsureColumn(connection, "tasks", "priority", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "tasks", "completed_at", "TEXT");
        EnsureColumn(connection, "tasks", "sort_order", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "task_logs", "kind", "TEXT NOT NULL DEFAULT 'note'");
        EnsureColumn(connection, "task_logs", "detail", "TEXT");

        // v1.6/v1.7：due_at 语义并入 end_at，新增开始/负责人/参与人，去掉计划量/完成量
        if (HasColumn(connection, "tasks", "due_at") && !HasColumn(connection, "tasks", "end_at"))
        {
            using var rename = connection.CreateCommand();
            rename.CommandText = "ALTER TABLE tasks RENAME COLUMN due_at TO end_at";
            rename.ExecuteNonQuery();
        }

        EnsureColumn(connection, "tasks", "start_at", "TEXT");
        EnsureColumn(connection, "tasks", "end_at", "TEXT");
        EnsureColumn(connection, "tasks", "owner", "TEXT");
        EnsureColumn(connection, "tasks", "owner_id", "TEXT");
        EnsureColumn(connection, "tasks", "members", "TEXT");
        EnsureColumn(connection, "tasks", "tags", "TEXT");
        EnsureColumn(connection, "tasks", "card_color", "TEXT");
        EnsureColumn(connection, "tasks", "archived_at", "TEXT");
        using (var archivedIndex = connection.CreateCommand())
        {
            archivedIndex.CommandText = "CREATE INDEX IF NOT EXISTS ix_tasks_archived ON tasks(archived_at)";
            archivedIndex.ExecuteNonQuery();
        }
        DropColumnIfExists(connection, "tasks", "planned_qty");
        DropColumnIfExists(connection, "tasks", "done_qty");

        var colorAdded = EnsureColumn(connection, "stages", "color", "TEXT NOT NULL DEFAULT '#4C8DFF'");
        EnsureColumn(connection, "stages", "is_locked", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "stages", "requires_reason", "INTEGER NOT NULL DEFAULT 0");
        DropColumnIfExists(connection, "stages", "max_concurrent");
        EnsureColumn(connection, "tasks", "reason", "TEXT");

        MigrateItems(connection);
        MigrateCabinets(connection);
        MigratePersons(connection);
        EnsurePersonProfileColumns(connection);
        MigrateTaskAttachments(connection);
        EnsureColumn(connection, "task_attachments", "is_folder", "INTEGER NOT NULL DEFAULT 0");

        using (var command = connection.CreateCommand())
        {
            // 固定第一条与「已完成」泳道，避免误删/改名
            command.CommandText =
                """
                UPDATE stages SET is_locked = 1 WHERE is_done = 1;
                UPDATE stages SET is_locked = 1
                WHERE id = (SELECT id FROM stages ORDER BY sort_order, id LIMIT 1);
                UPDATE stages SET color = '#8B97AB' WHERE name = '待办';
                UPDATE stages SET color = '#4C8DFF' WHERE name = '进行中';
                UPDATE stages SET color = '#F5A524' WHERE name = '待验收';
                UPDATE stages SET color = '#33D69F' WHERE name = '已完成';
                """;

            if (colorAdded)
            {
                command.CommandText +=
                    """
                    UPDATE stages SET color = '#8B97AB' WHERE sort_order = 1;
                    UPDATE stages SET color = '#33D69F' WHERE is_done = 1;
                    """;
            }

            command.ExecuteNonQuery();
        }
    }

    // 索引统一在补列之后创建：旧库缺列时若先建索引，初始化会直接失败（0.9.0 曾因此崩溃）。
    private static void CreateIndexes(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE INDEX IF NOT EXISTS ix_tasks_lane_stage ON tasks(lane_id, stage_id);
            CREATE INDEX IF NOT EXISTS ix_work_logs_occurred ON work_logs(occurred_at);
            CREATE INDEX IF NOT EXISTS ix_task_logs_task ON task_logs(task_id, occurred_at);
            CREATE INDEX IF NOT EXISTS ix_task_logs_occurred ON task_logs(occurred_at);
            CREATE INDEX IF NOT EXISTS ix_task_attachments_task ON task_attachments(task_id, created_at);
            CREATE INDEX IF NOT EXISTS ix_cabinets_parent ON cabinets(parent_id);
            CREATE INDEX IF NOT EXISTS ix_items_cabinet ON items(cabinet_id, name);
            CREATE INDEX IF NOT EXISTS ix_subtasks_task ON subtasks(task_id, sort_order);
            """;
        command.ExecuteNonQuery();
    }

    // 人物卡资料：头像、职位、部门、联系方式（旧库按列补齐，不影响已有数据）。
    private static void EnsurePersonProfileColumns(SqliteConnection connection)
    {
        EnsureColumn(connection, "persons", "avatar_path", "TEXT");
        EnsureColumn(connection, "persons", "title", "TEXT");
        EnsureColumn(connection, "persons", "department", "TEXT");
        EnsureColumn(connection, "persons", "phone", "TEXT");
        EnsureColumn(connection, "persons", "email", "TEXT");
    }

    // 附件从“复制副本”改为“链接原文件”：旧库把 stored_name 还原成副本的绝对路径后改名删除。
    private static void MigrateTaskAttachments(SqliteConnection connection)
    {
        if (!HasColumn(connection, "task_attachments", "stored_name"))
        {
            return;
        }

        EnsureColumn(connection, "task_attachments", "file_path", "TEXT NOT NULL DEFAULT ''");

        var legacyRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Buoy",
            "attachments");

        using var transaction = connection.BeginTransaction();

        var rows = new List<(string Id, string TaskId, string StoredName)>();
        using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText =
                """
                SELECT id, task_id, stored_name
                FROM task_attachments
                WHERE stored_name <> ''
                """;
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        foreach (var row in rows)
        {
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText =
                "UPDATE task_attachments SET file_path = $path WHERE id = $id AND file_path = ''";
            update.Parameters.AddWithValue("$path", Path.Combine(legacyRoot, row.TaskId, row.StoredName));
            update.Parameters.AddWithValue("$id", row.Id);
            update.ExecuteNonQuery();
        }

        transaction.Commit();
        DropColumnIfExists(connection, "task_attachments", "stored_name");
    }

    // v2.0：负责人/参与人从自由字符串改为人物卡引用（tasks.owner_id + members 存 JSON id 数组）。
    // 首次执行把已有字符串按名称去重建卡，之后用 settings 标记防重复。
    private static void MigratePersons(SqliteConnection connection)
    {
        using (var check = connection.CreateCommand())
        {
            // persons.migrated 丢失时，已有 owner_id 也说明迁移已完成，避免把 members 里的 JSON 当成姓名重建人物卡。
            check.CommandText =
                """
                SELECT (SELECT COUNT(*) FROM settings WHERE key = 'persons.migrated')
                     + (SELECT COUNT(*) FROM tasks WHERE owner_id IS NOT NULL)
                """;
            if (Convert.ToInt64(check.ExecuteScalar()) > 0)
            {
                return;
            }
        }

        using var transaction = connection.BeginTransaction();
        try
        {
            var persons = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var existing = connection.CreateCommand())
            {
                existing.Transaction = transaction;
                existing.CommandText = "SELECT id, TRIM(name) FROM persons ORDER BY sort_order, id";
                using var reader = existing.ExecuteReader();
                while (reader.Read())
                {
                    persons.TryAdd(reader.GetString(1), reader.GetString(0));
                }
            }

            var tasks = new List<(string Id, string? OwnerName, string MembersRaw)>();
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT id, TRIM(COALESCE(owner, '')), COALESCE(members, '') FROM tasks";
                using var reader = read.ExecuteReader();
                while (reader.Read())
                {
                    tasks.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetString(2)));
                }
            }

            string GetOrCreate(string name)
            {
                if (persons.TryGetValue(name, out var existing))
                {
                    return existing;
                }

                var id = Guid.NewGuid().ToString("N");
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText =
                    """
                    INSERT INTO persons (id, name, color, sort_order, created_at, updated_at)
                    VALUES ($id, $name, $color, $order, $created, $updated)
                    """;
                insert.Parameters.AddWithValue("$id", id);
                insert.Parameters.AddWithValue("$name", name);
                insert.Parameters.AddWithValue(
                    "$color", Cabinet.Palette[persons.Count % Cabinet.Palette.Length]);
                insert.Parameters.AddWithValue("$order", persons.Count + 1);
                insert.Parameters.AddWithValue("$created", FormatTime(DateTimeOffset.UtcNow));
                insert.Parameters.AddWithValue("$updated", FormatTime(DateTimeOffset.UtcNow));
                insert.ExecuteNonQuery();
                persons[name] = id;
                return id;
            }

            foreach (var (id, ownerName, membersRaw) in tasks)
            {
                // members 已是人物卡 id 数组（JSON）说明该任务迁移过，重跑时不要按姓名再改一遍。
                if (membersRaw.TrimStart().StartsWith('['))
                {
                    continue;
                }

                var ownerId = ownerName is { Length: > 0 } ? GetOrCreate(ownerName) : null;
                var memberIds = SplitMembers(membersRaw)
                    .Select(GetOrCreate)
                    .Where(mid => mid != ownerId)
                    .Distinct()
                    .ToList();

                using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = "UPDATE tasks SET owner_id = $owner, members = $members WHERE id = $id";
                update.Parameters.AddWithValue("$owner", (object?)ownerId ?? DBNull.Value);
                update.Parameters.AddWithValue(
                    "$members", memberIds.Count == 0 ? DBNull.Value : System.Text.Json.JsonSerializer.Serialize(memberIds));
                update.Parameters.AddWithValue("$id", id);
                update.ExecuteNonQuery();
            }

            Execute(connection, transaction,
                "INSERT INTO settings (key, value) VALUES ($key, $value)",
                ("$key", "persons.migrated"), ("$value", "1"));
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private static List<string> SplitMembers(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static void MigrateItems(SqliteConnection connection)
    {
        EnsureColumn(connection, "items", "category", "TEXT");
        EnsureColumn(connection, "items", "status", "TEXT NOT NULL DEFAULT '正常'");
        EnsureColumn(connection, "items", "photo", "TEXT");

        if (!HasColumn(connection, "items", "location"))
        {
            EnsureColumn(connection, "items", "cabinet_id", "INTEGER REFERENCES cabinets(id) ON DELETE CASCADE");
            EnsureColumn(connection, "items", "spot", "TEXT");
            return;
        }

        using var transaction = connection.BeginTransaction();
        try
        {
            EnsureColumn(connection, transaction, "items", "cabinet_id",
                "INTEGER REFERENCES cabinets(id) ON DELETE CASCADE");
            EnsureColumn(connection, transaction, "items", "spot", "TEXT");

            using (var dropIndex = connection.CreateCommand())
            {
                dropIndex.Transaction = transaction;
                dropIndex.CommandText = "DROP INDEX IF EXISTS ix_items_location";
                dropIndex.ExecuteNonQuery();
            }

            var locations = new List<string>();
            using (var read = connection.CreateCommand())
            {
                read.Transaction = transaction;
                read.CommandText = "SELECT TRIM(COALESCE(location, '')) FROM items ORDER BY rowid";
                using var reader = read.ExecuteReader();
                while (reader.Read())
                {
                    var name = reader.GetString(0);
                    if (name.Length == 0)
                    {
                        name = "未归档";
                    }

                    if (!locations.Contains(name))
                    {
                        locations.Add(name);
                    }
                }
            }

            var sortOrder = (int)ScalarLong(connection, transaction, "SELECT COALESCE(MAX(sort_order), 0) FROM cabinets");
            var colorIndex = (int)ScalarLong(connection, transaction, "SELECT COUNT(*) FROM cabinets");
            var now = FormatTime(DateTimeOffset.UtcNow);

            foreach (var name in locations)
            {
                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText =
                    """
                    INSERT INTO cabinets (name, color, sort_order, created_at, updated_at)
                    VALUES ($name, $color, $order, $created, $updated)
                    """;
                insert.Parameters.AddWithValue("$name", name);
                insert.Parameters.AddWithValue(
                    "$color", Cabinet.Palette[colorIndex++ % Cabinet.Palette.Length]);
                insert.Parameters.AddWithValue("$order", ++sortOrder);
                insert.Parameters.AddWithValue("$created", now);
                insert.Parameters.AddWithValue("$updated", now);
                insert.ExecuteNonQuery();
            }

            using (var assign = connection.CreateCommand())
            {
                assign.Transaction = transaction;
                assign.CommandText =
                    """
                    UPDATE items SET cabinet_id = (
                        SELECT id FROM cabinets
                        WHERE cabinets.name = CASE
                            WHEN TRIM(COALESCE(items.location, '')) = '' THEN '未归档'
                            ELSE TRIM(items.location) END
                        ORDER BY cabinets.id
                        LIMIT 1)
                    """;
                assign.ExecuteNonQuery();
            }

            DropColumnIfExists(connection, transaction, "items", "location");
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private static void MigrateCabinets(SqliteConnection connection)
    {
        EnsureColumn(connection, "cabinets", "parent_id",
            "INTEGER REFERENCES cabinets(id) ON DELETE CASCADE");
    }

    private static long ScalarLong(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static string FormatTime(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static bool HasColumn(SqliteConnection connection, string table, string column) =>
        HasColumn(connection, null, table, column);

    private static bool HasColumn(
        SqliteConnection connection, SqliteTransaction? transaction, string table, string column)
    {
        using var command = connection.CreateCommand();
        if (transaction is not null)
        {
            command.Transaction = transaction;
        }

        command.CommandText = $"PRAGMA table_info({table})";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void DropColumnIfExists(SqliteConnection connection, string table, string column) =>
        DropColumnIfExists(connection, null, table, column);

    private static void DropColumnIfExists(
        SqliteConnection connection, SqliteTransaction? transaction, string table, string column)
    {
        if (!HasColumn(connection, transaction, table, column))
        {
            return;
        }

        using var drop = connection.CreateCommand();
        if (transaction is not null)
        {
            drop.Transaction = transaction;
        }

        drop.CommandText = $"ALTER TABLE {table} DROP COLUMN {column}";
        drop.ExecuteNonQuery();
    }

    private static bool EnsureColumn(SqliteConnection connection, string table, string column, string definition) =>
        EnsureColumn(connection, null, table, column, definition);

    private static bool EnsureColumn(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string table,
        string column,
        string definition)
    {
        if (HasColumn(connection, transaction, table, column))
        {
            return false;
        }

        using var alter = connection.CreateCommand();
        if (transaction is not null)
        {
            alter.Transaction = transaction;
        }

        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
        alter.ExecuteNonQuery();
        return true;
    }

    private static void Seed(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();

        if (Scalar(connection, transaction, "SELECT COUNT(*) FROM lanes") == 0)
        {
            Execute(connection, transaction,
                "INSERT INTO lanes (name, color, sort_order) VALUES ($name, $color, $order)",
                ("$name", "默认泳道"), ("$color", "#4C8DFF"), ("$order", 1));
        }

        if (Scalar(connection, transaction, "SELECT COUNT(*) FROM stages") == 0)
        {
            var stages = new (string Name, string Color, bool Done, bool Locked, bool Reason)[]
            {
                ("待办", "#8B97AB", false, true, false),
                ("进行中", "#4C8DFF", false, false, false),
                ("阻塞", "#FF7A5C", false, false, true),
                ("已完成", "#33D69F", true, true, false)
            };

            for (var index = 0; index < stages.Length; index++)
            {
                Execute(connection, transaction,
                    """
                    INSERT INTO stages (name, color, sort_order, is_done, is_locked, requires_reason)
                    VALUES ($name, $color, $order, $done, $locked, $reason)
                    """,
                    ("$name", stages[index].Name), ("$color", stages[index].Color),
                    ("$order", index + 1), ("$done", stages[index].Done ? 1 : 0),
                    ("$locked", stages[index].Locked ? 1 : 0),
                    ("$reason", stages[index].Reason ? 1 : 0));
            }
        }

        transaction.Commit();
    }

    private static long Scalar(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static void Execute(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    private const string Schema =
        """
        CREATE TABLE IF NOT EXISTS lanes (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            color TEXT NOT NULL DEFAULT '#4C8DFF',
            sort_order INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS stages (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            color TEXT NOT NULL DEFAULT '#4C8DFF',
            sort_order INTEGER NOT NULL DEFAULT 0,
            is_done INTEGER NOT NULL DEFAULT 0,
            is_locked INTEGER NOT NULL DEFAULT 0,
            requires_reason INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS tasks (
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
            owner_id TEXT,
            members TEXT,
            completed_at TEXT,
            sort_order INTEGER NOT NULL DEFAULT 0,
            reason TEXT,
            card_color TEXT,
            archived_at TEXT
        );

        CREATE TABLE IF NOT EXISTS work_logs (
            id TEXT PRIMARY KEY,
            task_id TEXT REFERENCES tasks(id) ON DELETE SET NULL,
            occurred_at TEXT NOT NULL,
            minutes INTEGER NOT NULL DEFAULT 0,
            delta_qty REAL NOT NULL DEFAULT 0,
            note TEXT
        );

        CREATE TABLE IF NOT EXISTS task_logs (
            id TEXT PRIMARY KEY,
            task_id TEXT NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
            occurred_at TEXT NOT NULL,
            kind TEXT NOT NULL DEFAULT 'note',
            text TEXT NOT NULL,
            detail TEXT
        );

        CREATE TABLE IF NOT EXISTS task_attachments (
            id TEXT PRIMARY KEY,
            task_id TEXT NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
            file_name TEXT NOT NULL,
            file_path TEXT NOT NULL,
            size INTEGER NOT NULL DEFAULT 0,
            is_folder INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS subtasks (
            id TEXT PRIMARY KEY,
            task_id TEXT NOT NULL REFERENCES tasks(id) ON DELETE CASCADE,
            title TEXT NOT NULL,
            is_done INTEGER NOT NULL DEFAULT 0,
            done_at TEXT,
            sort_order INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS persons (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            color TEXT NOT NULL DEFAULT '#4C8DFF',
            note TEXT,
            avatar_path TEXT,
            title TEXT,
            department TEXT,
            phone TEXT,
            email TEXT,
            sort_order INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS cabinets (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            parent_id INTEGER REFERENCES cabinets(id) ON DELETE CASCADE,
            name TEXT NOT NULL,
            color TEXT NOT NULL DEFAULT '#4C8DFF',
            sort_order INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS items (
            id TEXT PRIMARY KEY,
            cabinet_id INTEGER NOT NULL REFERENCES cabinets(id) ON DELETE CASCADE,
            name TEXT NOT NULL,
            spot TEXT,
            quantity TEXT,
            note TEXT,
            category TEXT,
            status TEXT NOT NULL DEFAULT '正常',
            photo TEXT,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS settings (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """;
}
