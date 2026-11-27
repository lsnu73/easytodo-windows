using System.Text.Json;
using Serilog;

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

    /// <summary>视口缩放/平移（TD-5：与卡片摆位一同落 canvas-layout.json）。</summary>
    public double Zoom { get; private set; } = 1;
    public double PanX { get; private set; }
    public double PanY { get; private set; }

    /// <summary>更新视口（仅内存）：平移/缩放的每次鼠标移动都同步写盘会造成卡顿（2026-11-19），
    /// 落盘由调用方防抖触发 PersistView()。</summary>
    public void SetView(double zoom, double panX, double panY)
    {
        Zoom = Math.Clamp(zoom, 0.5, 2.5);
        PanX = panX;
        PanY = panY;
    }

    /// <summary>把当前视口（连同卡片布局）落盘。</summary>
    public void PersistView() => Save(_cards);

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
            Zoom = Math.Clamp(doc?.Zoom ?? 1, 0.5, 2.5);
            PanX = doc?.PanX ?? 0;
            PanY = doc?.PanY ?? 0;
            Log.Information("画布布局加载完成，文件 {FilePath}，卡片数 {Count}", _filePath, _cards.Count);
        }
        catch (JsonException ex)
        {
            Log.Warning(ex, "canvas-layout.json 加载失败，按空布局启动");
        }
    }

    public void Save(IEnumerable<CardLayout> cards)
    {
        // 内存与磁盘必须同一步更新：只写盘不改内存会让 Refresh 继续投影旧卡片
        // （✕ 移除/重置布局后卡片残留的根因，2026-11-19 重写）
        _cards = cards.ToList();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
            var tmp = _filePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new LayoutFile(_cards, Zoom, PanX, PanY)));
            File.Move(tmp, _filePath, overwrite: true);
            Log.Information("画布布局保存完成，文件 {FilePath}，卡片数 {Count}", _filePath, _cards.Count);
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "画布布局写入失败");
        }
    }

    /// <summary>任务删除（含同步来的墓碑）→ 清除对应卡片（连线随任务关系自动消失）。</summary>
    public void CleanupDeleted(IEnumerable<Guid> deletedIds)
    {
        var removed = _cards.RemoveAll(c => deletedIds.Contains(c.TaskId));
        if (removed > 0) Save(_cards);
    }

    public void Upsert(Guid taskId, double x, double y) => UpsertMany([new CardLayout(taskId, x, y)]);

    /// <summary>批量落位（整组拖拽结束一次写盘，避免逐卡 IO）。</summary>
    public void UpsertMany(IEnumerable<CardLayout> updates)
    {
        foreach (var u in updates)
        {
            var idx = _cards.FindIndex(c => c.TaskId == u.TaskId);
            if (idx >= 0) _cards[idx] = u;
            else _cards.Add(u);
        }
        Save(_cards);
    }

    public bool IsPlaced(Guid taskId) => _cards.Any(c => c.TaskId == taskId);

    private sealed record LayoutFile(List<CardLayout> Cards, double Zoom = 1, double PanX = 0, double PanY = 0);
}
