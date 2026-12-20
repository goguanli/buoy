namespace Buoy.Core;

public static class ProgressCalculator
{
    public static double Overall(IEnumerable<TaskItem> tasks, IReadOnlySet<long>? doneStageIds = null)
    {
        double sum = 0;
        var count = 0;

        foreach (var task in tasks)
        {
            sum += IsCompleted(task, doneStageIds) ? 100 : Math.Clamp(task.Progress, 0, 100);
            count++;
        }

        return count == 0 ? 0 : Math.Round(sum / count, 1);
    }

    public static BoardSummary Summarize(IEnumerable<TaskItem> tasks, IEnumerable<Stage> stages)
    {
        var taskList = tasks as IReadOnlyCollection<TaskItem> ?? tasks.ToList();
        var doneStageIds = stages.Where(stage => stage.IsDone).Select(stage => stage.Id).ToHashSet();

        var completed = 0;
        var inProgress = 0;
        foreach (var task in taskList)
        {
            if (IsCompleted(task, doneStageIds))
            {
                completed++;
            }
            else if (task.Progress > 0)
            {
                inProgress++;
            }
        }

        return new BoardSummary(taskList.Count, completed, inProgress, Overall(taskList, doneStageIds));
    }

    private static bool IsCompleted(TaskItem task, IReadOnlySet<long>? doneStageIds) =>
        task.CompletedAt is not null || (doneStageIds?.Contains(task.StageId) ?? false);
}