using Makaretu.Dns;

namespace easyTodo.Client.Discovery;

/// <summary>
/// mDNS 广告（开发文档 12.2-1）：主机角色注册 _easytodo._tcp.local（含 IP 与端口），
/// 局域网内客户端扫描即见。进程退出 / StopAsync 时注销。
/// </summary>
public sealed class MdnsAdvertiser : IDisposable
{
    private MulticastService? _mdns;
    private ServiceDiscovery? _discovery;
    private ServiceProfile? _profile;

    public void Start(string deviceId, int port)
    {
        try
        {
            _mdns = new MulticastService();
            _discovery = new ServiceDiscovery(_mdns);
            _profile = new ServiceProfile(deviceId, "_easytodo._tcp", (ushort)port);
            _discovery.Advertise(_profile);
            _mdns.Start();
            Console.WriteLine($"[easyTodo][mdns] 已注册 _easytodo._tcp ({deviceId}:{port})");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[easyTodo][mdns] 广告注册失败（不影响手动填地址）: {ex.Message}");
            Dispose();
        }
    }

    public void Dispose()
    {
        try
        {
            if (_profile is { } p && _discovery is { } d) d.Unadvertise(p);
            _mdns?.Stop();
            _discovery?.Dispose();
            _mdns?.Dispose();
        }
        catch
        {
        }
        _profile = null;
        _discovery = null;
        _mdns = null;
    }
}
