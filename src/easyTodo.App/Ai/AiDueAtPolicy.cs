using easyTodo.Core.TimeParsing;

namespace easyTodo.App.Ai;

/// <summary>AI 截止时间归一：用户只给出日期、没有具体时刻时，统一按当日 09:00；完全没有日期则保持 null。</summary>
public static class AiDueAtPolicy
{
    public static DateTimeOffset? Normalize(DateTimeOffset? modelDueAt, NaturalTimeResult localParse)
    {
        if (localParse.HasExplicitTime) return modelDueAt;
        if (modelDueAt is { } value)
            return new DateTimeOffset(value.Year, value.Month, value.Day, 9, 0, 0, value.Offset);
        return localParse.Time;
    }
}