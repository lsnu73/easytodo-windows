using easyTodo.Core.Relations;
using Shouldly;
using Xunit;

namespace easyTodo.Core.Tests;

/// <summary>RailLayout：git-graph 图道线路驱动车道布局（迁移自 NextTodo rail.ts，用例镜像其 rail.test.ts）。</summary>
public class RailLayoutTests
{
    private static Guid Id(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    /// <summary>构造行序（下标即行号）与边列表（from → to，行号表述）。</summary>
    private static (List<Guid> Rows, List<(Guid From, Guid To)> Edges) Graph(int rowCount, params (int From, int To)[] edges)
    {
        var rows = Enumerable.Range(0, rowCount).Select(Id).ToList();
        return (rows, edges.Select(e => (Id(e.From), Id(e.To))).ToList());
    }

    [Fact]
    void Chain_uses_one_lane()
    {
        var (rows, edges) = Graph(4, (0, 1), (1, 2), (2, 3));
        var layout = RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes);
        layout.ShouldNotBeNull();
        layout.Lanes.ShouldBe(1);
    }

    [Fact]
    void FanOut_uses_two_lanes()
    {
        var (rows, edges) = Graph(6, (0, 1), (0, 2), (0, 3), (0, 4), (0, 5));
        var layout = RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes);
        layout.ShouldNotBeNull();
        layout.Lanes.ShouldBe(2);
        layout.Crossings.ShouldBe(0);
    }

    [Fact]
    void FanIn_uses_two_lanes()
    {
        var (rows, edges) = Graph(6, (0, 5), (1, 5), (2, 5), (3, 5), (4, 5));
        var layout = RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes);
        layout.ShouldNotBeNull();
        layout.Lanes.ShouldBe(2);
        layout.Crossings.ShouldBe(0);
    }

    [Fact]
    void FanOut_then_fanIn_uses_three_lanes_without_crossings()
    {
        var (rows, edges) = Graph(6, (0, 1), (0, 2), (0, 3), (0, 4), (1, 5), (2, 5), (3, 5), (4, 5));
        var layout = RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes);
        layout.ShouldNotBeNull();
        layout.Lanes.ShouldBe(3);
        layout.Crossings.ShouldBe(0);
        layout.Col.Count.ShouldBe(6);  // 每行都落列
    }

    [Fact]
    void Prefers_extra_lane_over_crossing()
    {
        // 若共用 0 的车道，0→2 的弯会横穿 1→3（NextTodo 用例注释）：宁可多开一条车道
        var (rows, edges) = Graph(4, (0, 2), (0, 3), (1, 3));
        var layout = RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes);
        layout.ShouldNotBeNull();
        layout.Crossings.ShouldBe(0);
        layout.Lanes.ShouldBe(3);
    }

    [Fact]
    void Over_limit_returns_null_and_prunes_fast()
    {
        // 125 源 × 125 目标 = 15625 条边，max=3 放不下 → 整体降级（place 超限立即剪枝，不大图全排）
        var (rows, edges) = Graph(250, Enumerable.Range(0, 125).SelectMany(i =>
            Enumerable.Range(125, 125).Select(j => (i, j))).ToArray());
        RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes).ShouldBeNull();

        // 3 任务链 max=1 恰好放得下
        var (chainRows, chainEdges) = Graph(3, (0, 1), (1, 2));
        RailLayout.Layout(chainRows, chainEdges, 1).ShouldNotBeNull();
    }

    [Fact]
    void Lane_never_passes_through_unrelated_circle_column()
    {
        // 不变式（NextTodo 随机 200 轮用例的确定性版本）：边沿车道下行时，中途各行的圆圈列不得落在该车道列上
        var (rows, edges) = Graph(6, (0, 1), (0, 2), (0, 3), (0, 4), (1, 5), (2, 5), (3, 5), (4, 5));
        var layout = RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes);
        layout.ShouldNotBeNull();
        foreach (var e in edges)
        {
            var ra = rows.IndexOf(e.From);
            var rb = rows.IndexOf(e.To);
            var lane = layout.Lane[e];
            for (var r = ra + 1; r < rb; r++)
                layout.Col[rows[r]].ShouldNotBe(lane, $"车道 {lane} 在第 {r} 行穿过无关节点的圆圈列");
        }
    }

    [Fact]
    void No_edges_returns_null()
    {
        var (rows, edges) = Graph(2);
        RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes).ShouldBeNull();
    }

    [Fact]
    void Backward_edge_is_skipped()
    {
        // 行序保证拓扑序；UpdatedAt 兜底序下可能出现「前置在后」的反序边——防御性跳过，不参与布局
        var (rows, edges) = Graph(3, (1, 2), (2, 0));
        var layout = RailLayout.Layout(rows, edges, RailLayout.DefaultMaxLanes);
        layout.ShouldNotBeNull();
        layout.Lane.Keys.ShouldContain((Id(1), Id(2)));
        layout.Lane.Count.ShouldBe(1);
    }
}
