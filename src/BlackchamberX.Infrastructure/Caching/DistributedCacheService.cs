using System.Collections.Concurrent;

namespace BlackchamberX.Infrastructure.Caching;

public sealed class CacheOptions
{
    public string Provider { get; set; } = "Memory"; // "Memory" or "Redis"
    public string? RedisConnectionString { get; set; }
    public int DefaultTtlSeconds { get; set; } = 300;
}

public interface IDistributedCacheService
{
    Task<byte[]?> GetAsync(string key, CancellationToken ct = default);
    Task SetAsync(string key, byte[] value, TimeSpan? expiry = null, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);
}

/// <summary>
/// High-throughput in-memory distributed cache fallback with TTL support.
/// </summary>
public sealed class MemoryDistributedCacheService : IDistributedCacheService
{
    private sealed record CacheEntry(byte[] Data, DateTime? ExpiresUtc);
    private readonly ConcurrentDictionary<string, CacheEntry> _store = new(StringComparer.Ordinal);

    /// <summary>Reads a cached value.</summary>
    /// <remarks>How it works: Returns it when present and not expired. Purpose: Fast repeated lookups.</remarks>
    public Task<byte[]?> GetAsync(string key, CancellationToken ct = default)
    {
        if (_store.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresUtc.HasValue && entry.ExpiresUtc.Value < DateTime.UtcNow)
            {
                _store.TryRemove(key, out _);
                return Task.FromResult<byte[]?>(null);
            }
            return Task.FromResult<byte[]?>(entry.Data);
        }
        return Task.FromResult<byte[]?>(null);
    }

    /// <summary>Stores a value with an optional expiry.</summary>
    /// <remarks>How it works: Saves it in the in-memory store. Purpose: Caching.</remarks>
    public Task SetAsync(string key, byte[] value, TimeSpan? expiry = null, CancellationToken ct = default)
    {
        var exp = expiry.HasValue ? DateTime.UtcNow.Add(expiry.Value) : (DateTime?)null;
        _store[key] = new CacheEntry(value, exp);
        return Task.CompletedTask;
    }

    /// <summary>Removes a cached value.</summary>
    /// <remarks>How it works: Deletes the key. Purpose: Cache invalidation.</remarks>
    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _store.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}
