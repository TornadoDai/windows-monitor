using WinMon.Contracts.Config;
using WinMon.Workers.WebMirror;
using Xunit;

namespace WinMon.Contracts.Tests;

public sealed class WebMirrorSecurityTests
{
    [Fact]
    public void SessionCookie_GenerateAndValidate_SucceedsAndIncludesHardenedAttributes()
    {
        const string activeToken = "a1b2c3d4e5f60718293a4b5c6d7e8f90";

        var cookie1 = WebMirrorSecurity.CreateSessionCookieValue(activeToken);
        var cookie2 = WebMirrorSecurity.CreateSessionCookieValue(activeToken);

        Assert.NotEqual(cookie1, cookie2);
        Assert.True(WebMirrorSecurity.ValidateSessionCookie(cookie1, activeToken));
        Assert.True(WebMirrorSecurity.ValidateSessionCookie(cookie2, activeToken));

        var fixedCookie = WebMirrorSecurity.CreateSessionCookieValue(activeToken, "fixed-nonce-01");
        Assert.StartsWith("fixed-nonce-01.", fixedCookie, StringComparison.Ordinal);
        Assert.True(WebMirrorSecurity.ValidateSessionCookie(fixedCookie, activeToken));

        var setCookieHeader = WebMirrorSecurity.BuildSessionSetCookieHeader(cookie1);
        Assert.Contains($"{WebMirrorSecurity.SessionCookieName}={cookie1}", setCookieHeader, StringComparison.Ordinal);
        Assert.Contains("HttpOnly", setCookieHeader, StringComparison.Ordinal);
        Assert.Contains("SameSite=Strict", setCookieHeader, StringComparison.Ordinal);
        Assert.Contains("Path=/", setCookieHeader, StringComparison.Ordinal);

        var clearHeader = WebMirrorSecurity.BuildClearSessionSetCookieHeader();
        Assert.Contains("Max-Age=0", clearHeader, StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => WebMirrorSecurity.CreateSessionCookieValue(string.Empty));
    }

    [Fact]
    public void SessionCookie_TamperedOrMalformed_IsRejected()
    {
        const string activeToken = "secret-token-for-tamper-tests-01";
        var validCookie = WebMirrorSecurity.CreateSessionCookieValue(activeToken, "nonce001");
        var dotIndex = validCookie.IndexOf('.');
        var nonce = validCookie[..dotIndex];
        var macHex = validCookie[(dotIndex + 1)..];

        // Flip a single character in the HMAC digest
        var flippedFirstChar = macHex[0] == 'a' ? 'b' : 'a';
        var tamperedMacCookie = $"{nonce}.{flippedFirstChar}{macHex[1..]}";
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(tamperedMacCookie, activeToken));

