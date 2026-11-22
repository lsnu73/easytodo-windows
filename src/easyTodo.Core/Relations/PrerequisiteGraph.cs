using easyTodo.Core.Models;
using TaskStatus = easyTodo.Core.Models.TaskStatus;

namespace easyTodo.Core.Relations;

/// <summary>
/// 前置要求 DAG（Core 纯函数，与单父树两套边独立——INV-007 的树约束不因前置边改变）：
/// 一个任务可以有多个前置要求。2026-11-21 画布化放宽（用户口径「画布给一个代办添加多个前置代办」）：
/// 不再限 Kind=Step / 同父兄弟 / 必须有父——任意两个未删除任务之间均可建前置边（画布是跨树 DAG 编辑面）；
/// 禁止自引用 / 重复 / 缺失 / 已删除任务作前置；沿前置边禁止成环（含 MaxDepth 防御）。
/// 解锁语义：全部前置（存在且未删除者）已完成才可做；前置缺失/已删除（墓碑）视为满足，不阻塞。
/// </summary>
public static class PrerequisiteGraph
{
    /// <summary>校验失败原因。</summary>
    public enum SetPrerequisitesError
    {
        None,
        TargetMissing,        // 目标任务不存在
        TargetDeleted,        // 目标任务已删除（墓碑）
        SelfReference,        // 前置包含任务自己
        Duplicate,            // 前置重复
        PrerequisiteMissing,  // 前置任务不存在
        PrerequisiteDeleted,  // 前置任务已删除（墓碑）
        Cycle,                // 沿前置边成环（含超长链防御）
    }

    /// <summary>前置边最大深度防线（脏数据/超长链保护，与 TaskRelationValidator.MaxDepth 同口径）。</summary>
    public const int MaxDepth = 64;

    /// <summary>
    /// 校验「把 targetId 的前置要求设为 prerequisiteIds」是否合法（目标的前置边按传入列表整体替换）。
    /// 2026-11-21 放宽：目标/前置不限 Kind、不限同父、顶层任务也可有前置（画布跨树 DAG）。
    /// </summary>
    public static SetPrerequisitesError ValidateSetPrerequisites(IReadOnlyList<TodoTask> tasks, Guid id, IReadOnlyList<Guid> prerequisiteIds)
    {
        var byId = Index(tasks);
        if (!byId.TryGetValue(id, out var target)) return SetPrerequisitesError.TargetMissing;
        if (target.DeletedAt is not null) return SetPrerequisitesError.TargetDeleted;

        var seen = new HashSet<Guid>();
        foreach (var prereqId in prerequisiteIds)
        {
            if (prereqId == id) return SetPrerequisitesError.SelfReference;
            if (!seen.Add(prereqId)) return SetPrerequisitesError.Duplicate;
            if (!byId.TryGetValue(prereqId, out var prereq)) return SetPrerequisitesError.PrerequisiteMissing;
            if (prereq.DeletedAt is not null) return SetPrerequisitesError.PrerequisiteDeleted;
        }

        return CreatesCycle(byId, id, prerequisiteIds)
            ? SetPrerequisitesError.Cycle
            : SetPrerequisitesError.None;
    }

    /// <summary>
    /// 目标的前置传递闭包（沿前置边 DFS，不含 id 自身；深度超 MaxDepth 收敛截断）。
    /// includeUnavailable = false（默认）时过滤缺失/已删除的 id；true 时保留原始引用（供同步/诊断）。
    /// </summary>
    public static IReadOnlyList<Guid> TransitivePrerequisites(IReadOnlyList<TodoTask> tasks, Guid id, bool includeUnavailable = false)
    {
        var byId = Index(tasks);
        var result = new List<Guid>();
        var visited = new HashSet<Guid> { id };

        Collect(byId, id, result, visited, 0);

        if (!includeUnavailable)
            result.RemoveAll(pid => !byId.TryGetValue(pid, out var t) || t.DeletedAt is not null);
        return result;
    }

