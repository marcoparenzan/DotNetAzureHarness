using System.Collections.Concurrent;

namespace DotNetAzureHarness.RestCore.Auth;

/// <summary>Keeps one token per audience and asks the inner provider again only when the token is about to expire.</summary>
public sealed class CachingTokenProvider : ITokenProvider
{
    private readonly ITokenProvider inner;
    private readonly TimeSpan margin;
    private readonly TimeProvider time;
    private readonly ConcurrentDictionary<string, AccessToken> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Creates the cache.</summary>
    /// <param name="inner">The provider that really gets tokens.</param>
    /// <param name="refreshMargin">How long before expiry a token is considered stale. Default 5 minutes.</param>
    /// <param name="time">Clock.</param>
    public CachingTokenProvider(ITokenProvider inner, TimeSpan? refreshMargin = null, TimeProvider? time = null)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        margin = refreshMargin ?? TimeSpan.FromMinutes(5);
        this.time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        var key = Audiences.Normalize(resource);
        if (cache.TryGetValue(key, out var cached) && IsFresh(cached))
            return cached;

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (cache.TryGetValue(key, out cached) && IsFresh(cached))
                return cached;
            var token = await inner.GetTokenAsync(key, cancellationToken).ConfigureAwait(false);
            cache[key] = token;
            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Forgets every cached token (for example after a 401).</summary>
    public void Clear() => cache.Clear();

    private bool IsFresh(AccessToken t) => t.ExpiresOn - margin > time.GetUtcNow();
}

/// <summary>Helpers for token providers.</summary>
public static class TokenProviderExtensions
{
    /// <summary>Wraps the provider with a <see cref="CachingTokenProvider"/>.</summary>
    public static CachingTokenProvider WithCache(this ITokenProvider provider, TimeSpan? refreshMargin = null, TimeProvider? time = null) =>
        provider as CachingTokenProvider ?? new CachingTokenProvider(provider, refreshMargin, time);
}
