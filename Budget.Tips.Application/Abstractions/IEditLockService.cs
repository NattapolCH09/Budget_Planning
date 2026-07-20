namespace Budget.Tips.Application.Abstractions;

/// <summary>Snapshot of who currently holds an edit lock, and since when.</summary>
public sealed record EditLockInfo(string UserId, string UserName, DateTimeOffset LastSeen);

/// <summary>Result of an acquire attempt — Holder is set whether acquired or not
/// (on success, Holder == the caller; on failure, Holder == the other user).</summary>
public sealed record EditLockResult(bool Acquired, EditLockInfo Holder);

/// <summary>
/// In-memory pessimistic edit lock for a budget slot (department/FY/BudgetType/ProjectCode).
/// Single-IIS-instance only — see InMemoryEditLockService. TTL-based: a page must call
/// <see cref="Renew"/> periodically (heartbeat) or the lock expires and becomes acquirable
/// again, so a closed browser never leaves a stuck lock.
/// </summary>
public interface IEditLockService
{
    /// <summary>Acquires the lock if free, expired, or already held by this same user (re-entrant).</summary>
    EditLockResult TryAcquire(string lockKey, string userId, string userName);

    /// <summary>Heartbeat — extends the TTL. No-op if this user does not hold the lock.</summary>
    void Renew(string lockKey, string userId);

    /// <summary>Releases the lock early. No-op if this user does not hold the lock.</summary>
    void Release(string lockKey, string userId);

    /// <summary>Current holder, or null if the slot is free or the lock has expired.</summary>
    EditLockInfo? GetHolder(string lockKey);
}
