using System.Reflection;
using easyTodo.Core.Updates;
using Serilog;
using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace easyTodo.App.Services;

public sealed class UpdateService
{
    private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);
    private readonly SettingsStore _settings;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UpdateManager? _manager;
    private UpdateInfo? _pendingUpdate;
    private string? _sourceKey;

    public UpdateService(SettingsStore settings, TimeProvider clock)
    {
        _settings = settings;
        _clock = clock;
    }

    public event EventHandler? StateChanged;
    public event EventHandler<int>? DownloadProgress;

    public string CurrentVersion
    {
        get
        {
            if (_manager?.CurrentVersion is { } installedVersion)
            {
                return installedVersion.ToString();
            }

            var informationalVersion = typeof(UpdateService).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion;
            return string.IsNullOrWhiteSpace(informationalVersion)
                ? typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "unknown"
                : informationalVersion.Split('+')[0];
        }
    }

    public bool IsInstalled { get; private set; }
    public bool IsBusy { get; private set; }
    public bool IsDownloading { get; private set; }
    public bool HasFailed { get; private set; }
    public bool IsNotInstalled { get; private set; }
    public bool HasUpdate { get; private set; }
    public bool IsDownloaded { get; private set; }
    public int Progress { get; private set; }
    public string Status { get; private set; } = "尚未检查更新";

    /// <summary>待安装 / 待下载的版本号（用于按钮文案「更新 v1.2.4」）。</summary>
    public string? AvailableVersion =>
        _pendingUpdate?.TargetFullRelease.Version.ToString() ??
        _manager?.UpdatePendingRestart?.Version.ToString();

    /// <summary>关于页更新按钮的状态（文案由 <see cref="UpdateActionText.Describe"/> 纯函数生成）。</summary>
    public UpdateActionState ActionState
    {
        get
        {
            if (IsBusy) return IsDownloading ? UpdateActionState.Downloading : UpdateActionState.Checking;
            if (IsDownloaded) return UpdateActionState.Downloaded;
            if (HasUpdate) return UpdateActionState.Available;
            if (HasFailed) return UpdateActionState.Failed;
            if (IsNotInstalled) return UpdateActionState.NotInstalled;
            return _checkedOnce ? UpdateActionState.UpToDate : UpdateActionState.Idle;
        }
    }

    private bool _checkedOnce;

    public async Task CheckForUpdatesOnStartupAsync()
    {
        var now = _clock.GetUtcNow();
        if (!UpdateCheckPolicy.ShouldCheck(
                _settings.Settings.AutoCheckUpdates,
                now,
                _settings.Settings.LastUpdateCheckAt,
                AutoCheckInterval))
        {
            return;
        }

        await CheckForUpdatesAsync();
    }

    public async Task CheckForUpdatesAsync()
    {
        if (!await _gate.WaitAsync(0))
        {
            return;
        }

        try
        {
            IsBusy = true;
            HasFailed = false;
            IsNotInstalled = false;
            Progress = 0;
            NotifyStateChanged();

            var manager = GetOrCreateManager();
            IsInstalled = manager.IsInstalled;
            if (!IsInstalled)
            {
                HasUpdate = false;
                IsDownloaded = false;
                _pendingUpdate = null;
                IsNotInstalled = true;
                Status = "当前不是安装版，无法检查更新";
                Log.Information("跳过更新检查：当前运行不是 Velopack 安装版");
                return;
            }

            Status = "正在检查更新…";
            NotifyStateChanged();

            var update = await manager.CheckForUpdatesAsync();
            _pendingUpdate = update;
            IsDownloaded = manager.UpdatePendingRestart is not null;
            HasUpdate = update is not null || IsDownloaded;
            Progress = 0;

            if (IsDownloaded)
            {
                Status = "更新已下载，重启后安装";
                Log.Information("检测到已下载但未应用的更新");
            }
            else if (update is null)
            {
                Status = "当前已是最新版本";
                Log.Information("更新检查完成：当前已是最新版本 {Version}", CurrentVersion);
            }
            else
            {
                Status = $"发现新版本 {update.TargetFullRelease.Version}";
                Log.Information("更新检查完成：发现新版本 {Version}，当前版本 {CurrentVersion}",
                    update.TargetFullRelease.Version, CurrentVersion);
            }

            _settings.Settings.LastUpdateCheckAt = _clock.GetUtcNow();
            _settings.Save();
            _checkedOnce = true;
        }
        catch (NotInstalledException)
        {
            IsInstalled = false;
            HasUpdate = false;
            IsDownloaded = false;
            IsNotInstalled = true;
            _pendingUpdate = null;
            Status = "当前不是安装版，无法检查更新";
            Log.Information("跳过更新检查：Velopack 报告当前不是安装版");
        }
        catch (AcquireLockFailedException)
        {
            HasFailed = true;
            Status = "另一个更新任务正在进行，请稍后重试";
            Log.Warning("更新检查未执行：另一个更新任务正在进行");
        }
        catch (Exception ex)
        {
            HasFailed = true;
            Status = $"检查更新失败：{ex.Message}";
            Log.Warning(ex, "检查更新失败");
        }
        finally
        {
            IsBusy = false;
            _gate.Release();
            NotifyStateChanged();
        }
    }

    public async Task DownloadAsync()
    {
        if (_pendingUpdate is null || _manager is null)
        {
            Status = "请先检查更新";
            NotifyStateChanged();
            return;
        }

        if (!await _gate.WaitAsync(0))
        {
            return;
        }

        try
        {
            IsBusy = true;
            IsDownloading = true;
            HasFailed = false;
            IsDownloaded = false;
            Progress = 0;
            Status = $"正在下载 {_pendingUpdate.TargetFullRelease.Version}…";
            NotifyStateChanged();

            await _manager.DownloadUpdatesAsync(_pendingUpdate, progress =>
            {
                Progress = progress;
                DownloadProgress?.Invoke(this, progress);
            });

            IsDownloaded = true;
            Progress = 100;
            Status = "更新已下载，重启后安装";
            Log.Information("更新下载完成：{Version}", _pendingUpdate.TargetFullRelease.Version);
        }
        catch (Exception ex)
        {
            HasFailed = true;
            Progress = 0;
            Status = $"下载更新失败：{ex.Message}";
            Log.Warning(ex, "下载更新失败");
        }
        finally
        {
            IsBusy = false;
            IsDownloading = false;
            _gate.Release();
            NotifyStateChanged();
        }
    }

    public bool ApplyAndRestart()
    {
        if (_manager is null || !IsDownloaded)
        {
            return false;
        }

        var asset = _pendingUpdate?.TargetFullRelease ?? _manager.UpdatePendingRestart;
        if (asset is null)
        {
            return false;
        }

        _settings.Save();
        (System.Windows.Application.Current as App)?.MarkExitReason(ExitReason.UpdateRestart);
        Log.Information("应用退出，退出原因：{Reason}，目标版本 {Version}",
            ExitReasonText.Describe(ExitReason.UpdateRestart), asset.Version);
        // 更新器通常直接结束进程，不会走 OnExit；先清掉会话标记，避免下次启动误报“上次未正常退出”。
        CrashLogRecovery.EndSession();
        try
        {
            _manager.ApplyUpdatesAndRestart(asset);
        }
        catch
        {
            CrashLogRecovery.BeginSession();
            throw;
        }
        return true;
    }

    private UpdateManager GetOrCreateManager()
    {
        var repositoryUrl = typeof(UpdateService).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "RepositoryUrl")?
            .Value;

        if (!UpdateSourceResolver.TryResolveGitHubRepository(
                repositoryUrl,
                out var sourceUrl,
                out var error))
        {
            throw new InvalidOperationException(error);
        }

        var sourceKey = sourceUrl!;
        if (_manager is not null && _sourceKey == sourceKey)
        {
            return _manager;
        }

        _sourceKey = sourceKey;
        _pendingUpdate = null;
        HasUpdate = false;
        IsDownloaded = false;
        _manager = new UpdateManager(new GithubSource(sourceUrl!, null, false));
        IsInstalled = _manager.IsInstalled;
        IsDownloaded = IsInstalled && _manager.UpdatePendingRestart is not null;
        HasUpdate = IsDownloaded;
        if (IsDownloaded)
        {
            Status = "更新已下载，重启后安装";
        }
        return _manager;
    }

    private void NotifyStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
