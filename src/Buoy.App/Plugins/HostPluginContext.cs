using System.Windows;
using Buoy.App.ViewModels;
using Buoy.Plugins;

namespace Buoy.App.Plugins;

internal sealed class HostPluginContext : IPluginContext
{
    public HostPluginContext(BoardViewModel viewModel, string storageDirectory)
    {
        Buoy = new BoardQuery(viewModel);
        StorageDirectory = storageDirectory;
    }

    public IBuoyQuery Buoy { get; }

    public string StorageDirectory { get; }

    public ResourceDictionary Theme => Application.Current.Resources;
}

internal sealed class BoardQuery : IBuoyQuery
{
    private readonly BoardViewModel _viewModel;

    public BoardQuery(BoardViewModel viewModel)
    {
        _viewModel = viewModel;
    }

    public int TotalTasks => _viewModel.TotalTasks;

    public int DoneTasks => _viewModel.DoneTasks;

    public int OpenTasks => _viewModel.OpenTasks;

    public int OverdueTasks => _viewModel.OverdueCount;

    public int UrgentTasks => _viewModel.UrgentCount;

    public double OverallProgress => _viewModel.OverallProgress;
}