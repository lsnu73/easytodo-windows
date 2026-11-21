namespace easyTodo.Core.Relations;

/// <summary>布局结果：Lanes=占用车道数；Col=任务→所在列（圆圈列）；Lane=边→所走车道列；Crossings=交叉数（选优诊断）。</summary>
public sealed record RailLayoutResult(
    int Lanes,
    IReadOnlyDictionary<Guid, int> Col,
    IReadOnlyDictionary<(Guid From, Guid To), int> Lane,
    int Crossings);

/// <summary>
/// git-graph 图道「线路驱动」车道布局（2026-11-21 迁移自 NextTodo apps/web/src/domain/rail.ts，MIT）。
/// 像地铁线路图那样合并线路：扇出边（一任务多后置）合成一条线从起点直落到最后一个后置行、中途逐个弯出；
/// 扇入边（多任务同一后置）共享车道汇入——「一对多」「多对一」只占两列，同级分支的并列关系由列呈现，
/// 不再像顺序链表。逐行贪心分配：任务落「结束于此行的最左车道」并释放；该行开始的线继承任务列或取最左空闲车道。
/// 4 种共享策略（扇出共享/扇入共享 × 组合）各跑一遍，能放进上限的候选取交叉最少、平手取车道最少；
/// 全部超限返回 null（调用方回退近似画法）。只输出列号索引，几何常量（行高/列距/圆心 x）留在视图层。
/// 行序须为拓扑序（前置行 &lt; 后置行）；反序边（UpdatedAt 兜底序下可能出现）防御性跳过。
/// </summary>
public static class RailLayout
{
    /// <summary>图道车道数上限（rail 宽度随实际车道数加宽；再复杂的图回退近似画法）。</summary>
    public const int DefaultMaxLanes = 3;

    private sealed class LineInfo
    {
        public int Start = int.MaxValue;          // 线的起点行（边起点最小行号）
        public int End = int.MinValue;            // 线的终点行（边终点最大行号）
        public readonly HashSet<Guid> From = [];  // 来源任务集（&gt;1 = 汇入线）
    }

    /// <summary>对行序 + 依赖边跑车道分配；放不进 maxLanes 或无边可画时返回 null。</summary>
    public static RailLayoutResult? Layout(IReadOnlyList<Guid> rows, IReadOnlyList<(Guid From, Guid To)> edges, int maxLanes)
    {
        var index = new Dictionary<Guid, int>(rows.Count);
        for (var r = 0; r < rows.Count; r++) index[rows[r]] = r;

        List<(Guid From, Guid To)> forward = [];
        foreach (var e in edges)
            if (index.TryGetValue(e.From, out var ra) && index.TryGetValue(e.To, out var rb) && ra < rb)
                forward.Add(e);
        if (forward.Count == 0) return null;

        var outs = new Dictionary<Guid, int>();
        foreach (var (a, _) in forward) outs[a] = outs.GetValueOrDefault(a) + 1;
        bool FanOut((Guid From, Guid To) e) => outs[e.From] > 1;

        // 4 种「线」共享策略（NextTodo rail.ts fits 表）：扇出边按起点并线、扇入边按终点并线，两两组合；
        // 同策略内放得下的候选取 (交叉数, 车道数) 最小者
        RailLayoutResult? best = null;
        for (var mode = 0; mode < 4; mode++)
        {
            string LineOf((Guid From, Guid To) e) => (mode, FanOut(e)) switch
            {
                (0, true) or (1, true) => $"from {e.From}",   // 扇出：起点所有出边并成一条线
                (0, false) or (2, false) => $"to {e.To}",     // 扇入：同一终点的边并成一条线
                (2, true) => $"{e.From}>{e.To}",              // 扇出不并线
                (1, false) => $"{e.From}>{e.To}",             // 扇入不并线
                _ => $"{e.From}>{e.To}",                      // mode 3：完全不并线
            };

            var placed = Place(rows, index, forward, LineOf, maxLanes);
            if (placed is null) continue;
            var (lanes, col, laneByLine) = placed.Value;

            var laneOfEdge = new Dictionary<(Guid From, Guid To), int>(forward.Count);
            foreach (var e in forward) laneOfEdge[e] = laneByLine[LineOf(e)];
            var crossings = Crossings(col, laneOfEdge, forward, index);

            if (best is null || crossings < best.Crossings
                || (crossings == best.Crossings && lanes < best.Lanes))
                best = new RailLayoutResult(lanes, col, laneOfEdge, crossings);
        }
        return best;
    }