        // Tamper with nonce while keeping original MAC
        var tamperedNonceCookie = $"nonce002.{macHex}";
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(tamperedNonceCookie, activeToken));

        // Malformed structures
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(null, activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(string.Empty, activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie("nodotvalue", activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(".onlymac", activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie("onlynonce.", activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie($"{nonce}.{macHex}.extra", activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie($"{nonce}.{macHex[..^2]}", activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie($"bad nonce.{macHex}", activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie($"{nonce}.{new string('z', 64)}", activeToken));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(validCookie, string.Empty));
    }

    [Fact]
    public void SessionCookie_TokenRotation_ImmediatelyInvalidatesPriorSessions()
    {
        const string tokenV1 = "token-version-1-abcdef0123456789";
        const string tokenV2 = "token-version-2-9876543210fedcba";

        var v1Cookie = WebMirrorSecurity.CreateSessionCookieValue(tokenV1);
        var v1CookieHeader = $"other=1; {WebMirrorSecurity.SessionCookieName}={v1Cookie}";

        Assert.True(WebMirrorSecurity.ValidateSessionCookie(v1Cookie, tokenV1));
        Assert.True(WebMirrorSecurity.IsAuthorized(authorizationHeader: null, cookieHeader: v1CookieHeader, activeToken: tokenV1));

        // Immediately rejected once AccessToken rotates
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(v1Cookie, tokenV2));
        Assert.False(WebMirrorSecurity.IsAuthorized(authorizationHeader: null, cookieHeader: v1CookieHeader, activeToken: tokenV2));

        // Fresh session minted under rotated token succeeds under V2 and fails under V1
        var v2Cookie = WebMirrorSecurity.CreateSessionCookieValue(tokenV2);
        Assert.True(WebMirrorSecurity.ValidateSessionCookie(v2Cookie, tokenV2));
        Assert.False(WebMirrorSecurity.ValidateSessionCookie(v2Cookie, tokenV1));
    }

    [Fact]
    public void BearerAndCredentialValidation_EnforcesExactMatchAndRejectsQueryTokenOnly()
    {
        const string activeToken = "bearer-secret-token-778899";

        Assert.True(WebMirrorSecurity.ValidateAccessToken(activeToken, activeToken));
        Assert.False(WebMirrorSecurity.ValidateAccessToken(activeToken.ToUpperInvariant(), activeToken));
        Assert.False(WebMirrorSecurity.ValidateAccessToken(activeToken + "x", activeToken));
        Assert.False(WebMirrorSecurity.ValidateAccessToken(activeToken[..^1], activeToken));
        Assert.False(WebMirrorSecurity.ValidateAccessToken(null, activeToken));
        Assert.False(WebMirrorSecurity.ValidateAccessToken(string.Empty, activeToken));

        Assert.Equal(activeToken, WebMirrorSecurity.ExtractBearerToken($"Bearer {activeToken}"));
        Assert.Equal(activeToken, WebMirrorSecurity.ExtractBearerToken($"bearer  {activeToken}  "));
        Assert.Null(WebMirrorSecurity.ExtractBearerToken($"Basic {activeToken}"));
        Assert.Null(WebMirrorSecurity.ExtractBearerToken("Bearer    "));
        Assert.Null(WebMirrorSecurity.ExtractBearerToken(null));

        Assert.True(WebMirrorSecurity.IsAuthorized($"Bearer {activeToken}", null, activeToken));
        Assert.False(WebMirrorSecurity.IsAuthorized("Bearer wrong-token", null, activeToken));

        // Quoted cookie extraction
        var extracted = WebMirrorSecurity.ExtractCookieValue($"a=1; {WebMirrorSecurity.SessionCookieName}=\"abc.def\"; b=2");
        Assert.Equal("abc.def", extracted);

        // Disallowed URL query token alone must never authorize
        var queryOnlyCredential = new AuthCredential(BearerToken: null, SessionCookie: null, HasDisallowedQueryToken: true);
        Assert.True(queryOnlyCredential.HasAnyCredential);
        Assert.False(WebMirrorSecurity.IsCredentialValid(queryOnlyCredential, activeToken));

        // Safe bind-host normalization defaults to loopback
        Assert.Equal("127.0.0.1", WebMirrorSecurity.NormalizeBindHost(null));
        Assert.Equal("127.0.0.1", WebMirrorSecurity.NormalizeBindHost("  "));
        Assert.Equal("+", WebMirrorSecurity.NormalizeBindHost("0.0.0.0"));
        Assert.Equal("http://127.0.0.1:9200/", WebMirrorSecurity.BuildListenPrefix(string.Empty, 0));
    }

    [Fact]
    public async Task TryAcquireSseSlot_EnforcesMaxConcurrentClientsAndAllowsReuseAfterRelease()
    {
        Assert.Equal(10, WebMirrorSecurity.MaxConcurrentSseClients);

        var activeClients = 0;

        for (var i = 0; i < WebMirrorSecurity.MaxConcurrentSseClients; i++)
        {
            Assert.True(WebMirrorSecurity.TryAcquireSseSlot(ref activeClients));
        }

        Assert.Equal(WebMirrorSecurity.MaxConcurrentSseClients, activeClients);
        Assert.False(WebMirrorSecurity.TryAcquireSseSlot(ref activeClients));
        Assert.Equal(WebMirrorSecurity.MaxConcurrentSseClients, activeClients);

        // Release one slot and confirm exactly one new client can acquire
        Interlocked.Decrement(ref activeClients);
        Assert.Equal(9, activeClients);
        Assert.True(WebMirrorSecurity.TryAcquireSseSlot(ref activeClients));
        Assert.Equal(10, activeClients);
        Assert.False(WebMirrorSecurity.TryAcquireSseSlot(ref activeClients));

        // Concurrent contention test: 32 callers racing for 10 slots -> exactly 10 succeed
        var concurrentActive = 0;
        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ =>
            Task.Run(() => WebMirrorSecurity.TryAcquireSseSlot(ref concurrentActive))));

        Assert.Equal(WebMirrorSecurity.MaxConcurrentSseClients, results.Count(ok => ok));
        Assert.Equal(WebMirrorSecurity.MaxConcurrentSseClients, concurrentActive);
    }

    [Fact]
    public void AuthRateLimiter_BlocksAtThresholdWithPositiveRetryAfterAndExpiresAfterWindow()
    {
        var now = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var limiter = new AuthRateLimiter(
            maxFailedAttempts: 10,
            window: TimeSpan.FromSeconds(60),
            maxTrackedIps: 1024,
            utcNow: () => now);

        const string ip = "192.168.1.50";

        // First 9 failures remain below block threshold
        for (var i = 1; i < 10; i++)
        {
            var blocked = limiter.RecordFailure(ip, out var retry);
            Assert.False(blocked);
            Assert.Equal(0, retry);
            Assert.False(limiter.IsBlocked(ip, out _));
        }

        // 10th failure trips the limiter with positive Retry-After
        var blockedAt10 = limiter.RecordFailure(ip, out var retryAt10);
        Assert.True(blockedAt10);
        Assert.Equal(60, retryAt10);

        Assert.True(limiter.IsBlocked(ip, out var retryWhileBlocked));
        Assert.True(retryWhileBlocked > 0);

        // Excess failure while blocked stays blocked with positive Retry-After
        now = now.AddSeconds(25);
        Assert.True(limiter.RecordFailure(ip, out var retryAfter25s));
        Assert.Equal(35, retryAfter25s);

        // Unrelated IP is unaffected
        Assert.False(limiter.IsBlocked("192.168.1.51", out var otherRetry));
        Assert.Equal(0, otherRetry);

        // Window expiry unblocks and prunes the bucket
        now = now.AddSeconds(36);
        Assert.False(limiter.IsBlocked(ip, out var retryAfterExpiry));
        Assert.Equal(0, retryAfterExpiry);
        Assert.Equal(0, limiter.TrackedIpCount);
    }

    [Fact]
    public void AuthRateLimiter_RecordSuccess_ClearsFailureStateImmediately()
    {
        var now = new DateTimeOffset(2026, 6, 1, 11, 0, 0, TimeSpan.Zero);
        var limiter = new AuthRateLimiter(
            maxFailedAttempts: 5,
            window: TimeSpan.FromSeconds(60),
            maxTrackedIps: 128,
            utcNow: () => now);

        const string ip = "10.0.0.42";
        for (var i = 0; i < 5; i++)
        {
            limiter.RecordFailure(ip, out _);
        }

        Assert.True(limiter.IsBlocked(ip, out var retryBefore));
        Assert.True(retryBefore > 0);

        limiter.RecordSuccess(ip);

        Assert.False(limiter.IsBlocked(ip, out var retryAfter));
        Assert.Equal(0, retryAfter);
        Assert.False(limiter.RecordFailure(ip, out _));
    }

    [Fact]
    public void AuthRateLimiter_HighCardinalityIps_StaysStrictlyBoundedAtMaxTrackedIps()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var limiter = new AuthRateLimiter(
            maxFailedAttempts: 2,
            window: TimeSpan.FromMinutes(5),
            maxTrackedIps: AuthRateLimiter.DefaultMaxTrackedIps,
            utcNow: () => now);

        for (var i = 0; i < 1500; i++)
        {
            now = now.AddMilliseconds(10);
            var ip = $"10.{(i >> 8) & 0xFF}.{i & 0xFF}.1";
            limiter.RecordFailure(ip, out _);
            limiter.RecordFailure(ip, out _);
            Assert.True(limiter.TrackedIpCount <= AuthRateLimiter.DefaultMaxTrackedIps);
        }

        Assert.Equal(AuthRateLimiter.DefaultMaxTrackedIps, limiter.TrackedIpCount);

        // Earliest IP was evicted while the newest IP remains blocked
        Assert.False(limiter.IsBlocked("10.0.0.1", out _));
        var newestIdx = 1499;
        var newestIp = $"10.{(newestIdx >> 8) & 0xFF}.{newestIdx & 0xFF}.1";
        Assert.True(limiter.IsBlocked(newestIp, out var newestRetry));
        Assert.True(newestRetry > 0);
    }

    [Fact]
    public void ConfigCache_OnlyReloadsWhenWriteTimestampChangesOrForced()
    {
        var now = new DateTimeOffset(2026, 6, 1, 13, 0, 0, TimeSpan.Zero);
        var writeTime = new DateTime(2026, 6, 1, 12, 59, 0, DateTimeKind.Utc);
        var loadCount = 0;

        var cache = new ConfigCache(
            configPath: "virtual-config.json",
            checkInterval: TimeSpan.FromSeconds(2),
            loader: _ =>
            {
                loadCount++;
                return new AppConfig { WebMirror = new WebMirrorConfig { AccessToken = $"tok-{loadCount}" } };
            },
            getLastWriteTimeUtc: _ => writeTime,
            utcNow: () => now);

        var c1 = cache.GetCurrent();
        Assert.Equal(1, loadCount);
        Assert.Equal("tok-1", c1.WebMirror.AccessToken);

        // Within 2s check interval: no reload even if write time changed
        now = now.AddSeconds(1);
        writeTime = writeTime.AddSeconds(1);
        var c2 = cache.GetCurrent();
        Assert.Equal(1, loadCount);
        Assert.Equal("tok-1", c2.WebMirror.AccessToken);

        // After 2s interval with changed write time: reloads once
        now = now.AddSeconds(2);
        var c3 = cache.GetCurrent();
        Assert.Equal(2, loadCount);
        Assert.Equal("tok-2", c3.WebMirror.AccessToken);

        // After another 2s with unchanged write time: serves cached value without reloading
        now = now.AddSeconds(3);
        var c4 = cache.GetCurrent();
        Assert.Equal(2, loadCount);
        Assert.Equal("tok-2", c4.WebMirror.AccessToken);

        // ForceReload bypasses interval and timestamp check
        var c5 = cache.ForceReload();
        Assert.Equal(3, loadCount);
        Assert.Equal("tok-3", c5.WebMirror.AccessToken);
    }
}
