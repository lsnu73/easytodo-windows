namespace easyTodo.Core.TimeParsing;

/// <summary>被解析出的词在原文中的类别（输入区按类别分色高亮）。</summary>
public enum NaturalTokenKind
{
    /// <summary>日期 / 时刻词。</summary>
    Time,

    /// <summary>提醒词（提前 N 分钟、提醒我 …）。</summary>
    Reminder,

    /// <summary>重复词（每天、每周、只工作日 …）。</summary>
    Recurrence,
}

/// <summary>解析命中的词在原始输入文本中的位置（按字符索引，左闭右开）。</summary>
public readonly record struct NaturalTokenSpan(int Start, int Length, NaturalTokenKind Kind)
{
    public int End => Start + Length;
}

/// <summary>把原文按「命中的词 / 未命中的普通文字」切成分段，供输入区高亮与标题预览共用（纯函数）。</summary>
public static class NaturalTextSegments
{
    /// <summary>分段结果：<see cref="Kind"/> 为 null 表示没被解析的普通文字（会留在标题里）。</summary>
    public readonly record struct Segment(string Text, NaturalTokenKind? Kind);

    /// <summary>
    /// 按位置切分整段文本；命中词重叠时先出现的词优先（后出现的词只保留未重叠部分）。
    /// 越界与空词直接丢弃，保证分段首尾相接覆盖全文。
    /// </summary>
    public static IReadOnlyList<Segment> Build(string text, IEnumerable<NaturalTokenSpan> tokens)
    {
        var result = new List<Segment>();
        if (text.Length == 0) return result;

        var ordered = tokens
            .Where(token => token.Length > 0 && token.Start < text.Length && token.End > 0)
            .OrderBy(token => token.Start)
            .ThenByDescending(token => token.Length)
            .ToList();

        var cursor = 0;
        foreach (var token in ordered)
        {
            var start = Math.Max(token.Start, cursor);
            var end = Math.Min(token.End, text.Length);
            if (end <= start) continue;
            if (start > cursor) result.Add(new Segment(text[cursor..start], null));
            result.Add(new Segment(text[start..end], token.Kind));
            cursor = end;
        }
        if (cursor < text.Length) result.Add(new Segment(text[cursor..], null));
        return result;
    }

    /// <summary>未命中的普通文字拼接结果（等价于剔除全部命中词后的标题）。</summary>
    public static string PlainText(string text, IEnumerable<NaturalTokenSpan> tokens) =>
        string.Concat(Build(text, tokens).Where(segment => segment.Kind is null).Select(segment => segment.Text));
}
