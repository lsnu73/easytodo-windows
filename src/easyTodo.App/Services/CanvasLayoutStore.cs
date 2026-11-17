using System.Text.Json;

namespace easyTodo.App.Services;

/// <summary>
/// 画布布局持久化（开发文档 9.2）：canvas-layout.json（%APPDATA%\easyTodo\data\，本地不进同步）。
/// 收敛加载：坏条目丢弃；任务墓碑到达后调用 CleanupDeleted 清卡与连线。
/// </summary>
public sealed class CanvasLayoutStore
{
    public sealed record CardLayout(Guid TaskId, double X, double Y);

    private readonly string _filePath;
    private List<CardLayout> _cards = [];

    public CanvasLayoutStore(string? filePath = null)
    {
        _filePath = filePath
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "easyTodo", "data", "canvas-layout.json");
        Load();
    }

    public IReadOnlyList<CardLayout> Cards => _cards;

    public void Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return;
            var json = File.ReadAllText(_filePath);
            var doc = JsonSerializer.Deserialize<LayoutFile>(json);
            if (doc?.Cards is { } cards)
                _cards = cards.Where(c => c.TaskId != Guid.Empty).ToList();
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"[easyTodo][canvas] canvas-layout.json 收敛加载失败（按空布局启动）?：{ex.Message}");
        }
    }

    public void Save(IEnumerable<CardLayout> cards)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new LayoutFile(cards.ToList())));
            File.Move(tmp, _filePath, overwrite: true);
        }
        catch (IOException ex)
        {
            Console.WriteLine($"[easyTodo][canvas] 布局写入失败?：{ex.Message}");
        }
    }

    /// <summary>任务删除（含同步来的墓碑）→ 清除对应卡片（连线随任务关系自动消失）。</summary>
    public void CleanupDeleted(IEnumerable<Guid> deletedIds)
    {
        var removed = _cards.RemoveAll(c => deletedIds.Contains(c.TaskId));
        if (removed > 0) Save(_cards);
    }

    public void Upsert(Guid taskId, double x, double y)
    {
        var idx = _cards.FindIndex(c => c.TaskId == taskId);
        if (idx >= 0) _cards[idx] = _cards[idx] with { X = x, Y = y };
        else _cards.Add(new CardLayout(taskId, x, y));
        Save(_cards);
    }

    public bool IsPlaced(Guid taskId) => _cards.Any(c => c.TaskId == taskId);

    private sealed record LayoutFile(List<CardLayout> Cards);
}
