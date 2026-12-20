namespace Buoy.Core;

public sealed record StageDraft(
    long Id,
    string Name,
    string Color,
    bool IsLocked,
    bool IsDone,
    bool RequiresReason = false,
    bool Removed = false);
