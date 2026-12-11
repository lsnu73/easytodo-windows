using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Sync.Contracts;
using Makaretu.Dns;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace easyTodo.Sync.Discovery;

/// <summary>
/// 发现层（开发文档 §5）：主机注册 mDNS 广告并应答 UDP DISCOVER；客户端扫描/广播候选，
/// 全部候选必须经 /health 二次校验后才算可用主机。发现报文不含 PIN、Token 或任务数据。
/// </summary>
public sealed class SyncDiscoveryService : IHostedService, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly SyncOptions _options;
    private readonly Server.SyncServerHostedService _server;
    private readonly Dictionary<string, DiscoveredHost> _hosts = [];
    private readonly object _gate = new();
    private MulticastService? _mdns;
    private ServiceDiscovery? _discovery;
    private ServiceProfile? _profile;
    private UdpClient? _udpResponder;
    private CancellationTokenSource? _responderCts;

    public SyncDiscoveryService(SyncOptions options, Server.SyncServerHostedService server)
    {
        _options = options;
        _server = server;
    }

    public event Action? CandidatesChanged;

    public IReadOnlyList<DiscoveredHost> Candidates
    {
        get { lock (_gate) return _hosts.Values.OrderByDescending(host => host.LastSeen).ToList(); }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (IsHost)
        {
            if (!_server.IsListening)
            {
                Log.Warning("同步主机未成功监听端口，跳过 mDNS/UDP 发现广告");
                return Task.CompletedTask;
            }
            StartAdvertising();
            StartUdpResponder();
        }
        else
        {
            StartScanning();
            _ = Task.Run(() => ProbeAsync(CancellationToken.None));
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    private bool IsHost => string.Equals(_options.Role, "host", StringComparison.OrdinalIgnoreCase);

    /// <summary>客户端主动发起一次发现（UDP 广播 + mDNS 查询），返回仍可达的候选数量。</summary>
    public async Task<int> ProbeAsync(CancellationToken cancellationToken)
    {
        if (IsHost) return 0;
        QueryMdns();
        await ProbeUdpAsync(cancellationToken);
        lock (_gate) return _hosts.Count;
    }

    private void StartAdvertising()
    {
        try
        {
            _mdns = new MulticastService();
            _discovery = new ServiceDiscovery(_mdns);
            _profile = new ServiceProfile(_options.DeviceId, "_easytodo._tcp", (ushort)_options.Port);
            _profile.AddProperty("ver", SyncProtocol.Version.ToString());
            _profile.AddProperty("id", _options.DeviceId);
            _profile.AddProperty("store", _server.StoreId);
            _profile.AddProperty("name", _options.DeviceName);
            _discovery.Advertise(_profile);
            _mdns.Start();
            Log.Information("mDNS 广告注册成功，设备 {DeviceName}，端口 {Port}", _options.DeviceName, _options.Port);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "mDNS 广告注册失败，UDP 发现与手动地址仍可用");
        }
    }

    private void StartScanning()
    {
        try
        {
            _mdns = new MulticastService();
            _discovery = new ServiceDiscovery(_mdns);
            _discovery.ServiceInstanceDiscovered += OnInstanceDiscovered;
            _mdns.Start();
            QueryMdns();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "mDNS 扫描失败，使用 UDP 广播或手动填写地址");
        }
    }

    private void QueryMdns()
    {
        try
        {
            _discovery?.QueryServiceInstances("_easytodo._tcp");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "mDNS 查询失败，等待 UDP 广播结果");
        }
    }

    private void OnInstanceDiscovered(object? sender, ServiceInstanceDiscoveryEventArgs e)
    {
        var srv = e.Message.Answers.OfType<SRVRecord>().FirstOrDefault();
        if (srv?.Target is not { } target) return;
        var txt = e.Message.Answers.OfType<TXTRecord>().SelectMany(record => record.Strings)
            .Select(text => text.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0], parts => parts[1]);
        if (!txt.TryGetValue("id", out var deviceId) || !txt.TryGetValue("store", out var storeId)) return;
        if (txt.TryGetValue("ver", out var ver) && ver != SyncProtocol.Version.ToString()) return;
        var name = txt.GetValueOrDefault("name", target.ToString());

        var addresses = e.Message.AdditionalRecords.OfType<ARecord>().Select(record => record.Address.ToString()).ToList();
        if (addresses.Count == 0)
        {
            try
            {
                addresses.AddRange(Dns.GetHostAddresses(target.ToString())
                    .Where(address => address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(address => address.ToString()));
            }
            catch
            {
                return;
            }
        }
        foreach (var address in addresses)
            _ = VerifyCandidateAsync(new DiscoveredHost(deviceId, storeId, name, address, srv.Port, DateTimeOffset.UtcNow));
    }

    private async Task ProbeUdpAsync(CancellationToken cancellationToken)
    {
        var nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        var request = JsonSerializer.SerializeToUtf8Bytes(
            new UdpDiscoverRequest(SyncProtocol.Magic, SyncProtocol.Version, "DISCOVER", nonce), JsonOptions);
        try
        {
            using var udp = new UdpClient { EnableBroadcast = true };
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
            var targets = new[]
            {
                new IPEndPoint(IPAddress.Broadcast, _options.DiscoveryPort),
                new IPEndPoint(IPAddress.Loopback, _options.DiscoveryPort),
            };
            foreach (var target in targets)
            {
                try { await udp.SendAsync(request, target, cancellationToken); }
                catch (SocketException) { }
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            while (!timeout.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try
                {
                    result = await udp.ReceiveAsync(timeout.Token);
                }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { break; }

                var offer = TryParseOffer(result.Buffer, nonce);
                if (offer is null) continue;
                var address = result.RemoteEndPoint.Address.ToString();
                _ = VerifyCandidateAsync(new DiscoveredHost(offer.DeviceId, offer.StoreId, offer.DeviceName, address,
                    offer.HttpPort, DateTimeOffset.UtcNow));
            }
        }
        catch (SocketException ex)
        {
            Log.Warning(ex, "UDP 发现广播失败，可手动填写主机地址");
        }
    }

    /// <summary>UDP OFFER 解析（魔数/版本/类型/nonce 必须全部匹配）。</summary>
    public static UdpOfferResponse? TryParseOffer(byte[] payload, string expectedNonce)
    {
        try
        {
            var offer = JsonSerializer.Deserialize<UdpOfferResponse>(payload, JsonOptions);
            return offer is { Type: "OFFER" }
                   && offer.Magic == SyncProtocol.Magic
                   && offer.Ver == SyncProtocol.Version
                   && offer.ClientNonce == expectedNonce
                ? offer
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task VerifyCandidateAsync(DiscoveredHost candidate)
    {
        var health = await SyncHttp.ProbeHealthAsync(candidate.Url, TimeSpan.FromSeconds(2));
        if (health is null || health.ProtocolVersion != SyncProtocol.Version ||
            health.StoreId != candidate.StoreId || health.DeviceId != candidate.DeviceId)
            return;
        var key = $"{candidate.StoreId}|{candidate.DeviceId}|{candidate.Address}|{candidate.Port}";
        var isNew = false;
        lock (_gate)
        {
            isNew = !_hosts.ContainsKey(key);
            _hosts[key] = candidate with { DeviceName = health.DeviceName, LastSeen = DateTimeOffset.UtcNow };
        }
        if (isNew) Log.Information("发现同步主机 {DeviceName}（{Url}）", health.DeviceName, candidate.Url);
        CandidatesChanged?.Invoke();
    }

    private void StartUdpResponder()
    {
        try
        {
            _responderCts = new CancellationTokenSource();
            _udpResponder = new UdpClient();
            _udpResponder.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udpResponder.Client.Bind(new IPEndPoint(IPAddress.Any, _options.DiscoveryPort));
            _ = Task.Run(() => RespondLoopAsync(_responderCts.Token));
        }
        catch (SocketException ex)
        {
            Log.Warning(ex, "UDP 发现应答端口 {Port} 不可用，仅保留 mDNS 与手动地址", _options.DiscoveryPort);
            DisposeResponder();
        }
    }

    private async Task RespondLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _udpResponder is { } udp)
        {
            UdpReceiveResult result;
            try
            {
                result = await udp.ReceiveAsync(cancellationToken);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { break; }

            UdpDiscoverRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<UdpDiscoverRequest>(result.Buffer, JsonOptions);
            }
            catch (JsonException)
            {
                continue;
            }
            if (request is not { Type: "DISCOVER" } || request.Magic != SyncProtocol.Magic ||
                request.Ver != SyncProtocol.Version || string.IsNullOrEmpty(request.ClientNonce))
                continue;

            var offer = JsonSerializer.SerializeToUtf8Bytes(new UdpOfferResponse(
                SyncProtocol.Magic, SyncProtocol.Version, "OFFER", request.ClientNonce,
                _options.DeviceId, _server.StoreId, _options.DeviceName, _options.Port), JsonOptions);
            try
            {
                await udp.SendAsync(offer, result.RemoteEndPoint, cancellationToken);
            }
            catch (SocketException)
            {
            }
        }
    }

    public void Dispose()
    {
        try
        {
            if (_profile is { } profile && _discovery is { } discovery) discovery.Unadvertise(profile);
            if (_discovery is { } serviceDiscovery)
            {
                serviceDiscovery.ServiceInstanceDiscovered -= OnInstanceDiscovered;
                serviceDiscovery.Dispose();
            }
            _mdns?.Stop();
            _mdns?.Dispose();
        }
        catch
        {
        }
        _profile = null;
        _discovery = null;
        _mdns = null;
        DisposeResponder();
    }

    private void DisposeResponder()
    {
        try { _responderCts?.Cancel(); } catch { }
        _udpResponder?.Dispose();
        _udpResponder = null;
        _responderCts?.Dispose();
        _responderCts = null;
    }
}

/// <summary>同步 HTTP 探活：/health 2 秒超时，禁用代理与自动 cookie。</summary>
public static class SyncHttp
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static HttpClient Create(TimeSpan timeout) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = timeout,
    };

    public static async Task<HealthResponse?> ProbeHealthAsync(string hostUrl, TimeSpan timeout)
    {
        try
        {
            using var http = Create(timeout);
            return await http.GetFromJsonAsync<HealthResponse>(hostUrl.TrimEnd('/') + SyncRoutes.Health, JsonOptions);
        }
        catch
        {
            return null;
        }
    }
}