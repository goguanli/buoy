using System.Globalization;
using Buoy.Core;
using Microsoft.Data.Sqlite;

namespace Buoy.Data;

public sealed class ItemRepository(BuoyDatabase database)
{
    public IReadOnlyList<Cabinet> LoadCabinets()
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT id, parent_id, name, color, sort_order, created_at, updated_at
            FROM cabinets
            ORDER BY sort_order ASC, id ASC
            """;

        using var reader = command.ExecuteReader();
        var cabinets = new List<Cabinet>();
        while (reader.Read())
        {
            cabinets.Add(new Cabinet
            {
                Id = reader.GetInt64(0),
                ParentId = reader.IsDBNull(1) ? null : reader.GetInt64(1),
                Name = reader.GetString(2),
                Color = reader.GetString(3),
                SortOrder = reader.GetInt32(4),
                CreatedAt = ParseTime(reader.GetString(5)),
                UpdatedAt = ParseTime(reader.GetString(6))
            });
        }

        return cabinets;
    }

    public Cabinet AddCabinet(string name, string color, long? parentId = null)
    {
        name = RequireText(name, 30, "文件柜名称", nameof(name));
        color = NormalizeColor(color);
        var now = DateTimeOffset.UtcNow;

        using var connection = database.OpenConnection();
        if (parentId is not null)
        {
            EnsureCabinetExists(connection, parentId.Value);
        }

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO cabinets (parent_id, name, color, sort_order, created_at, updated_at)
            VALUES ($parent, $name, $color,
                (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM cabinets
                 WHERE ($parent IS NULL AND parent_id IS NULL) OR parent_id = $parent),
                $created, $updated)
            RETURNING id, sort_order
            """;
        command.Parameters.AddWithValue("$parent", (object?)parentId ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$color", color);
        command.Parameters.AddWithValue("$created", FormatTime(now));
        command.Parameters.AddWithValue("$updated", FormatTime(now));

        using var reader = command.ExecuteReader();
        reader.Read();
        return new Cabinet
        {
            Id = reader.GetInt64(0),
            ParentId = parentId,
            Name = name,
            Color = color,
            SortOrder = reader.GetInt32(1),
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void UpdateCabinet(long id, string name, string color, long? parentId)
    {
        name = RequireText(name, 30, "文件柜名称", nameof(name));
        color = NormalizeColor(color);

        using var connection = database.OpenConnection();
        EnsureCabinetExists(connection, id);
        if (parentId is not null)
        {
            EnsureCabinetExists(connection, parentId.Value);
            if (parentId.Value == id)
            {
                throw new ArgumentException("上级文件柜不能是自己。", nameof(parentId));
            }

            if (IsDescendant(connection, parentId.Value, id))
            {
                throw new ArgumentException("上级文件柜不能是自己的子文件柜。", nameof(parentId));
            }
        }

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE cabinets
            SET parent_id = $parent, name = $name, color = $color, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$parent", (object?)parentId ?? DBNull.Value);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$color", color);
        command.Parameters.AddWithValue("$updated", FormatTime(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void DeleteCabinet(long id)
    {
        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();

        using (var items = connection.CreateCommand())
        {
            items.Transaction = transaction;
            items.CommandText =
                """
                WITH RECURSIVE subtree(id) AS (
                    SELECT id FROM cabinets WHERE id = $id
                    UNION ALL
                    SELECT c.id FROM cabinets c JOIN subtree s ON c.parent_id = s.id
                )
                DELETE FROM items WHERE cabinet_id IN (SELECT id FROM subtree)
                """;
            items.Parameters.AddWithValue("$id", id);
            items.ExecuteNonQuery();
        }

        using (var cabinet = connection.CreateCommand())
        {
            cabinet.Transaction = transaction;
            cabinet.CommandText =
                """
                WITH RECURSIVE subtree(id) AS (
                    SELECT id FROM cabinets WHERE id = $id
                    UNION ALL
                    SELECT c.id FROM cabinets c JOIN subtree s ON c.parent_id = s.id
                )
                DELETE FROM cabinets WHERE id IN (SELECT id FROM subtree)
                """;
            cabinet.Parameters.AddWithValue("$id", id);
            cabinet.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlyList<Item> Load(long? cabinetId = null)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT i.id, i.cabinet_id, i.name, i.spot, i.quantity, i.note,
                   i.category, i.status, i.photo, i.created_at, i.updated_at
            FROM items i
            JOIN cabinets c ON c.id = i.cabinet_id
            WHERE $cabinetId IS NULL OR i.cabinet_id = $cabinetId
            ORDER BY c.sort_order ASC, c.id ASC, i.name COLLATE NOCASE ASC
            """;
        command.Parameters.AddWithValue("$cabinetId", (object?)cabinetId ?? DBNull.Value);

        using var reader = command.ExecuteReader();
        var items = new List<Item>();
        while (reader.Read())
        {
            items.Add(new Item
            {
                Id = reader.GetString(0),
                CabinetId = reader.GetInt64(1),
                Name = reader.GetString(2),
                Spot = reader.IsDBNull(3) ? null : reader.GetString(3),
                Quantity = reader.IsDBNull(4) ? null : reader.GetString(4),
                Note = reader.IsDBNull(5) ? null : reader.GetString(5),
                Category = reader.IsDBNull(6) ? null : reader.GetString(6),
                Status = reader.IsDBNull(7) ? ItemStatus.Normal : reader.GetString(7),
                Photo = reader.IsDBNull(8) ? null : reader.GetString(8),
                CreatedAt = ParseTime(reader.GetString(9)),
                UpdatedAt = ParseTime(reader.GetString(10))
            });
        }

        return items;
    }

    public Item Add(
        long cabinetId,
        string name,
        string? spot,
        string? quantity,
        string? note,
        string? category = null,
        string? status = null,
        string? photo = null)
    {
        name = RequireText(name, 60, "物品名称", nameof(name));
        spot = Normalize(spot, 60, "柜内位置", nameof(spot));
        quantity = Normalize(quantity, 20, "数量", nameof(quantity));
        note = Normalize(note, 200, "备注", nameof(note));
        category = Normalize(category, 20, "分类", nameof(category));
        status = ItemStatus.Normalize(status);
        photo = NormalizePhoto(photo);

        var now = DateTimeOffset.UtcNow;
        var item = new Item
        {
            Id = Guid.NewGuid().ToString("N"),
            CabinetId = cabinetId,
            Name = name,
            Spot = spot,
            Quantity = quantity,
            Note = note,
            Category = category,
            Status = status,
            Photo = photo,
            CreatedAt = now,
            UpdatedAt = now
        };

        using var connection = database.OpenConnection();
        EnsureCabinetExists(connection, cabinetId);

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO items (id, cabinet_id, name, spot, quantity, note,
                               category, status, photo, created_at, updated_at)
            VALUES ($id, $cabinet, $name, $spot, $quantity, $note,
                    $category, $status, $photo, $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$cabinet", cabinetId);
        command.Parameters.AddWithValue("$name", item.Name);
        command.Parameters.AddWithValue("$spot", (object?)item.Spot ?? DBNull.Value);
        command.Parameters.AddWithValue("$quantity", (object?)item.Quantity ?? DBNull.Value);
        command.Parameters.AddWithValue("$note", (object?)item.Note ?? DBNull.Value);
        command.Parameters.AddWithValue("$category", (object?)item.Category ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", item.Status);
        command.Parameters.AddWithValue("$photo", (object?)item.Photo ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", FormatTime(now));
        command.Parameters.AddWithValue("$updated", FormatTime(now));
        command.ExecuteNonQuery();

        return item;
    }

    public void Update(
        string id,
        long cabinetId,
        string name,
        string? spot,
        string? quantity,
        string? note,
        string? category = null,
        string? status = null,
        string? photo = null)
    {
        name = RequireText(name, 60, "物品名称", nameof(name));
        spot = Normalize(spot, 60, "柜内位置", nameof(spot));
        quantity = Normalize(quantity, 20, "数量", nameof(quantity));
        note = Normalize(note, 200, "备注", nameof(note));
        category = Normalize(category, 20, "分类", nameof(category));
        status = ItemStatus.Normalize(status);
        photo = NormalizePhoto(photo);

        using var connection = database.OpenConnection();
        EnsureCabinetExists(connection, cabinetId);

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE items
            SET cabinet_id = $cabinet, name = $name, spot = $spot, quantity = $quantity,
                note = $note, category = $category, status = $status, photo = $photo,
                updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$cabinet", cabinetId);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$spot", (object?)spot ?? DBNull.Value);
        command.Parameters.AddWithValue("$quantity", (object?)quantity ?? DBNull.Value);
        command.Parameters.AddWithValue("$note", (object?)note ?? DBNull.Value);
        command.Parameters.AddWithValue("$category", (object?)category ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$photo", (object?)photo ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", FormatTime(DateTimeOffset.UtcNow));
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM items WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void DeleteMany(IEnumerable<string> ids)
    {
        var list = ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
        if (list.Count == 0)
        {
            return;
        }

        using var connection = database.OpenConnection();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        var names = new List<string>(list.Count);
        for (var index = 0; index < list.Count; index++)
        {
            var name = $"$id{index}";
            names.Add(name);
            command.Parameters.AddWithValue(name, list[index]);
        }

        command.CommandText = $"DELETE FROM items WHERE id IN ({string.Join(", ", names)})";
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public int CountIn(long cabinetId)
    {
        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM items WHERE cabinet_id = $id";
        command.Parameters.AddWithValue("$id", cabinetId);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void EnsureCabinetExists(SqliteConnection connection, long cabinetId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM cabinets WHERE id = $id";
        command.Parameters.AddWithValue("$id", cabinetId);
        if (command.ExecuteScalar() is null)
        {
            throw new ArgumentException("所属文件柜不存在。", nameof(cabinetId));
        }
    }

    private static bool IsDescendant(SqliteConnection connection, long candidateId, long ancestorId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            WITH RECURSIVE subtree(id) AS (
                SELECT id FROM cabinets WHERE id = $ancestor
                UNION ALL
                SELECT c.id FROM cabinets c JOIN subtree s ON c.parent_id = s.id
            )
            SELECT 1 FROM subtree WHERE id = $candidate LIMIT 1
            """;
        command.Parameters.AddWithValue("$ancestor", ancestorId);
        command.Parameters.AddWithValue("$candidate", candidateId);
        return command.ExecuteScalar() is not null;
    }

    private static string? NormalizePhoto(string? photo)
    {
        if (string.IsNullOrWhiteSpace(photo))
        {
            return null;
        }

        photo = photo.Trim();
        return photo.Length > 120 ? null : photo;
    }

    private static string RequireText(string value, int maxLength, string label, string paramName)
    {
        value = (value ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            throw new ArgumentException($"{label}不能为空。", paramName);
        }

        if (value.Length > maxLength)
        {
            throw new ArgumentException($"{label}不能超过 {maxLength} 个字符。", paramName);
        }

        return value;
    }

    private static string? Normalize(string? value, int maxLength, string label, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        value = value.Trim();
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"{label}不能超过 {maxLength} 个字符。", paramName);
        }

        return value;
    }

    private static string NormalizeColor(string? color)
    {
        color = (color ?? string.Empty).Trim().ToUpperInvariant();
        return color.Length == 7 && color[0] == '#' ? color : Cabinet.Palette[0];
    }

    private static string FormatTime(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}