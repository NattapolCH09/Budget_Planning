using System.Collections.Concurrent;
using Budget.Tips.Application.Abstractions;

namespace Budget.Tips.Presentation.Services;

/// <summary>
/// Single-IIS-instance in-memory implementation of <see cref="IEditLockService"/>.
/// Registered as a Singleton — state must survive across requests/scopes for the lock
/// to actually serialize concurrent editors. Does NOT work across a web-garden or
/// multiple IIS instances (same caveat as InMemoryReportProgressReporter — see
/// CLAUDE.md §8 known issues).
/// </summary>
public sealed class InMemoryEditLockService : IEditLockService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

    private sealed record Entry(string UserId, string UserName, DateTimeOffset LastSeen);

    private readonly ConcurrentDictionary<string, Entry> _locks = new();

    public EditLockResult TryAcquire(string lockKey, string userId, string userName)
    {
        var now = DateTimeOffset.UtcNow;
        while (true)
        {
            if (_locks.TryGetValue(lockKey, out var cur))
            {
                var live = now - cur.LastSeen < Ttl;
                if (live && cur.UserId != userId)
                    return new EditLockResult(false, new EditLockInfo(cur.UserId, cur.UserName, cur.LastSeen));
                // Expired, or already ours — take/refresh it (CAS against what we just read).
                if (_locks.TryUpdate(lockKey, new Entry(userId, userName, now), cur))
                    return new EditLockResult(true, new EditLockInfo(userId, userName, now));
                // Someone else raced us between TryGetValue and TryUpdate — retry.
            }
            else if (_locks.TryAdd(lockKey, new Entry(userId, userName, now)))
                return new EditLockResult(true, new EditLockInfo(userId, userName, now));
            // Lost the TryAdd race → loop back to TryGetValue.
        }
    }

    public void Renew(string lockKey, string userId)
    {
        if (_locks.TryGetValue(lockKey, out var cur) && cur.UserId == userId)
            _locks.TryUpdate(lockKey, cur with { LastSeen = DateTimeOffset.UtcNow }, cur);
    }

    public void Release(string lockKey, string userId)
    {
        if (_locks.TryGetValue(lockKey, out var cur) && cur.UserId == userId)
            _locks.TryRemove(new KeyValuePair<string, Entry>(lockKey, cur));
    }

    public EditLockInfo? GetHolder(string lockKey) =>
        _locks.TryGetValue(lockKey, out var cur) && DateTimeOffset.UtcNow - cur.LastSeen < Ttl
            ? new EditLockInfo(cur.UserId, cur.UserName, cur.LastSeen)
            : null;
}
