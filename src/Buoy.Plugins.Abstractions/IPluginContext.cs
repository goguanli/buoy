using System.Windows;

namespace Buoy.Plugins;

public interface IPluginContext
{
    IBuoyQuery Buoy { get; }

    string StorageDirectory { get; }

    ResourceDictionary Theme { get; }
}

public interface IBuoyQuery
{
    int TotalTasks { get; }

    int DoneTasks { get; }

    int OpenTasks { get; }

    int OverdueTasks { get; }

    int UrgentTasks { get; }

    double OverallProgress { get; }
}