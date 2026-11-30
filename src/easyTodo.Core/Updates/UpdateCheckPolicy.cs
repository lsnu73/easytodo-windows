namespace easyTodo.Core.Updates;

public static class UpdateCheckPolicy
{
    public static bool ShouldCheck(
        bool enabled,
        DateTimeOffset now,
        DateTimeOffset? lastCheckedAt,
        TimeSpan minimumInterval)
    {
        if (!enabled)
        {
            return false;
        }

        return lastCheckedAt is null || now - lastCheckedAt.Value >= minimumInterval;
    }
}
