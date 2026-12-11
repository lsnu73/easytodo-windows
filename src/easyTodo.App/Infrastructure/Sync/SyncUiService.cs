using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using easyTodo.App.Services;
using easyTodo.Core;
using easyTodo.Sync.Client;
using easyTodo.Sync.Contracts;
using easyTodo.Sync.Discovery;
using easyTodo.Sync.Protocol;
using easyTodo.Sync.Server;
using Serilog;

namespace easyTodo.App.Infrastructure.Sync;

/// <summary>
/// 设置页与托盘使用的同步门面（开发文档 §10.1）：只映射设置、转发连接/配对/设备管理请求，
/// 不包含 PIN 校验、Token 签发、SSE 解析、LWW 或防抖逻辑。
/// </summary>
public sealed class SyncUiService
{
    private readonly SettingsStore _settings;
    private readonly SyncClientHostedService _client;
    private readonly SyncServerHostedService _server;
    private readonly SyncDiscoveryService _discovery;
    private readonly TodoService _todo;
    private readonly SyncClientBridge _bridge;
    private readonly ISyncOperationStore _operations;

    public SyncUiService(
        SettingsStore settings,
        SyncClientHostedService client,
        SyncServerHostedService server,
        SyncDiscoveryService discovery,
        TodoService todo,
        SyncClientBridge bridge,
        ISyncOperationStore operations)
    {
        _settings = settings;
        _client = client;
        _server = server;
        _discovery = discovery;
        _todo = todo;
        _bridge = bridge;
        _operations = operations;
    }

    public bool IsHost => string.Equals(_settings.Settings.Role, "host", StringComparison.OrdinalIgnoreCase);

    public string DeviceId => _settings.Settings.SyncDeviceId;

    public string DeviceName => string.IsNullOrWhiteSpace(_settings.Settings.SyncDeviceName)
        ? Environment.MachineName
        : _settings.Settings.SyncDeviceName.Trim();

    /// <summary>修改本机同步展示名；主机名参与 mDNS 广告与配对名，重启后生效。</summary>
    public string RenameDevice(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return "设备名不能为空";
        if (name.Length > 40) return "设备名不能超过 40 个字符";
        _settings.Settings.SyncDeviceName = name;
        _settings.Save();
        Log.Information("同步设备名已修改为 {DeviceName}", name);
        return "设备名已保存，重启应用后生效";
    }

    /// <summary>本机局域网 IPv4（优先有默认网关的已启用网卡）；找不到时回退 127.0.0.1。</summary>
    public string LocalAddress
    {
        get
        {
            try
            {
                var fallback = (string?)null;
                foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (network.OperationalStatus != OperationalStatus.Up ||
                        network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;
                    var properties = network.GetIPProperties();
                    var address = properties.UnicastAddresses
                        .Select(unicast => unicast.Address)
                        .FirstOrDefault(candidate =>
                            candidate.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(candidate));
                    if (address is null) continue;
                    fallback ??= address.ToString();
                    var hasGateway = properties.GatewayAddresses.Any(gateway =>
                        gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(gateway.Address));
                    if (hasGateway) return address.ToString();
                }
                if (fallback is not null) return fallback;
            }
            catch (NetworkInformationException ex)
            {
                Log.Warning(ex, "读取本机 IP 地址失败，回退回环地址");
            }
            return IPAddress.Loopback.ToString();
        }
    }

    /// <summary>当前主机端口；越界值回退协议默认端口 58080。</summary>
    public int HostPort => _settings.Settings.SyncHostPort is >= 1 and <= 65535
        ? _settings.Settings.SyncHostPort
        : SyncProtocol.DefaultHttpPort;

    public string LocalEndpoint => SyncHostPort.Endpoint(LocalAddress, HostPort);

    /// <summary>修改主机端口（重启应用后 Kestrel 与 mDNS 广告才使用新端口）。</summary>
    public string SetHostPort(string text)
    {
        if (!SyncHostPort.TryParse(text, out var port)) return "端口必须是 1–65535 的数字";
        if (port == HostPort) return $"本机端口仍为 {port}";
        _settings.Settings.SyncHostPort = port;
        _settings.Save();
        Log.Information("同步主机端口已设置为 {Port}，重启应用后生效", port);
        return $"端口已改为 {port}，重启应用后生效";
    }

    /// <summary>标题栏同步芯片点击：客户端取消防抖立即对账；主机立即推送本地变更并广播当前版本。</summary>
    public async Task<string> ManualSyncAsync()
    {
        if (IsHost)
        {
            // 有新变更时推送本身已广播；没有变更才补一次版本广播，避免同一版本重复通知
            if (!await _bridge.FlushHostLocalChangesAsync()) _server.RequestClientsSync();
            return "已同步";
        }
        if (!_client.IsConnected) return "尚未连接同步主机";
        _client.RequestSync();
        return "已开始同步";
    }

    public string? PairingCode => IsHost ? _server.PairingCode : null;

    public IReadOnlyList<PairedDeviceInfo> PairedDevices => IsHost ? _server.PairedDevices : [];

    /// <summary>当前仍保持连接的设备；断开后不再出现在设置页列表中。</summary>
    public IReadOnlyList<PairedDeviceInfo> ConnectedDevices => IsHost ? _server.ConnectedDevices : [];

    /// <summary>主机已配对设备或连接状态变化；设置页据此刷新设备列表。</summary>
    public event Action? PairedDevicesChanged
    {
        add => _server.PairedDevicesChanged += value;
        remove => _server.PairedDevicesChanged -= value;
    }

    public IReadOnlyList<DiscoveredHost> Candidates => IsHost ? [] : _discovery.Candidates;

    public string CurrentHostUrl => _settings.Settings.SyncHostUrl;

