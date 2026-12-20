using System;
using System.IO;
using System.Linq;
using Buoy.Data;
using Microsoft.Data.Sqlite;

namespace Buoy.Core.Tests;

public sealed class ItemRepositoryTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-test-{Guid.NewGuid():N}.db");

    private ItemRepository CreateRepository(out BuoyDatabase database)
    {
        database = new BuoyDatabase(_databasePath);
        database.Initialize();
        return new ItemRepository(database);
    }

    [Fact]
    public void AddCabinet_TrimsNameAndAppendsInOrder()
    {
        var repository = CreateRepository(out _);

        var first = repository.AddCabinet("  工作台 ", "#4C8DFF");
        var second = repository.AddCabinet("样品柜", "#B07CFF");

        var cabinets = repository.LoadCabinets();
        Assert.Equal(["工作台", "样品柜"], cabinets.Select(cabinet => cabinet.Name));
        Assert.Equal([1, 2], cabinets.Select(cabinet => cabinet.SortOrder));
        Assert.Equal("#4C8DFF", first.Color);
        Assert.Equal("#B07CFF", second.Color);
    }

    [Fact]
    public void AddCabinet_RejectsMissingName()
    {
        var repository = CreateRepository(out _);

        Assert.Throws<ArgumentException>(() => repository.AddCabinet("   ", "#4C8DFF"));
        Assert.Empty(repository.LoadCabinets());
    }

    [Fact]
    public void UpdateCabinet_ChangesNameAndColor()
    {
        var repository = CreateRepository(out _);
        var cabinet = repository.AddCabinet("工作台", "#4C8DFF");

        repository.UpdateCabinet(cabinet.Id, " 主工作台 ", "#33D69F", null);

        var reloaded = repository.LoadCabinets().Single();
        Assert.Equal("主工作台", reloaded.Name);
        Assert.Equal("#33D69F", reloaded.Color);
        Assert.Null(reloaded.ParentId);
        Assert.Equal(cabinet.CreatedAt, reloaded.CreatedAt);
    }

    [Fact]
    public void AddCabinet_SupportsNestedParentsWithPerParentOrder()
    {
        var repository = CreateRepository(out _);
        var root = repository.AddCabinet("工具柜", "#4C8DFF");
        var first = repository.AddCabinet("手工具", "#F5A524", root.Id);
        var second = repository.AddCabinet("电动工具", "#B07CFF", root.Id);
        var leaf = repository.AddCabinet("钻头", "#33D69F", first.Id);

        var cabinets = repository.LoadCabinets().ToDictionary(cabinet => cabinet.Name);
        Assert.Equal(root.Id, cabinets["手工具"].ParentId);
        Assert.Equal(root.Id, cabinets["电动工具"].ParentId);
        Assert.Equal(first.Id, cabinets["钻头"].ParentId);
        Assert.Equal(1, cabinets["手工具"].SortOrder);
        Assert.Equal(2, cabinets["电动工具"].SortOrder);
        Assert.Equal(1, cabinets["钻头"].SortOrder);
        Assert.Equal(leaf.Id, cabinets["钻头"].Id);
    }

    [Fact]
    public void UpdateCabinet_MovesBetweenParentsAndRejectsCycles()
    {
        var repository = CreateRepository(out _);
        var root = repository.AddCabinet("工具柜", "#4C8DFF");
        var child = repository.AddCabinet("手工具", "#F5A524", root.Id);
        var leaf = repository.AddCabinet("钻头", "#33D69F", child.Id);

        Assert.Throws<ArgumentException>(() => repository.UpdateCabinet(root.Id, "工具柜", "#4C8DFF", root.Id));
        Assert.Throws<ArgumentException>(() => repository.UpdateCabinet(root.Id, "工具柜", "#4C8DFF", leaf.Id));

        repository.UpdateCabinet(leaf.Id, "钻头", "#33D69F", root.Id);
        Assert.Equal(root.Id, repository.LoadCabinets().Single(cabinet => cabinet.Id == leaf.Id).ParentId);

        repository.UpdateCabinet(leaf.Id, "钻头", "#33D69F", null);
        Assert.Null(repository.LoadCabinets().Single(cabinet => cabinet.Id == leaf.Id).ParentId);
    }

    [Fact]
    public void DeleteCabinet_RemovesWholeSubtreeAndItsItems()
    {
        var repository = CreateRepository(out _);
        var root = repository.AddCabinet("工具柜", "#4C8DFF");
        var child = repository.AddCabinet("手工具", "#F5A524", root.Id);
        var leaf = repository.AddCabinet("钻头", "#33D69F", child.Id);
        var other = repository.AddCabinet("办公用品", "#B07CFF");

        repository.Add(root.Id, "卷尺", null, null, null);
        repository.Add(child.Id, "螺丝刀", null, null, null);
        repository.Add(leaf.Id, "麻花钻", null, null, null);
        repository.Add(other.Id, "订书机", null, null, null);

        repository.DeleteCabinet(root.Id);

        Assert.Equal(["办公用品"], repository.LoadCabinets().Select(cabinet => cabinet.Name));
        Assert.Equal(["订书机"], repository.Load().Select(item => item.Name));
        Assert.Equal(0, repository.CountIn(leaf.Id));
    }

    [Fact]
    public void AddAndUpdate_RoundTripPhotoFileName()
    {
        var repository = CreateRepository(out _);
        var cabinet = repository.AddCabinet("工作台", "#4C8DFF");

        var created = repository.Add(cabinet.Id, "游标卡尺", null, null, null, null, null, "photo-1.png");
        Assert.Equal("photo-1.png", repository.Load().Single().Photo);

        repository.Update(created.Id, cabinet.Id, "游标卡尺", null, null, null, null, null, " photo-2.jpg ");
        Assert.Equal("photo-2.jpg", repository.Load().Single().Photo);

        repository.Update(created.Id, cabinet.Id, "游标卡尺", null, null, null, null, null, null);
        Assert.Null(repository.Load().Single().Photo);
    }

    [Fact]
    public void Add_PersistsItemInCabinetAndTrimsFields()
    {
        var repository = CreateRepository(out _);
        var cabinet = repository.AddCabinet("工作台", "#4C8DFF");

        var created = repository.Add(cabinet.Id, "  游标卡尺 ", " 第 2 层 ", " 1 套 ", "   ");
        var reloaded = repository.Load().Single();

        Assert.Equal(created.Id, reloaded.Id);
        Assert.Equal(cabinet.Id, reloaded.CabinetId);
        Assert.Equal("游标卡尺", reloaded.Name);
        Assert.Equal("第 2 层", reloaded.Spot);
        Assert.Equal("1 套", reloaded.Quantity);
        Assert.Null(reloaded.Note);
        Assert.Equal(created.CreatedAt, reloaded.CreatedAt);
    }

    [Fact]
    public void Add_RejectsMissingNameOrCabinet()
    {
        var repository = CreateRepository(out _);
        var cabinet = repository.AddCabinet("工作台", "#4C8DFF");

        Assert.Throws<ArgumentException>(() => repository.Add(cabinet.Id, "  ", null, null, null));
        Assert.Throws<ArgumentException>(() => repository.Add(9999, "卡尺", null, null, null));
        Assert.Empty(repository.Load());
    }

    [Fact]
    public void Load_FiltersByCabinetAndOrdersByName()
    {
        var repository = CreateRepository(out _);
        var first = repository.AddCabinet("工作台", "#4C8DFF");
        var second = repository.AddCabinet("样品柜", "#B07CFF");

        repository.Add(first.Id, "B caliper", null, null, null);
        repository.Add(first.Id, "A screw", null, null, null);
        repository.Add(second.Id, "C fixture", null, null, null);

        Assert.Equal(
            ["A screw", "B caliper"],
            repository.Load(first.Id).Select(item => item.Name));
        Assert.Equal(
            ["C fixture"],
            repository.Load(second.Id).Select(item => item.Name));
        Assert.Equal(3, repository.Load().Count);
    }

    [Fact]
    public void Update_MovesItemAcrossCabinets()
    {
        var repository = CreateRepository(out _);
        var first = repository.AddCabinet("工作台", "#4C8DFF");
        var second = repository.AddCabinet("样品柜", "#B07CFF");
        var created = repository.Add(first.Id, "游标卡尺", "第 2 层", "1 套", "红色盒子");

        repository.Update(created.Id, second.Id, "游标卡尺", "第 1 层", "2 套", "带深度尺");

        Assert.Empty(repository.Load(first.Id));
        var moved = repository.Load(second.Id).Single();
        Assert.Equal(second.Id, moved.CabinetId);
        Assert.Equal("第 1 层", moved.Spot);
        Assert.Equal("2 套", moved.Quantity);
        Assert.Equal("带深度尺", moved.Note);
        Assert.Equal(created.CreatedAt, moved.CreatedAt);
    }

    [Fact]
    public void Delete_RemovesItem()
    {
        var repository = CreateRepository(out _);
        var cabinet = repository.AddCabinet("工作台", "#4C8DFF");
        var first = repository.Add(cabinet.Id, "卡尺", null, null, null);
        repository.Add(cabinet.Id, "热风枪", null, null, null);

        repository.Delete(first.Id);

        var item = repository.Load().Single();
        Assert.Equal("热风枪", item.Name);
    }

    [Fact]
    public void DeleteCabinet_RemovesItemsWithIt()
    {
        var repository = CreateRepository(out _);
        var first = repository.AddCabinet("工作台", "#4C8DFF");
        var second = repository.AddCabinet("样品柜", "#B07CFF");
        repository.Add(first.Id, "卡尺", null, null, null);
        repository.Add(first.Id, "螺丝", null, null, null);
        repository.Add(second.Id, "夹具", null, null, null);

        repository.DeleteCabinet(first.Id);

        Assert.Equal(["样品柜"], repository.LoadCabinets().Select(cabinet => cabinet.Name));
        Assert.Equal(["夹具"], repository.Load().Select(item => item.Name));
        Assert.Equal(0, repository.CountIn(first.Id));
    }

    [Fact]
    public void Initialize_MigratesLegacyLocationsIntoCabinets()
    {
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText =
                """
                CREATE TABLE items (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    location TEXT NOT NULL,
                    quantity TEXT,
                    note TEXT,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                CREATE INDEX ix_items_location ON items(location, name);
                INSERT INTO items VALUES
                    ('1', '卡尺', 'A 柜 · 第 2 层', '1 把', NULL, '2026-11-20T00:00:00.0000000+00:00', '2026-11-20T00:00:00.0000000+00:00'),
                    ('2', '螺丝', 'A 柜 · 第 2 层', '一盒', NULL, '2026-11-20T00:00:00.0000000+00:00', '2026-11-20T00:00:00.0000000+00:00'),
                    ('3', '热风枪', ' 左侧抽屉 ', NULL, NULL, '2026-11-20T00:00:00.0000000+00:00', '2026-11-20T00:00:00.0000000+00:00'),
                    ('4', '旧样件', '   ', NULL, NULL, '2026-11-20T00:00:00.0000000+00:00', '2026-11-20T00:00:00.0000000+00:00');
                """;
            create.ExecuteNonQuery();
        }

        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        var repository = new ItemRepository(database);

        var cabinets = repository.LoadCabinets();
        Assert.Equal(["A 柜 · 第 2 层", "左侧抽屉", "未归档"], cabinets.Select(cabinet => cabinet.Name));
        Assert.Equal(
            [Cabinet.Palette[0], Cabinet.Palette[1], Cabinet.Palette[2]],
            cabinets.Select(cabinet => cabinet.Color));

        var items = repository.Load();
        Assert.Equal(4, items.Count);
        Assert.Equal(cabinets[0].Id, items.Single(item => item.Name == "卡尺").CabinetId);
        Assert.Equal(cabinets[0].Id, items.Single(item => item.Name == "螺丝").CabinetId);
        Assert.Equal(cabinets[1].Id, items.Single(item => item.Name == "热风枪").CabinetId);
        Assert.Equal(cabinets[2].Id, items.Single(item => item.Name == "旧样件").CabinetId);

        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info(items)";
            using var reader = command.ExecuteReader();
            var columns = new List<string>();
            while (reader.Read())
            {
                columns.Add(reader.GetString(1));
            }

            Assert.DoesNotContain("location", columns, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("cabinet_id", columns, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("spot", columns, StringComparer.OrdinalIgnoreCase);
        }

        database.Initialize();
        Assert.Equal(3, repository.LoadCabinets().Count);
        Assert.Equal(4, repository.Load().Count);
    }

    [Fact]
    public void Initialize_UpgradesLegacyCabinetsWithoutParentColumn()
    {
        using (var connection = new SqliteConnection($"Data Source={_databasePath}"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText =
                """
                CREATE TABLE cabinets (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    name TEXT NOT NULL,
                    color TEXT NOT NULL DEFAULT '#4C8DFF',
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                INSERT INTO cabinets (name, color, sort_order, created_at, updated_at)
                VALUES ('旧柜', '#4C8DFF', 1, '2026-11-20T00:00:00.0000000+00:00', '2026-11-20T00:00:00.0000000+00:00');
                """;
            create.ExecuteNonQuery();
        }

        var database = new BuoyDatabase(_databasePath);
        database.Initialize();

        using var verify = new SqliteConnection($"Data Source={_databasePath}");
        verify.Open();

        using (var columns = verify.CreateCommand())
        {
            columns.CommandText = "PRAGMA table_info(cabinets)";
            using var reader = columns.ExecuteReader();
            var names = new List<string>();
            while (reader.Read())
            {
                names.Add(reader.GetString(1));
            }

            Assert.Contains("parent_id", names, StringComparer.OrdinalIgnoreCase);
        }

        using (var index = verify.CreateCommand())
        {
            index.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_cabinets_parent'";
            Assert.Equal(1L, (long)index.ExecuteScalar()!);
        }

        Assert.Contains("旧柜", new ItemRepository(database).LoadCabinets().Select(cabinet => cabinet.Name));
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