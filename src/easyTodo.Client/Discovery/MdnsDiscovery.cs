using Makaretu.Dns;

namespace easyTodo.Client.Discovery;

/// <summary>
/// mDNS 发现（开发文档 12.2-1）：客户端扫描 _easytodo._tcp.local 的候选主机；
/// 兜底仍是手动填 IP:端口（跨子网 / AP 隔离，12.2-2）。
/// </summary>
public sealed class MdnsDiscovery : IDisposable
{
    private MulticastService? _mdns;
    private ServiceDiscovery? _discovery;

    /// <summary>发现一台候选主机即回调（deviceId, ip, port）；可重复触发。</summary>
    public event Action<string, string, ushort>? HostFound;

    public void Start()
    {
        try
        {
            _mdns = new MulticastService();
            _discovery = new ServiceDiscovery(_mdns);
            _discovery.ServiceInstanceDiscovered += OnInstanceDiscovered;
            _mdns.Start();
            _discovery.QueryServiceInstances("_easytodo._tcp");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[easyTodo][mdns] 扫描失败（可手动填 IP:端口）: {ex.Message}");
            Dispose();
        }
    }

    private void OnInstanceDiscovered(object? sender, ServiceInstanceDiscoveryEventArgs e)
    {
        var name = e.Message.Questions.FirstOrDefault()?.Name.ToString() ?? "";
        if (!name.Contains("_easytodo", StringComparison.OrdinalIgnoreCase)) return;
        foreach (var record in e.Message.Answers)
        {
            if (record is SRVRecord srv && srv.Target is { } target)
            {
                var port = srv.Port;
                // A 记录紧随其后给出地址
                foreach (var addr in e.Message.AdditionalRecords.OfType<ARecord>())
                {
                    HostFound?.Invoke(name.Split('.')[0], addr.Address.ToString(), port);
                    return;
                }
                // 兜底：本机查询目标主机名地址
                try
                {
                    var host = System.Net.Dns.GetHostEntry(target.ToString());
                    var ip = host.AddressList.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork);
                    if (ip is not null) HostFound?.Invoke(name.Split('.')[0], ip.ToString(), port);
                }
                catch
                {
                }
            }
        }
    }

    public void Dispose()
    {
        if (_discovery is { } d) d.ServiceInstanceDiscovered -= OnInstanceDiscovered;
        _discovery?.Dispose();
        _mdns?.Stop();
        _mdns?.Dispose();
        _discovery = null;
        _mdns = null;
    }
}