    /// <summary>
    /// 以 id 为前置（直接或传递）的任务集合（沿前置边反向 BFS 闭包，不含 id 自身）。
    /// includeUnavailable = false（默认）时过滤缺失/已删除的 id（与 TransitivePrerequisites 同口径）。
    /// </summary>
    public static IReadOnlyList<Guid> TransitiveDependents(IReadOnlyList<TodoTask> tasks, Guid id, bool includeUnavailable = false)
    {
        var byId = Index(tasks);
        var result = new List<Guid>();
        var visited = new HashSet<Guid> { id };
        var queue = new Queue<Guid>();
        queue.Enqueue(id);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var t in byId.Values)
            {
                if (!t.PrerequisiteIds.Contains(cur) || !visited.Add(t.Id)) continue;
                result.Add(t.Id);
                queue.Enqueue(t.Id);
            }
        }

        if (!includeUnavailable)
            result.RemoveAll(did => !byId.TryGetValue(did, out var t) || t.DeletedAt is not null);
        return result;
    }

    /// <summary>
    /// 任意任务集合的「前置就绪」分层排序：集合内前置均已放置者先浮，层内 UpdatedAt 升序；
    /// 集合外前置不参与排序（与 TopologicalOrderChildren.Ready 同口径）；环/脏数据兜底：剩余按
    /// UpdatedAt 收敛输出，绝不死循环。返回按层分组（层序即展示序）——详情纸 DAG 时间线车道与
    /// 画布背纸 DAG 自动布局共用（同一口径）。
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<TodoTask>> LayerTopologicalOrder(IReadOnlyList<TodoTask> set)
    {
        var inSet = set.Select(t => t.Id).ToHashSet();
        var remaining = set.OrderBy(t => t.UpdatedAt).ToList();
        var layers = new List<IReadOnlyList<TodoTask>>();
        var placed = new HashSet<Guid>();
        while (remaining.Count > 0)
        {
            var layer = remaining.Where(n => n.PrerequisiteIds.All(pid => !inSet.Contains(pid) || placed.Contains(pid))).ToList();
            if (layer.Count == 0)
            {
                layers.Add(remaining.OrderBy(t => t.UpdatedAt).ToList()); // 环兜底：剩余全部收敛输出
                break;
            }
            layers.Add(layer);
            foreach (var n in layer) placed.Add(n.Id);
            remaining = remaining.Where(n => !placed.Contains(n.Id)).ToList();
        }
        return layers;
    }

    /// <summary>
    /// 前置连通闭包（双向，2026-11-22）：从 id 沿 PrerequisiteIds 与「以其为前置的边」双向扩散，
    /// 收与 id 连通的整族（含 id 自身）；缺失/墓碑任务跳过。分步家族的统一口径——画布放置带出
    /// （CanvasViewModel.StepFamilyIds）、列表「i/N」序号（TaskListViewModel）、详情 DAG 时间线节点集
    /// （DetailViewModel.BuildDagTimeline：已完成的远方前置也要可见，不隐藏）共用。
    /// </summary>
    public static IReadOnlyList<Guid> ConnectedComponent(IReadOnlyList<TodoTask> tasks, Guid id)
    {
        var byId = tasks.Where(t => t.DeletedAt is null).ToDictionary(t => t.Id);
        if (!byId.ContainsKey(id)) return [id];
        var seen = new HashSet<Guid> { id };
        var queue = new Queue<Guid>();
        queue.Enqueue(id);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var next in byId[cur].PrerequisiteIds)
                if (byId.ContainsKey(next) && seen.Add(next)) queue.Enqueue(next);
            foreach (var t in byId.Values)
                if (t.PrerequisiteIds.Contains(cur) && seen.Add(t.Id)) queue.Enqueue(t.Id);
        }
        return [.. seen];
    }

    /// <summary>
    /// id 的父任务祖先链（ParentTaskId 逐级上溯到根，不含 id 自身）。
    /// includeUnavailable = false（默认）时过滤缺失/已删除的祖先。
    /// </summary>
    public static IReadOnlyList<Guid> AncestorIds(IReadOnlyList<TodoTask> tasks, Guid id, bool includeUnavailable = false)
    {
        var byId = Index(tasks);
        var result = new List<Guid>();
        var visited = new HashSet<Guid> { id };
        var cursor = byId.TryGetValue(id, out var start) ? start.ParentTaskId : null;
        var depth = 0;
        while (cursor is { } pid && depth++ < MaxDepth && visited.Add(pid))
        {
            result.Add(pid);
            cursor = byId.TryGetValue(pid, out var parent) ? parent.ParentTaskId : null;
        }

        if (!includeUnavailable)
            result.RemoveAll(aid => !byId.TryGetValue(aid, out var t) || t.DeletedAt is not null);
        return result;
    }

    /// <summary>
    /// 「等 N 项」计数：直接前置（存在且未删除）∪ 父祖先链 中未完成（Status=Active）的个数。
    /// 2026-11-21 口径校准：只数直接前置，不沿前置边传递——参考图深链 1→{4,3,2}→5（全顶层）时
    /// 5 等 3 项（闭包口径会误计 4）。旧截图口径不受影响：4:{5,3,2}+父1 仍等 4（直接前置与闭包在该形下相等）。
    /// 「连同前置一起完成」的完成集合仍用传递闭包（TransitivePrerequisites），两者口径不同、各司其职。
    /// </summary>
    public static int IncompletePrerequisiteCount(IReadOnlyList<TodoTask> tasks, Guid id)
    {
        var byId = Index(tasks);
        var direct = byId.TryGetValue(id, out var self)
            ? self.PrerequisiteIds.Where(pid => byId.TryGetValue(pid, out var p) && p.DeletedAt is null)
            : Enumerable.Empty<Guid>();
        var ids = direct.Concat(AncestorIds(tasks, id)).Distinct();
        var count = 0;
        foreach (var pid in ids)
            if (byId.TryGetValue(pid, out var t) && t.DeletedAt is null && t.Status == TaskStatus.Active)
                count++;
        return count;
    }

    /// <summary>
    /// 前置可做判定：步骤 Actionable ⟺ 父任务已完成 且 全部前置（存在且未删除者）已完成；
    /// 前置缺失/已删除（墓碑）视为满足，不阻塞。parent 传 null（无父/未解析）视为父条件满足。
    /// </summary>
    public static bool IsStepActionable(TodoTask task, TodoTask? parent, IReadOnlyList<TodoTask> all)
    {
        if (parent is { } p && p.Status != TaskStatus.Completed) return false;
        return !HasBlockingPrerequisites(all, task);
    }

    /// <summary>「解锁 N 项」：直接子步骤（Kind=Step 且未删除）中前置全部完成（或无前置）的个数。</summary>
    public static int UnlockableChildCount(TodoTask parent, IReadOnlyList<TodoTask> all) =>
        all.Count(t => t.ParentTaskId == parent.Id && t.Kind == TaskKind.Step && t.DeletedAt is null
                       && !HasBlockingPrerequisites(all, t));

    /// <summary>
    /// 直接子步骤行序（Kahn 分层，UI 用）：每层取「参与排序的兄弟前置均已放置或已完成」的步骤，
    /// 层内按 UpdatedAt 升序；前置全完成/无前置的先浮上来。环/脏数据兜底：剩余步骤按 UpdatedAt
    /// 升序全部收敛输出，绝不死循环（INV-002 精神）。
    /// </summary>
    public static IReadOnlyList<TodoTask> TopologicalOrderChildren(TodoTask parent, IReadOnlyList<TodoTask> all)
    {
        var children = all
            .Where(t => t.ParentTaskId == parent.Id && t.Kind == TaskKind.Step && t.DeletedAt is null)
            .OrderBy(t => t.UpdatedAt)
            .ToList();
        if (children.Count == 0) return children;

        var byId = Index(all);
        var result = new List<TodoTask>(children.Count);
        var placed = new HashSet<Guid>();
        var remaining = children;
        while (remaining.Count > 0)
        {
            var layer = remaining.Where(s => Ready(s, byId, placed)).ToList();
            if (layer.Count == 0)
            {
                result.AddRange(remaining); // 环兜底：剩余全部收敛输出
                break;
            }
            result.AddRange(layer);
            foreach (var s in layer) placed.Add(s.Id);
            remaining = remaining.Where(s => !placed.Contains(s.Id)).ToList();
        }
        return result;
    }

    /// <summary>任务是否存在阻塞前置：任一前置可解析到存在且未删除、Status≠Completed 的任务（列表门控/可做判定共用）。</summary>
    public static bool HasBlockingPrerequisites(IReadOnlyList<TodoTask> tasks, TodoTask task) =>
        HasBlockingPrerequisites(Index(tasks), task);

    public static bool HasBlockingPrerequisites(IReadOnlyDictionary<Guid, TodoTask> byId, TodoTask task) =>
        HasBlockingPrerequisitesCore(byId, task);

    internal static bool HasBlockingPrerequisitesCore(IReadOnlyDictionary<Guid, TodoTask> byId, TodoTask task)
    {
        foreach (var prereqId in task.PrerequisiteIds)
            if (byId.TryGetValue(prereqId, out var prereq)
                && prereq.DeletedAt is null
                && prereq.Status != TaskStatus.Completed)
                return true;
        return false;
    }

    /// <summary>按 id 建索引；脏数据重复 id 保留首个（只丢弃、不抛错）。</summary>
    internal static Dictionary<Guid, TodoTask> Index(IReadOnlyList<TodoTask> tasks)
    {
        var byId = new Dictionary<Guid, TodoTask>(tasks.Count);
        foreach (var t in tasks) byId.TryAdd(t.Id, t);
        return byId;
    }

    // ===== 内部 =====

    /// <summary>沿前置边 DFS 收集传递闭包（visited 防重防环，深度防御）。</summary>
    private static void Collect(IReadOnlyDictionary<Guid, TodoTask> byId, Guid nodeId, List<Guid> acc, HashSet<Guid> visited, int depth)
    {
        if (depth > MaxDepth) return;
        if (!byId.TryGetValue(nodeId, out var node)) return;
        foreach (var prereqId in node.PrerequisiteIds)
        {
            if (!visited.Add(prereqId)) continue;
            acc.Add(prereqId);
            Collect(byId, prereqId, acc, visited, depth + 1);
        }
    }

    /// <summary>
    /// 环检测：目标前置边按新列表整体替换，其余任务沿用现有前置边，从目标沿边 DFS——
    /// 重新到达目标即成环；路径深度超 MaxDepth 防御性按环拒绝（与 ValidateSetParent 祖先链同口径）。
    /// </summary>
    private static bool CreatesCycle(IReadOnlyDictionary<Guid, TodoTask> byId, Guid id, IReadOnlyList<Guid> newPrerequisites)
    {
        var visited = new HashSet<Guid>();
        return Dfs(byId, id, id, newPrerequisites, visited, 0);
    }

    private static bool Dfs(IReadOnlyDictionary<Guid, TodoTask> byId, Guid start, Guid nodeId,
        IReadOnlyList<Guid> startEdges, HashSet<Guid> visited, int depth)
    {
        if (depth > MaxDepth) return true; // 超长链防御性按环拒绝

        IReadOnlyList<Guid> edges;
        if (depth == 0) edges = startEdges;
        else edges = byId.TryGetValue(nodeId, out var node) ? node.PrerequisiteIds : Array.Empty<Guid>();

        foreach (var next in edges)
        {
            if (next == start) return true;
            if (!visited.Add(next)) continue;
            if (Dfs(byId, start, next, startEdges, visited, depth + 1)) return true;
        }
        return false;
    }

    /// <summary>TopologicalOrderChildren 的层就绪判定：前置不在兄弟步骤集合内（缺失/已删除/跨父——跨父前置合法但只门控完成，不参与兄弟排序）→ 视为满足。</summary>
    private static bool Ready(TodoTask step, IReadOnlyDictionary<Guid, TodoTask> byId, HashSet<Guid> placed)
    {
        foreach (var prereqId in step.PrerequisiteIds)
        {
            if (!byId.TryGetValue(prereqId, out var prereq)) continue;
            if (prereq.Kind != TaskKind.Step || prereq.DeletedAt is not null || prereq.ParentTaskId != step.ParentTaskId) continue;
            if (prereq.Status != TaskStatus.Completed && !placed.Contains(prereqId)) return false;
        }
        return true;
    }
}
