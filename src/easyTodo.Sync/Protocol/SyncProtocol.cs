using System.Security.Cryptography;
using System.Text;
using easyTodo.Core.Models;
using easyTodo.Core.Relations;
using easyTodo.Sync.Contracts;

namespace easyTodo.Sync.Protocol;

/// <summary>
/// 冲突裁决（开发文档 §7.5）：记录级 LWW——UpdatedAt 新者胜，相等则 DeviceId 字典序大者胜；
/// 墓碑参与同样规则；父墓碑递归推导后代为墓碑。
/// </summary>
public static class LastWriteWinsResolver
{
    public enum Outcome
    {
        IncomingWins,
        ExistingWins,
    }

    public static Outcome Compare(TodoTask existing, TodoTask incoming)
    {
        if (incoming.UpdatedAt > existing.UpdatedAt) return Outcome.IncomingWins;
        if (incoming.UpdatedAt < existing.UpdatedAt) return Outcome.ExistingWins;
        return string.CompareOrdinal(incoming.DeviceId, existing.DeviceId) > 0
            ? Outcome.IncomingWins
            : Outcome.ExistingWins;
    }

    public static (List<string> Applied, List<RejectedItem> Rejected, List<TodoTask> Merged, long NewRevision)
        ApplyChanges(IReadOnlyList<TodoTask> authoritative, IReadOnlyList<TodoTask> changes, long currentRevision)
    {
        var applied = new List<string>();
        var rejected = new List<RejectedItem>();
        var merged = authoritative.Select(t => t with { }).ToList();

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
                    desc.DeletedAt = desc.UpdatedAt;
                    desc.Revision = revision;
                }
            }
        }
    }
}

/// <summary>六位 PIN 一次性挑战证明（开发文档 §6.2）。</summary>
public static class PairingProof
{
    public const string MessagePrefix = "easytodo-pair-v2";

    public static string BuildMessage(string challengeId, string serverNonce, string deviceId, string clientNonce) =>
        $"{MessagePrefix}\n{challengeId}\n{serverNonce}\n{deviceId}\n{clientNonce}";

    public static string Compute(string pin, string challengeId, string serverNonce, string deviceId, string clientNonce)
    {
        var message = BuildMessage(challengeId, serverNonce, deviceId, clientNonce);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(pin));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(message)));
    }

    public static bool FixedTimeEquals(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string NewNonce() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
}

/// <summary>Token 只以 SHA-256 十六进制保存（§6.4）。</summary>
public static class TokenHasher
{
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}

/// <summary>配对尝试限流（§6.3）：IP 与设备 ID 各自 5 次失败冷却 15 分钟；全局 30 次/分钟。</summary>
public sealed class PairingRateLimiter
{
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, (int Failures, DateTimeOffset? BlockedUntil)> _ipFailures = [];
    private readonly Dictionary<string, (int Failures, DateTimeOffset? BlockedUntil)> _deviceFailures = [];
    private readonly Queue<DateTimeOffset> _globalAttempts = [];
    private readonly object _gate = new();

    public PairingRateLimiter(TimeProvider? clock = null) => _clock = clock ?? TimeProvider.System;

    public bool IsBlocked(string ip, string deviceId)
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            Prune(now);
            return Blocked(_ipFailures, ip, now) || Blocked(_deviceFailures, deviceId, now);
        }
    }

    /// <summary>记录一次全局配对尝试；超过每分钟上限返回 false（本次尝试直接拒绝）。</summary>
    public bool TryEnterAttempt()
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            Prune(now);
            while (_globalAttempts.Count > 0 && now - _globalAttempts.Peek() > TimeSpan.FromMinutes(1))
                _globalAttempts.Dequeue();
            if (_globalAttempts.Count >= SyncProtocol.PairingGlobalAttemptsPerMinute) return false;
            _globalAttempts.Enqueue(now);
            return true;
        }
    }

    public void RegisterFailure(string ip, string deviceId)
    {
        var now = _clock.GetUtcNow();
        lock (_gate)
        {
            Bump(_ipFailures, ip, now);
            Bump(_deviceFailures, deviceId, now);
        }
    }

    public void Reset(string ip, string deviceId)
    {
        lock (_gate)
        {
            _ipFailures.Remove(ip);
            _deviceFailures.Remove(deviceId);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var key in _ipFailures.Where(pair => pair.Value.BlockedUntil is { } until && until <= now)
                     .Select(pair => pair.Key).ToArray())
            _ipFailures.Remove(key);
        foreach (var key in _deviceFailures.Where(pair => pair.Value.BlockedUntil is { } until && until <= now)
                     .Select(pair => pair.Key).ToArray())
            _deviceFailures.Remove(key);
    }

    private static bool Blocked(
        Dictionary<string, (int Failures, DateTimeOffset? BlockedUntil)> table, string key, DateTimeOffset now)
        => table.TryGetValue(key, out var entry) && entry.BlockedUntil is { } until && until > now;

    private void Bump(Dictionary<string, (int Failures, DateTimeOffset? BlockedUntil)> table, string key, DateTimeOffset now)
    {
        var failures = table.TryGetValue(key, out var entry) ? entry.Failures : 0;
        failures++;
        table[key] = failures >= SyncProtocol.PairingFailureLimit
            ? (0, now.AddMinutes(SyncProtocol.PairingCooldownMinutes))
            : (failures, null);
    }
}