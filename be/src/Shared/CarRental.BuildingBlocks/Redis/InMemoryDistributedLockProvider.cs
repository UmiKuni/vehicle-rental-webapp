namespace CarRental.BuildingBlocks.Redis;

/// <summary>
/// Process-local <see cref="IDistributedLockProvider"/> backed by ref-counted keyed <see cref="SemaphoreSlim"/> instances.
/// </summary>
public sealed class InMemoryDistributedLockProvider : IDistributedLockProvider
{
    private readonly object _gate = new();
    private readonly Dictionary<string, LockEntry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock;

    public InMemoryDistributedLockProvider(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
    }

    public Task<IDistributedLockHandle?> TryAcquireAsync(
        string key,
        TimeSpan ttl,
        TimeSpan waitTimeout,
        CancellationToken ct = default) =>
        TryAcquireAsync(key, ttl, waitTimeout, failOpen: true, ct);

    public async Task<IDistributedLockHandle?> TryAcquireAsync(
        string key,
        TimeSpan ttl,
        TimeSpan waitTimeout,
        bool failOpen,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (ttl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ttl), "Lock TTL must be positive.");

        var entry = RentEntry(key);
        var acquired = false;
        try
        {
            acquired = waitTimeout <= TimeSpan.Zero
                ? await entry.Semaphore.WaitAsync(0, ct)
                : await entry.Semaphore.WaitAsync(waitTimeout, ct);

            if (!acquired)
            {
                ReturnEntry(key, entry, releaseSemaphore: false);
                return null;
            }

            var expiresAt = _clock.GetUtcNow().Add(ttl);
            return new InMemoryLockHandle(key, entry, expiresAt, this);
        }
        catch
        {
            ReturnEntry(key, entry, releaseSemaphore: acquired);
            throw;
        }
    }

    private LockEntry RentEntry(string key)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                entry = new LockEntry();
                _entries[key] = entry;
            }

            entry.RefCount++;
            return entry;
        }
    }

    private void ReturnEntry(string key, LockEntry entry, bool releaseSemaphore)
    {
        if (releaseSemaphore)
        {
            entry.Semaphore.Release();
        }

        var shouldDispose = false;
        lock (_gate)
        {
            entry.RefCount--;
            if (entry.RefCount == 0 && _entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
            {
                _entries.Remove(key);
                shouldDispose = true;
            }
        }

        if (shouldDispose)
        {
            entry.Semaphore.Dispose();
        }
    }

    private sealed class LockEntry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);
        public int RefCount { get; set; }
    }

    private sealed class InMemoryLockHandle(
        string key,
        LockEntry entry,
        DateTimeOffset expiresAt,
        InMemoryDistributedLockProvider owner) : IDistributedLockHandle
    {
        private int _disposed;

        public string Key { get; } = key;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.ReturnEntry(Key, entry, releaseSemaphore: true);
            }

            return ValueTask.CompletedTask;
        }
    }
}

