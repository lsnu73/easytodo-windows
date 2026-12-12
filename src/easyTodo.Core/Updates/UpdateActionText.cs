namespace easyTodo.Core.Updates;

/// <summary>关于页「更新」按钮当前应处于的状态（文案映射见 <see cref="UpdateActionText"/>）。</summary>
public enum UpdateActionState
{
    /// <summary>空闲：显示「检查更新」。</summary>
    Idle,

    /// <summary>正在检查新版本。</summary>
    Checking,

    /// <summary>已检查且没有新版本（UI 3 秒后退回空闲文案）。</summary>
    UpToDate,

    /// <summary>发现新版本，可下载。</summary>
    Available,

    /// <summary>正在下载更新包。</summary>
    Downloading,

    /// <summary>下载完成，可点击安装。</summary>
    Downloaded,

    /// <summary>检查 / 下载失败，可重试。</summary>
    Failed,

    /// <summary>当前运行的不是安装版，无法更新。</summary>
    NotInstalled,
}

/// <summary>更新按钮文案（纯函数）：状态 → 按钮上显示的文字，替代按钮下方的提示行。</summary>
public static class UpdateActionText
{
    public static string Describe(UpdateActionState state, string? version = null, int progress = 0) => state switch
    {
        UpdateActionState.Checking => "正在检查更新",
        UpdateActionState.UpToDate => "当前已是最新版本",
        UpdateActionState.Available => string.IsNullOrWhiteSpace(version) ? "下载更新" : $"更新 v{version}",
        UpdateActionState.Downloading => progress > 0 ? $"下载中 {progress}%" : "正在下载",
        UpdateActionState.Downloaded => "点击安装",
        UpdateActionState.Failed => "检查失败，重试",
        UpdateActionState.NotInstalled => "当前不是安装版",
        _ => "检查更新",
    };
}