    public bool IsConnected => _client.IsConnected;

    public void RegeneratePairingCode() => _server.RegeneratePairingCode();

    public string RevokeDevice(string deviceId) =>
        _server.RevokeDevice(deviceId) ? "已撤销该设备" : "设备不存在或已撤销";

    public string RevokeAllDevices()
    {
        if (MessageBox.Show("撤销全部设备后，所有客户端需要重新输入配对码。确定继续？", "撤销全部设备",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return "已取消";
        _server.RevokeAll();
        return "已撤销全部设备";
    }

    public async Task<string> RefreshCandidatesAsync()
    {
        if (IsHost) return "主机角色不需要发现其他主机";
        var count = await _discovery.ProbeAsync(CancellationToken.None);
        return count > 0 ? $"发现 {count} 台主机" : "未发现主机，可手动填写地址";
    }

    /// <summary>客户端配对并连接：challenge → 证明 → confirm，成功后保存 Token/StoreId 并立即建立同步会话。</summary>
    public async Task<string> PairAsync(string hostUrl, string pin)
    {
        if (IsHost) return "主机角色不需要配对";
        var normalized = NormalizeHostUrl(hostUrl);
        if (normalized is null) return "主机地址必须是 http://IP:端口";
        hostUrl = normalized;
        pin = pin.Trim();
        if (pin.Length != 6 || !pin.All(char.IsAsciiDigit)) return "配对码必须是六位数字";

        try
        {
            var health = await SyncHttp.ProbeHealthAsync(hostUrl, TimeSpan.FromSeconds(3));
            if (health is null) return "无法连接主机，请检查地址与防火墙";
            if (health.ProtocolVersion != SyncProtocol.Version) return "主机协议版本不兼容，请升级软件";

            var merge = await AskMergeAsync(health.StoreId, health.DeviceName);
            if (merge.MergeLocal is null) return "已取消配对";
            if (merge.DiscardPending) await _operations.DiscardPendingOperationsAsync();
            if (merge.MergeLocal == true) await _operations.EnqueueAllAsync();

            var result = await PairingClient.PairAsync(hostUrl, DeviceId, DeviceName, pin);
            SaveConnection(hostUrl, result.Token, result.StoreId);
            Log.Information("同步配对成功，主机 {Host}", hostUrl);
            await _client.ConnectAsync(hostUrl, result.Token, result.StoreId, merge.MergeLocal.Value, health.DeviceName);
            return $"已配对并连接 {health.DeviceName}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return $"配对失败：{ex.Message}";
        }
    }

    /// <summary>使用已保存的 Token 连接（或切换到指定主机）。</summary>
    public async Task<string> ConnectAsync(string hostUrl)
    {
        if (IsHost) return "主机角色不需要连接";
        var normalized = NormalizeHostUrl(hostUrl);
        if (normalized is null) return "主机地址必须是 http://IP:端口";
        hostUrl = normalized;
        var token = _settings.Settings.SyncToken;
        if (string.IsNullOrWhiteSpace(token)) return "尚未配对，请先输入配对码";

        try
        {
            var health = await SyncHttp.ProbeHealthAsync(hostUrl, TimeSpan.FromSeconds(3));
            if (health is null) return "无法连接主机，请检查地址与防火墙";
            if (health.ProtocolVersion != SyncProtocol.Version) return "主机协议版本不兼容，请升级软件";

            var merge = await AskMergeAsync(health.StoreId, health.DeviceName);
            if (merge.MergeLocal is null) return "已取消连接";
            if (merge.DiscardPending) await _operations.DiscardPendingOperationsAsync();
            if (merge.MergeLocal == true) await _operations.EnqueueAllAsync();

            SaveConnection(hostUrl, token, health.StoreId);
            Log.Information("开始连接同步主机 {Host}", hostUrl);
            await _client.ConnectAsync(hostUrl, token, health.StoreId, merge.MergeLocal.Value, health.DeviceName);
            return $"正在连接 {health.DeviceName}";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return $"连接失败：{ex.Message}";
        }
    }

    public async Task<string> DisconnectAsync()
    {
        await _client.DisconnectAsync();
        _settings.Settings.SyncManualDisconnect = true;
        _settings.Save();
        Log.Information("已手动断开同步主机 {Host}", CurrentHostUrl);
        return "已断开同步连接";
    }

    /// <summary>首次连接某个数据空间且本地已有任务时询问合并方式；合并标识为 null 表示取消。</summary>
    private async Task<(bool? MergeLocal, bool DiscardPending)> AskMergeAsync(string storeId, string hostName)
    {
        var localCount = _todo.All().Count;
        var sameSpace = string.Equals(storeId, _settings.Settings.SyncStoreId, StringComparison.OrdinalIgnoreCase);
        if (sameSpace || localCount == 0) return (false, false);
        await Task.CompletedTask;
        var choice = MessageBox.Show(
            $"本机已有 {localCount} 条任务。连接主机「{hostName}」时如何处理？\n\n" +
            "是：合并本地任务（主机按更新时间裁决）\n否：以主机为准（本地任务将由主机数据替换）\n取消：本次不连接",
            "连接同步主机", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
        return choice switch
        {
            MessageBoxResult.Yes => (true, false),
            MessageBoxResult.No => (false, true),
            _ => (null, false),
        };
    }

    private void SaveConnection(string hostUrl, string token, string storeId)
    {
        _settings.Settings.SyncHostUrl = hostUrl;
        _settings.Settings.SyncToken = token;
        _settings.Settings.SyncStoreId = storeId;
        _settings.Settings.SyncManualDisconnect = false;
        _settings.Save();
    }

    internal static string? NormalizeHostUrl(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return null;
        return uri.ToString().TrimEnd('/');
    }
}