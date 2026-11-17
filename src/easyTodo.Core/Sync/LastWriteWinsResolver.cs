using easyTodo.Core.Models;
using easyTodo.Core.Relations;

namespace easyTodo.Core.Sync;

/// <summary>
/// 冲突裁决（开发文档 12.5，Core 纯函数）：
/// 记录级 LWW——UpdatedAt 新者胜，相等则 DeviceId 字典序大者胜（全网结果一致）；
/// 墓碑参与同样的 LWW；父墓碑递归推导后代为墓碑（与 7.1 本地删除共用 TaskRelationValidator）。
/// </summary>
public static class LastWriteWinsResolver
{
    public enum Outcome
    {
        IncomingWins,
        ExistingWins,
    }

    /// <summary>incoming 与 existing 逐条裁决。</summary>
    public static Outcome Compare(TodoTask existing, TodoTask incoming)
    {
        if (incoming.UpdatedAt > existing.UpdatedAt) return Outcome.IncomingWins;
        if (incoming.UpdatedAt < existing.UpdatedAt) return Outcome.ExistingWins;

        // 平局：DeviceId 字典序大者胜（string.CompareOrdinal，全网一致）
        return string.CompareOrdinal(incoming.DeviceId, existing.DeviceId) > 0
            ? Outcome.IncomingWins
            : Outcome.ExistingWins;
    }

    /// <summary>
    /// 主机侧合并一批变更到权威列表：裁决 → 命中者打新 Revision → 级联推导父墓碑后代。
    /// 返回（applied/rejected、合并后的全量列表、新 revision）。
    /// </summary>
    public static (List<string> Applied, List<RejectedItem> Rejected, List<TodoTask> Merged, long NewRevision)
        ApplyChanges(IReadOnlyList<TodoTask> authoritative, IReadOnlyList<TodoTask> changes, long currentRevision)
    {
        var applied = new List<string>();
        var rejected = new List<RejectedItem>();
        var merged = authoritative.Select(t => t with { }).ToList(); // 深拷贝快照

        var newRevision = currentRevision;
        foreach (var incoming in changes)
        {
            var existing = merged.FirstOrDefault(t => t.Id == incoming.Id);
            if (existing is null)
            {
                newRevision++;
                merged.Add(incoming with { Revision = newRevision });
                applied.Add(incoming.Id.ToString());
                continue;
            }

            if (Compare(existing, incoming) == Outcome.IncomingWins)
            {
                newRevision++;
                var idx = merged.FindIndex(t => t.Id == incoming.Id);
                merged[idx] = incoming with { Revision = newRevision };
                applied.Add(incoming.Id.ToString());
            }
            else
            {
                rejected.Add(new RejectedItem(incoming.Id, "older"));
            }
        }

        // 级联：父墓碑 → 递归推导所有后代为墓碑（12.5 / 7.1）
        CascadeTombstones(merged, newRevision);

        return (applied, rejected, merged, newRevision);
    }

    private static void CascadeTombstones(List<TodoTask> tasks, long revision)
    {
        var tombstones = tasks.Where(t => t.DeletedAt is not null).Select(t => t.Id).ToList();
        foreach (var root in tombstones)
        {
            foreach (var descId in TaskRelationValidator.CascadeDescendants(tasks, root))
            {
                var desc = tasks.FirstOrDefault(t => t.Id == descId);
                if (desc is not null && desc.DeletedAt is null)
                {
                    desc.DeletedAt = desc.UpdatedAt; // 语义：与父同批墓碑
                    desc.Revision = revision;
                }
            }
        }
    }
}
