using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Core.Physics;

/// <summary>
/// Priority lease arbiter for character control with TTL expiry and <see cref="IDisposable"/> release.
/// Higher <see cref="BehaviorPriority"/> values preempt lower leases; disposing or expiring
/// a higher-priority lease automatically restores the highest remaining active lease.
/// </summary>
public sealed class BehaviorArbiter
{
    private sealed class LeaseEntry
    {
        public required long Token { get; init; }
        public required string OwnerId { get; init; }
        public required BehaviorPriority Priority { get; init; }
        public double? ExpiresAtSec { get; init; }
    }

    private sealed class LeaseHandle : IDisposable
    {
        private readonly BehaviorArbiter _arbiter;
        private readonly long _token;
        private int _disposed;

        public LeaseHandle(BehaviorArbiter arbiter, long token)
        {
            _arbiter = arbiter;
            _token = token;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _arbiter.ReleaseByToken(_token);
            }
        }
    }

    private readonly object _gate = new();
    private readonly List<LeaseEntry> _leases = new(4);
    private readonly Func<double> _clockSec;
    private long _nextToken;

    public BehaviorArbiter(Func<double>? clockSec = null)
    {
        _clockSec = clockSec ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
    }

    public event Action<string?, BehaviorPriority?>? ActiveLeaseChanged;

    public string? CurrentOwnerId
    {
        get
        {
            lock (_gate)
            {
                PruneExpiredLocked(_clockSec());
                return GetTopLeaseLocked()?.OwnerId;
            }
        }
    }

    public BehaviorPriority? CurrentPriority
    {
        get
        {
            lock (_gate)
            {
                PruneExpiredLocked(_clockSec());
                return GetTopLeaseLocked()?.Priority;
            }
        }
    }

    public bool HasActiveLease => CurrentOwnerId is not null;

    public bool IsOwnedBy(string ownerId)
    {
        if (string.IsNullOrEmpty(ownerId))
        {
            return false;
        }

        return string.Equals(CurrentOwnerId, ownerId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Attempts to acquire a behavior lease at <paramref name="priority"/>.
    /// Succeeds if no strictly higher-priority lease is currently active; otherwise returns null.
    /// </summary>
    public IDisposable? TryAcquire(string ownerId, BehaviorPriority priority, TimeSpan? ttl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);

        string? prevOwner;
        BehaviorPriority? prevPriority;
        string? nextOwner;
        BehaviorPriority? nextPriority;
        long token;

        lock (_gate)
        {
            double now = _clockSec();
            PruneExpiredLocked(now);

            LeaseEntry? top = GetTopLeaseLocked();
            if (top is not null && top.Priority > priority && !string.Equals(top.OwnerId, ownerId, StringComparison.Ordinal))
            {
                return null;
            }

            prevOwner = top?.OwnerId;
            prevPriority = top?.Priority;

            // Replace any existing lease held by the same owner.
            for (int i = _leases.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_leases[i].OwnerId, ownerId, StringComparison.Ordinal))
                {
                    _leases.RemoveAt(i);
                }
            }

            double? expiresAt = ttl.HasValue && ttl.Value > TimeSpan.Zero
                ? now + ttl.Value.TotalSeconds
                : null;

            token = ++_nextToken;
            _leases.Add(new LeaseEntry
            {
                Token = token,
                OwnerId = ownerId,
                Priority = priority,
                ExpiresAtSec = expiresAt
            });

            LeaseEntry? newTop = GetTopLeaseLocked();
            nextOwner = newTop?.OwnerId;
            nextPriority = newTop?.Priority;
        }

        NotifyIfChanged(prevOwner, prevPriority, nextOwner, nextPriority);
        return new LeaseHandle(this, token);
    }

    public void Release(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return;
        }

        string? prevOwner;
        BehaviorPriority? prevPriority;
        string? nextOwner;
        BehaviorPriority? nextPriority;

        lock (_gate)
        {
            PruneExpiredLocked(_clockSec());
            LeaseEntry? prev = GetTopLeaseLocked();
            prevOwner = prev?.OwnerId;
            prevPriority = prev?.Priority;

            bool removed = false;
            for (int i = _leases.Count - 1; i >= 0; i--)
            {
                if (string.Equals(_leases[i].OwnerId, ownerId, StringComparison.Ordinal))
                {
                    _leases.RemoveAt(i);
                    removed = true;
                }
            }

            if (!removed)
            {
                return;
            }

            LeaseEntry? next = GetTopLeaseLocked();
            nextOwner = next?.OwnerId;
            nextPriority = next?.Priority;
        }

        NotifyIfChanged(prevOwner, prevPriority, nextOwner, nextPriority);
    }

    /// <summary>
    /// Prunes expired TTL leases using the supplied timestamp (or internal clock when null).
    /// </summary>
    public void PruneExpired(double? nowSec = null)
    {
        string? prevOwner;
        BehaviorPriority? prevPriority;
        string? nextOwner;
        BehaviorPriority? nextPriority;

        lock (_gate)
        {
            LeaseEntry? prev = GetTopLeaseLocked();
            prevOwner = prev?.OwnerId;
            prevPriority = prev?.Priority;

            PruneExpiredLocked(nowSec ?? _clockSec());

            LeaseEntry? next = GetTopLeaseLocked();
            nextOwner = next?.OwnerId;
            nextPriority = next?.Priority;
        }

        NotifyIfChanged(prevOwner, prevPriority, nextOwner, nextPriority);
    }

    private void ReleaseByToken(long token)
    {
        string? prevOwner;
        BehaviorPriority? prevPriority;
        string? nextOwner;
        BehaviorPriority? nextPriority;

        lock (_gate)
        {
            PruneExpiredLocked(_clockSec());
            LeaseEntry? prev = GetTopLeaseLocked();
            prevOwner = prev?.OwnerId;
            prevPriority = prev?.Priority;

            bool removed = false;
            for (int i = _leases.Count - 1; i >= 0; i--)
            {
                if (_leases[i].Token == token)
                {
                    _leases.RemoveAt(i);
                    removed = true;
                    break;
                }
            }

            if (!removed)
            {
                return;
            }

            LeaseEntry? next = GetTopLeaseLocked();
            nextOwner = next?.OwnerId;
            nextPriority = next?.Priority;
        }

        NotifyIfChanged(prevOwner, prevPriority, nextOwner, nextPriority);
    }

    private void PruneExpiredLocked(double nowSec)
    {
        for (int i = _leases.Count - 1; i >= 0; i--)
        {
            double? exp = _leases[i].ExpiresAtSec;
            if (exp.HasValue && nowSec >= exp.Value)
            {
                _leases.RemoveAt(i);
            }
        }
    }

    private LeaseEntry? GetTopLeaseLocked()
    {
        LeaseEntry? best = null;
        for (int i = 0; i < _leases.Count; i++)
        {
            LeaseEntry candidate = _leases[i];
            if (best is null ||
                candidate.Priority > best.Priority ||
                (candidate.Priority == best.Priority && candidate.Token > best.Token))
            {
                best = candidate;
            }
        }

        return best;
    }

    private void NotifyIfChanged(
        string? prevOwner,
        BehaviorPriority? prevPriority,
        string? nextOwner,
        BehaviorPriority? nextPriority)
    {
        if (!string.Equals(prevOwner, nextOwner, StringComparison.Ordinal) || prevPriority != nextPriority)
        {
            ActiveLeaseChanged?.Invoke(nextOwner, nextPriority);
        }
    }
}
