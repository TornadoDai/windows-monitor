using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace WinMon.Workers.WebMirror;

internal readonly record struct AuthCredential(
    string? BearerToken,
    string? SessionCookie,
    bool HasDisallowedQueryToken)
{
    public bool HasAnyCredential =>
        !string.IsNullOrEmpty(BearerToken) ||
        !string.IsNullOrEmpty(SessionCookie) ||
        HasDisallowedQueryToken;
}

internal static class WebMirrorSecurity
{
    public const string SessionCookieName = "winmon_session";
    public const string DefaultBindAddress = "127.0.0.1";
    public const int DefaultPort = 9200;
    public const int MaxConcurrentSseClients = 10;
    public const int MaxAuthBodyBytes = 4096;

    private const string SessionDomainPrefix = "winmon-session-v1:";
    private const int SessionNonceBytes = 16;
    private const int Sha256HexLength = 64;

    public static bool ValidateAccessToken(string? providedToken, string? activeToken)
    {
        if (string.IsNullOrEmpty(providedToken) || string.IsNullOrEmpty(activeToken))
        {
            return false;
        }

        var providedBytes = Encoding.UTF8.GetBytes(providedToken);
        var expectedBytes = Encoding.UTF8.GetBytes(activeToken);
        return CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    public static string CreateSessionCookieValue(string activeToken, string? nonceOverride = null)
    {
        if (string.IsNullOrEmpty(activeToken))
        {
            throw new ArgumentException("Active access token must not be empty.", nameof(activeToken));
        }

        var nonce = string.IsNullOrWhiteSpace(nonceOverride)
            ? Convert.ToHexString(RandomNumberGenerator.GetBytes(SessionNonceBytes)).ToLowerInvariant()
            : nonceOverride.Trim();

        var mac = ComputeSessionMac(activeToken, nonce);
        return $"{nonce}.{Convert.ToHexString(mac).ToLowerInvariant()}";
    }

    public static bool ValidateSessionCookie(string? cookieValue, string? activeToken)
    {
        if (string.IsNullOrWhiteSpace(cookieValue) || string.IsNullOrEmpty(activeToken))
        {
            return false;
        }

        var dotIndex = cookieValue.IndexOf('.');
        if (dotIndex <= 0 || dotIndex >= cookieValue.Length - 1)
        {
            return false;
        }

        if (cookieValue.IndexOf('.', dotIndex + 1) >= 0)
        {
            return false;
        }

        var nonce = cookieValue[..dotIndex];
        var macHex = cookieValue[(dotIndex + 1)..];
        if (nonce.Length == 0 || nonce.Length > 128 || macHex.Length != Sha256HexLength)
        {
            return false;
        }

        foreach (var ch in nonce)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                return false;
            }
        }

        byte[] providedMac;
        try
        {
            providedMac = Convert.FromHexString(macHex);
        }
        catch (FormatException)
        {
            return false;
        }

        if (providedMac.Length != 32)
        {
            return false;
        }