    /// <summary>逐行贪心分配车道（NextTodo rail.ts place）：任务落「结束于此行的最左车道」并释放；
    /// 该行开始的线排序（非汇入优先、终点行近者优先），第一条非汇入线继承任务列直落，其余取最左空闲车道。</summary>
    private static (int Lanes, Dictionary<Guid, int> Col, Dictionary<string, int> LaneByLine)? Place(
        IReadOnlyList<Guid> list,
        Dictionary<Guid, int> index,
        IReadOnlyList<(Guid From, Guid To)> edges,
        Func<(Guid From, Guid To), string> lineOf,
        int max)
    {
        var lines = new Dictionary<string, LineInfo>();
        foreach (var e in edges)
        {
            var key = lineOf(e);
            if (!lines.TryGetValue(key, out var li))
            {
                li = new LineInfo();
                lines[key] = li;
            }
            li.Start = Math.Min(li.Start, index[e.From]);
            li.End = Math.Max(li.End, index[e.To]);
            li.From.Add(e.From);
        }
        bool Merges(string k) => lines[k].From.Count > 1;

        var starting = RowsOf(lines, list.Count, l => l.Start);
        var ending = RowsOf(lines, list.Count, l => l.End);

        var lane = new Dictionary<string, int>();
        var col = new Dictionary<Guid, int>();
        var taken = new Dictionary<int, string?>();  // 车道 → 占用线（释放后置 null，槽位仍计入长度）
        var takenLength = 0;                         // 对齐 JS 数组 length 语义（历史最大赋值下标 + 1）
        var lanes = 1;

        for (var r = 0; r < list.Count; r++)
        {
            var ends = ending[r];
            var c = ends.Count > 0 ? ends.Min(k => lane[k]) : Free(taken, null);
            col[list[r]] = c;
            foreach (var k in ends) taken[lane[k]] = null;

            var ordered = starting[r];
            ordered.Sort((x, y) =>
            {
                var mx = Merges(x) ? 1 : 0;
                var my = Merges(y) ? 1 : 0;
                return mx != my ? mx.CompareTo(my) : lines[x].End.CompareTo(lines[y].End);
            });
            for (var n = 0; n < ordered.Count; n++)
            {
                var k = ordered[n];
                var i = n == 0 && !Merges(k) && !Occupied(taken, c) ? c : Free(taken, c);
                if (i >= max) return null;  // 超限剪枝：一旦放不下立即放弃，不大图全排
                taken[i] = k;
                takenLength = Math.Max(takenLength, i + 1);
                lane[k] = i;
            }
            lanes = Math.Max(lanes, Math.Max(takenLength, c + 1));
            if (lanes > max) return null;
        }
        return (lanes, col, lane);
    }

    /// <summary>交叉计数（NextTodo rail.ts crossings）：弯（任务列 ≠ 线车道列的偏移）横穿中间列已有车道 span 的次数；
    /// 只用于候选布局间的相对比较，几何常量为名义值，与视图实际行高无关。</summary>
    private static int Crossings(
        IReadOnlyDictionary<Guid, int> col,
        IReadOnlyDictionary<(Guid From, Guid To), int> laneOfEdge,
        IReadOnlyList<(Guid From, Guid To)> edges,
        Dictionary<Guid, int> index)
    {
        const int Row = 64;       // 名义行高（NextTodo 几何基准）
        const int Half = Row / 2;
        const int BendWindow = 20;

        var runs = new Dictionary<int, List<(int Top, int Bottom)>>();
        foreach (var e in edges)
        {
            var l = laneOfEdge[e];
            var top = index[e.From] * Row + (col[e.From] == l ? Half : Row);
            var bottom = index[e.To] * Row + (col[e.To] == l ? Half : 0);
            if (!runs.TryGetValue(l, out var list)) runs[l] = list = [];
            list.Add((top, bottom));
        }
        var spans = new Dictionary<int, List<(int Top, int Bottom)>>();
        foreach (var (l, rs) in runs) spans[l] = Join(rs);

        var bends = new HashSet<(int Top, int A, int B)>();
        foreach (var e in edges)
        {
            var l = laneOfEdge[e];
            if (col[e.From] != l) bends.Add((index[e.From] * Row + Row - BendWindow, col[e.From], l));
            if (col[e.To] != l) bends.Add((index[e.To] * Row, col[e.To], l));
        }

        var next = new Dictionary<int, int>();
        var n = 0;
        foreach (var (top, a, b) in bends.OrderBy(x => x.Top))  // OrderBy 稳定，贴近 JS sort 语义
        {
            for (var c = Math.Min(a, b) + 1; c < Math.Max(a, b); c++)
            {
                var s = spans.GetValueOrDefault(c) ?? [];
                var i = next.GetValueOrDefault(c);
                while (i < s.Count && s[i].Bottom <= top) i++;
                next[c] = i;
                if (i < s.Count && s[i].Top < top + BendWindow) n++;
            }
        }
        return n;
    }

    /// <summary>区间合并（NextTodo rail.ts join）：每条车道被占用的纵向 span 按序并段。</summary>
    private static List<(int Top, int Bottom)> Join(List<(int Top, int Bottom)> runs)
    {
        var spans = new List<(int Top, int Bottom)>();
        foreach (var (t, u) in runs.OrderBy(x => x.Top))
        {
            if (spans.Count > 0 && t <= spans[^1].Bottom)
                spans[^1] = (spans[^1].Top, Math.Max(spans[^1].Bottom, u));
            else
                spans.Add((t, u));
        }
        return spans;
    }

    private static List<string>[] RowsOf(Dictionary<string, LineInfo> lines, int rowCount, Func<LineInfo, int> row)
    {
        var by = new List<string>[rowCount];
        for (var i = 0; i < rowCount; i++) by[i] = [];
        foreach (var (k, l) in lines) by[row(l)].Add(k);
        return by;
    }

    private static bool Occupied(Dictionary<int, string?> taken, int i) =>
        taken.TryGetValue(i, out var v) && v is not null;

    private static int Free(Dictionary<int, string?> taken, int? besides)
    {
        var i = 0;
        while (Occupied(taken, i) || (besides.HasValue && i == besides.Value)) i++;
        return i;
    }
}
