using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Serilog;

namespace easyTodo.App.Infrastructure.Sync;

public enum PortOccupancyStatus
{
    /// <summary>端口数字不合法（0 / 负数 / 超过 65535）。</summary>
    InvalidPort,

    /// <summary>端口空闲，可以监听。</summary>
    Available,

    /// <summary>本程序自己占着（当前主机端口），改回同一端口不算冲突。</summary>
    UsedBySelf,

    /// <summary>被其他程序 / 系统占用。</summary>
    UsedByOther,
}

public readonly record struct PortOccupancyResult(
    PortOccupancyStatus Status,
    int? ProcessId = null,
    string? ProcessName = null)
{
    /// <summary>是否可以直接用作主机端口（空闲或本来就是自己占的）。</summary>
    public bool CanUse => Status is PortOccupancyStatus.Available or PortOccupancyStatus.UsedBySelf;
}

/// <summary>更新端口弹窗里展示的占用说明（纯函数）。</summary>
public static class PortOccupancyText
{
    public static string Describe(int port, PortOccupancyResult result) => result.Status switch
    {
        PortOccupancyStatus.InvalidPort => "端口必须是 1–65535 的数字",
        PortOccupancyStatus.Available => $"端口 {port} 可用",
        PortOccupancyStatus.UsedBySelf => $"端口 {port} 正由 easyTodo 使用，可以保持",
        _ => string.IsNullOrWhiteSpace(result.ProcessName)
            ? $"端口 {port} 已被其他程序占用，请更换端口"
            : $"端口 {port} 已被 {result.ProcessName} 占用，请更换端口",
    };
}

/// <summary>系统 TCP 连接表里的一行（只保留本地端口与属主进程）。</summary>
public readonly record struct TcpConnectionOwner(int LocalPort, int OwningPid);

/// <summary>解析 GetExtendedTcpTable(TCP_TABLE_OWNER_PID_ALL, AF_INET) 返回的缓冲区（纯函数，供单测）。</summary>
public static class TcpOwnerTableParser
{
    /// <summary>MIB_TCPROW_OWNER_PID：6 个 DWORD，共 24 字节；本地端口在偏移 8（网络字节序，取低 16 位）。</summary>
    public const int RowSize = 24;

    public static IReadOnlyList<TcpConnectionOwner> Parse(ReadOnlySpan<byte> table)
    {
        if (table.Length < sizeof(int)) return [];
        var count = BinaryPrimitives.ReadInt32LittleEndian(table);
        if (count <= 0) return [];

        var rows = new List<TcpConnectionOwner>(Math.Min(count, (table.Length - sizeof(int)) / RowSize));
        for (var i = 0; i < count; i++)
        {
            var offset = sizeof(int) + i * RowSize;
            if (offset + RowSize > table.Length) break;
            var localPort = (table[offset + 8] << 8) | table[offset + 9];
            var pid = BinaryPrimitives.ReadInt32LittleEndian(table.Slice(offset + 20, sizeof(int)));
            rows.Add(new TcpConnectionOwner(localPort, pid));
        }
        return rows;
    }
}

/// <summary>端口占用检测：先查系统连接表拿占用进程名，查不到再尝试独占绑定确认是否空闲。</summary>
public static class PortOccupancyProbe
{
    private const int AfInet = 2;
    private const int TcpTableOwnerPidAll = 5;
    private const int ErrorInsufficientBuffer = 122;

    public static PortOccupancyResult Check(int port)
    {
        if (port is < 1 or > 65535) return new PortOccupancyResult(PortOccupancyStatus.InvalidPort);

        try
        {
            int? otherPid = null;
            var systemFound = false;
            foreach (var row in QueryConnections())
            {
                if (row.LocalPort != port) continue;
                if (row.OwningPid == Environment.ProcessId)
                    return new PortOccupancyResult(PortOccupancyStatus.UsedBySelf, row.OwningPid, "easyTodo");
                if (row.OwningPid > 0) otherPid ??= row.OwningPid;
                else systemFound = true;
            }
            if (otherPid is { } pid)
                return new PortOccupancyResult(PortOccupancyStatus.UsedByOther, pid, ProcessName(pid));
            if (systemFound)
                return new PortOccupancyResult(PortOccupancyStatus.UsedByOther, 0, "系统进程");
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "读取 TCP 连接表失败，改用绑定探测端口 {Port}", port);
        }

        return CanBind(port)
            ? new PortOccupancyResult(PortOccupancyStatus.Available)
            : new PortOccupancyResult(PortOccupancyStatus.UsedByOther);
    }

    private static bool CanBind(int port)
    {
        try
        {
            // 独占绑定才能发现「别的程序以 SO_REUSEADDR 占着同端口」的情况
            using var listener = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static string? ProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static IReadOnlyList<TcpConnectionOwner> QueryConnections()
    {
        var size = 0;
        var probe = GetExtendedTcpTable(IntPtr.Zero, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
        if (probe != ErrorInsufficientBuffer || size == 0) return [];

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var result = GetExtendedTcpTable(buffer, ref size, false, AfInet, TcpTableOwnerPidAll, 0);
            if (result != 0) return [];
            var bytes = new byte[size];
            Marshal.Copy(buffer, bytes, 0, size);
            return TcpOwnerTableParser.Parse(bytes);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern int GetExtendedTcpTable(
        IntPtr tcpTable, ref int size, bool order, int addressFamily, int tableClass, int reserved);
}
