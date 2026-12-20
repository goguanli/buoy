using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Buoy.App.ViewModels;
using Buoy.Data;

namespace Buoy.App.Tests;

public sealed class ItemCabinetFeatureTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"buoy-item-feature-{Guid.NewGuid():N}.db");

    [Fact]
    public void UncategorizedItemShowsInAllItems()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var cabinet = viewModel.AddCabinet("工具柜", null);
            Assert.NotNull(cabinet);
            var item = viewModel.AddItem(cabinet!.Id, "卷尺", null, null, null, null, null);
            Assert.NotNull(item);
            viewModel.SelectCabinet(0);

            return new
            {
                AllCount = viewModel.ItemAllCount,
                Visible = viewModel.VisibleItems.Select(v => v.Name).ToArray(),
                IsAllMode = viewModel.IsItemAllMode
            };
        });

        Assert.Equal(1, result.AllCount);
        Assert.Equal(["卷尺"], result.Visible);
        Assert.True(result.IsAllMode);
    }

    [Fact]
    public void UncategorizedItemVisibleAfterCreatingAnotherWithCategory()
    {
        var visible = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var cabinet = viewModel.AddCabinet("工具柜", null);
            viewModel.AddItem(cabinet!.Id, "卷尺", null, null, null, null, null);
            viewModel.AddItem(cabinet.Id, "螺丝刀", null, null, null, "工具", null);

            return viewModel.VisibleItems.Select(v => v.Name).ToArray();
        });

        Assert.Equal(2, visible.Length);
        Assert.Contains("卷尺", visible);
        Assert.Contains("螺丝刀", visible);
    }

    [Fact]
    public void AddingUncategorizedItemClearsBlockingCategoryFilter()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var cabinet = viewModel.AddCabinet("工具柜", null);
            viewModel.AddItem(cabinet!.Id, "螺丝刀", null, null, null, "工具", null);
            viewModel.SelectedCategoryFilter = viewModel.ItemCategoryFilters
                .Single(filter => filter.Value == "工具");

            var item = viewModel.AddItem(cabinet.Id, "卷尺", null, null, null, null, null);
            Assert.NotNull(item);

            return new
            {
                Filter = viewModel.SelectedCategoryFilter.Label,
                Visible = viewModel.VisibleItems.Select(v => v.Name).ToArray()
            };
        });

        Assert.Equal("全部分类", result.Filter);
        Assert.Contains("卷尺", result.Visible);
    }

    [Fact]
    public void AddingItemClearsSearchThatWouldHideIt()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var cabinet = viewModel.AddCabinet("工具柜", null);
            viewModel.SetItemSearch("不存在的东西");

            var item = viewModel.AddItem(cabinet!.Id, "卷尺", null, null, null, null, null);
            Assert.NotNull(item);

            return new
            {
                Search = viewModel.ItemSearch,
                Visible = viewModel.VisibleItems.Select(v => v.Name).ToArray()
            };
        });

        Assert.Equal("", result.Search);
        Assert.Contains("卷尺", result.Visible);
    }

    [Fact]
    public void UncategorizedFilterOptionShowsOnlyUncategorizedItems()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var cabinet = viewModel.AddCabinet("工具柜", null);
            viewModel.AddItem(cabinet!.Id, "螺丝刀", null, null, null, "工具", null);
            viewModel.AddItem(cabinet.Id, "卷尺", null, null, null, null, null);

            var uncategorized = viewModel.ItemCategoryFilters
                .Single(filter => filter.Value == "__uncategorized__");
            viewModel.SelectedCategoryFilter = uncategorized;

            return new
            {
                Label = uncategorized.Label,
                Visible = viewModel.VisibleItems.Select(v => v.Name).ToArray()
            };
        });

        Assert.Equal("未分类", result.Label);
        Assert.Equal(["卷尺"], result.Visible);
    }

    [Fact]
    public void AddingItemJumpsToPageContainingIt()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var cabinet = viewModel.AddCabinet("工具柜", null);
            viewModel.SelectedPageSize = viewModel.ItemPageSizes.Single(option => option.Value == "10");
            viewModel.SelectedSortOption = viewModel.ItemSortOptions.Single(option => option.Value == "name");
            for (var index = 1; index <= 10; index++)
            {
                viewModel.AddItem(cabinet!.Id, $"物品{index:00}", null, null, null, null, null);
            }

            viewModel.AddItem(cabinet!.Id, "物品99", null, null, null, null, null);

            return new
            {
                PageText = viewModel.ItemPageText,
                Visible = viewModel.VisibleItems.Select(v => v.Name).ToArray()
            };
        });

        Assert.Equal("2 / 2", result.PageText);
        Assert.Equal(["物品99"], result.Visible);
    }

    [Fact]
    public void NestedCabinetsBuildTreeWithPathsAndSubCabinets()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var root = viewModel.AddCabinet("工具柜", null);
            var hand = viewModel.AddCabinet("手工具", null, root!.Id);
            var drill = viewModel.AddCabinet("钻头", null, hand!.Id);

            var tree = viewModel.Cabinets
                .Select(cabinet => (cabinet.Name, cabinet.Depth, cabinet.DisplayPath, cabinet.HasChildren))
                .ToArray();

            viewModel.SelectCabinet(hand.Id);
            var selectedName = viewModel.SelectedCabinetName;
            var subs = viewModel.SubCabinets.Select(cabinet => cabinet.Name).ToArray();
            var tileIds = viewModel.SubCabinetTiles.Select(cabinet => cabinet.Id).ToArray();

            viewModel.SelectCabinet(drill!.Id);
            var leafName = viewModel.SelectedCabinetName;
            var leafSubs = viewModel.SubCabinets.Count;

            return new { Tree = tree, SelectedName = selectedName, Subs = subs, TileIds = tileIds, LeafName = leafName, LeafSubs = leafSubs };
        });

        Assert.Equal(["工具柜", "手工具", "钻头"], result.Tree.Select(row => row.Name));
        Assert.Equal([0, 1, 2], result.Tree.Select(row => row.Depth));
        Assert.Equal(["工具柜", "工具柜 / 手工具", "工具柜 / 手工具 / 钻头"], result.Tree.Select(row => row.DisplayPath));
        Assert.Equal([true, true, false], result.Tree.Select(row => row.HasChildren));
        Assert.Equal("工具柜 / 手工具", result.SelectedName);
        Assert.Equal(["钻头"], result.Subs);
        Assert.Equal(2, result.TileIds.Length);
        Assert.Equal(0, result.TileIds[^1]);
        Assert.Equal("工具柜 / 手工具 / 钻头", result.LeafName);
        Assert.Equal(0, result.LeafSubs);
    }

    [Fact]
    public void ToggleCabinetCollapsesAndExpandsSubtree()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var root = viewModel.AddCabinet("工具柜", null);
            viewModel.AddCabinet("手工具", null, root!.Id);

            viewModel.ToggleCabinet(root.Id);
            var collapsed = viewModel.Cabinets.Select(cabinet => cabinet.Name).ToArray();

            viewModel.ToggleCabinet(root.Id);
            var expanded = viewModel.Cabinets.Select(cabinet => cabinet.Name).ToArray();

            return new { Collapsed = collapsed, Expanded = expanded };
        });

        Assert.Equal(["工具柜"], result.Collapsed);
        Assert.Equal(["工具柜", "手工具"], result.Expanded);
    }

    [Fact]
    public void AddingItemSwitchesSelectionToItsCabinet()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var first = viewModel.AddCabinet("工具柜", null);
            var second = viewModel.AddCabinet("零件柜", null);
            viewModel.SelectCabinet(first!.Id);

            viewModel.AddItem(second!.Id, "螺栓", null, null, null, null, null);

            return new
            {
                SelectedName = viewModel.SelectedCabinetName,
                SecondSelected = viewModel.Cabinets.Single(cabinet => cabinet.Id == second.Id).IsSelected,
                Visible = viewModel.VisibleItems.Select(v => v.Name).ToArray()
            };
        });

        Assert.Equal("零件柜", result.SelectedName);
        Assert.True(result.SecondSelected);
        Assert.Equal(["螺栓"], result.Visible);
    }

    [Fact]
    public void AddingFirstItemRaisesItemListVisible()
    {
        var result = RunSta(() =>
        {
            var viewModel = CreateBoard();
            var cabinet = viewModel.AddCabinet("工具柜", null);
            var raised = new List<string>();
            viewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
            viewModel.AddItem(cabinet!.Id, "卷尺", null, null, null, null, null);

            return (Notified: raised.Contains(nameof(viewModel.ItemListVisible)), viewModel.ItemListVisible);
        });

        Assert.True(result.Notified);
        Assert.True(result.ItemListVisible);
    }

    private BoardViewModel CreateBoard()
    {
        var database = new BuoyDatabase(_databasePath);
        database.Initialize();
        return new BoardViewModel(
            new BoardRepository(database),
            new ItemRepository(database),
            new SettingsRepository(database));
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
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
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
