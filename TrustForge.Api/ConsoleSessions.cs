using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Memory;

namespace TrustForge.Api;

// The browser only gets a host-only session handle and a short-lived access token.
internal sealed class ConsoleSessions : IDisposable
{
    private const string Cookie = "__Host-tf-console";
    private readonly MemoryCache _sessions = new(new MemoryCacheOptions { SizeLimit = 2048 });
    private sealed class Entry(bool sso, bool portal)
    {
        internal readonly bool Sso = sso;
        internal readonly bool Portal = portal;
        internal readonly SemaphoreSlim Gate = new(1);
        internal readonly Guid Generation = Guid.NewGuid();
        internal ConsoleTokens Tokens = null!;
        internal DateTimeOffset Until;
    }
    private static CookieOptions Options() => new() { HttpOnly = true, Secure = true, Path = "/", SameSite = SameSiteMode.Strict };

    public async Task<IResult> Handle(HttpContext ctx, ConsoleLogin input, ConsoleIdentity identity, CancellationToken ct)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        if (ctx.Request.Headers["X-TrustForge-Console"] != "1" || input.RefreshToken != null ||
            (ctx.Request.Headers.TryGetValue("Sec-Fetch-Site", out var site) && site != "same-origin"))
            return Results.BadRequest();
        var key = ctx.Request.Cookies[Cookie] ?? "";
        if (input.Restore || input.Logout)
        {
            if (!_sessions.TryGetValue<Entry>(key, out var entry) || entry == null)
                return input.Logout ? Results.Unauthorized() : Results.NoContent();
            await entry.Gate.WaitAsync(ct);
            try
            {
                if (_sessions.Get(key) != entry)
                    return input.Logout ? Results.Unauthorized() : Results.NoContent();
                if (input.Logout)
                {
                    Forget(ctx, key);
                    return await identity.LoginAsync(new(null, null, entry.Tokens.Refresh, true, entry.Sso, Portal: entry.Portal), ct);
                }
                if (entry.Portal != input.Portal) return Results.NoContent();
                if (entry.Until > DateTimeOffset.UtcNow.AddSeconds(30)) return Access(entry);
                var renewed = await identity.LoginAsync(new(null, null, entry.Tokens.Refresh, Sso: entry.Sso, Portal: entry.Portal), ct);
                if (renewed is Ok<ConsoleTokens> { Value: { } tokens })
                    return Save(key, entry, tokens);
                if (renewed is UnauthorizedHttpResult) Forget(ctx, key);
                return renewed;
            }
            finally { entry.Gate.Release(); }
        }
        var result = await identity.LoginAsync(input, ct);
        if (result is not Ok<ConsoleTokens> { Value: { } issued }) return result;
        _sessions.Remove(key);
        key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        ctx.Response.Cookies.Append(Cookie, key, Options());
        return Save(key, new Entry(input.Sso, input.Portal), issued);
    }

    private IResult Save(string key, Entry entry, ConsoleTokens tokens)
    {
        entry.Tokens = tokens;
        entry.Until = DateTimeOffset.UtcNow.AddSeconds(tokens.Seconds);
        int seconds = tokens.RefreshSeconds > 0 ? Math.Min(tokens.RefreshSeconds, 28800) : 1800;
        _sessions.Set(key, entry, new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromSeconds(seconds)));
        return Access(entry);
    }
    private static IResult Access(Entry entry) => Results.Ok(new {
        entry.Tokens.Access, entry.Generation, entry.Sso, seconds = (int)(entry.Until - DateTimeOffset.UtcNow).TotalSeconds
    });
    private void Forget(HttpContext ctx, string key)
    {
        _sessions.Remove(key);
        ctx.Response.Cookies.Delete(Cookie, Options());
    }
    public void Dispose() => _sessions.Dispose();
}