        var expectedMac = ComputeSessionMac(activeToken, nonce);
        return CryptographicOperations.FixedTimeEquals(providedMac, expectedMac);
    }

    public static string? ExtractBearerToken(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(authorizationHeader))
        {
            return null;
        }

        const string prefix = "Bearer ";
        if (!authorizationHeader.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = authorizationHeader[prefix.Length..].Trim();
        return token.Length > 0 ? token : null;
    }

    public static string? ExtractCookieValue(string? cookieHeader, string cookieName = SessionCookieName)
    {
        if (string.IsNullOrWhiteSpace(cookieHeader) || string.IsNullOrEmpty(cookieName))
        {
            return null;
        }

        var parts = cookieHeader.Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawPart in parts)
        {
            var part = rawPart.Trim();
            var eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var name = part[..eq].Trim();
            if (!string.Equals(name, cookieName, StringComparison.Ordinal))
            {
                continue;
            }

            var value = part[(eq + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1];
            }

            return value.Length > 0 ? value : null;
        }

        return null;
    }

    public static AuthCredential ExtractCredential(HttpListenerRequest request)
    {
        var bearer = ExtractBearerToken(request.Headers["Authorization"]);
        var cookie = ExtractCookieValue(request.Headers["Cookie"], SessionCookieName);
        if (string.IsNullOrEmpty(cookie))
        {
            var fallback = request.Cookies[SessionCookieName]?.Value;
            if (!string.IsNullOrEmpty(fallback))
            {
                cookie = fallback;
            }
        }

        // Never accept URL query tokens; detect only so unauthorized ?token= probes are rejected & rate-limited.
        var hasQueryToken = !string.IsNullOrEmpty(request.QueryString["token"]);
        return new AuthCredential(bearer, cookie, hasQueryToken);
    }

    public static bool IsCredentialValid(AuthCredential credential, string? activeToken)
    {
        if (string.IsNullOrEmpty(activeToken))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(credential.BearerToken) &&
            ValidateAccessToken(credential.BearerToken, activeToken))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(credential.SessionCookie) &&
            ValidateSessionCookie(credential.SessionCookie, activeToken))
        {
            return true;
        }

        return false;
    }

    public static bool IsAuthorized(string? authorizationHeader, string? cookieHeader, string? activeToken)
    {
        var credential = new AuthCredential(
            ExtractBearerToken(authorizationHeader),
            ExtractCookieValue(cookieHeader, SessionCookieName),
            HasDisallowedQueryToken: false);

        return IsCredentialValid(credential, activeToken);
    }

    public static bool IsAuthorized(HttpListenerRequest request, string? activeToken)
        => IsCredentialValid(ExtractCredential(request), activeToken);

    public static string BuildSessionSetCookieHeader(string sessionCookieValue)
        => $"{SessionCookieName}={sessionCookieValue}; HttpOnly; SameSite=Strict; Path=/";

    public static string BuildClearSessionSetCookieHeader()
        => $"{SessionCookieName}=; HttpOnly; SameSite=Strict; Path=/; Max-Age=0";

    public static void ApplySecurityHeaders(HttpListenerResponse response, bool isApiResponse)
    {
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Referrer-Policy"] = "no-referrer";

        if (isApiResponse)
        {
            response.Headers["Cache-Control"] = "no-store";
        }
        else
        {
            response.Headers["Cache-Control"] = "no-cache";
            response.Headers["Content-Security-Policy"] =
                "default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'";
        }
    }

    public static string NormalizeBindHost(string? bindAddress)
    {
        if (string.IsNullOrWhiteSpace(bindAddress))
        {
            return DefaultBindAddress;
        }

        var trimmed = bindAddress.Trim();
        return trimmed is "0.0.0.0" or "*" or "+" ? "+" : trimmed;
    }

    public static string BuildListenPrefix(string? bindAddress, int port)
    {
        var safePort = port is > 0 and <= 65535 ? port : DefaultPort;
        var host = NormalizeBindHost(bindAddress);
        return $"http://{host}:{safePort}/";
    }

    public static string NormalizeClientIp(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        return address.ToString();
    }

    public static bool TryAcquireSseSlot(ref int activeClients, int maxClients = MaxConcurrentSseClients)
    {
        while (true)
        {
            var current = Volatile.Read(ref activeClients);
            if (current >= maxClients)
            {
                return false;
            }

            if (Interlocked.CompareExchange(ref activeClients, current + 1, current) == current)
            {
                return true;
            }
        }
    }

    private static byte[] ComputeSessionMac(string activeToken, string nonce)
    {
        var key = Encoding.UTF8.GetBytes(activeToken);
        var message = Encoding.UTF8.GetBytes(SessionDomainPrefix + nonce);
        return HMACSHA256.HashData(key, message);
    }
}
