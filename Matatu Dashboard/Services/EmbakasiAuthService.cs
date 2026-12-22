using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Matatu_Dashboard.Services;

/// <summary>An authenticated BC user held in server memory. The cookie carries only the random token.</summary>
public sealed class EmbakasiUserSession
{
    public string Token { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string UserName { get; init; } = string.Empty;
    public string? Domain { get; init; }
    public string Password { get; init; } = string.Empty;
    public DateTime ExpiresUtc { get; set; }
}

/// <summary>The BC codeunit raised an error (SOAP fault) - the message is shown to the user.</summary>
public sealed class EmbakasiBcException : Exception
{
    public EmbakasiBcException(string message) : base(message) { }
}

/// <summary>
/// Sign-in for the payments pages: the BC (Windows) credentials the user types are validated
/// against the EmbaShuttle OData endpoint and then reused for every BC call made on their behalf.
/// Sessions live in server memory only (an app-pool recycle signs everyone out).
/// </summary>
public sealed class EmbakasiAuthService
{
    private const string CookieName = "embakasi_bc";
    private static readonly ConcurrentDictionary<string, EmbakasiUserSession> Sessions = new(StringComparer.Ordinal);
    private readonly EmbakasiOptions _options;
    private readonly ILogger<EmbakasiAuthService> _logger;

    public EmbakasiAuthService(IOptions<EmbakasiOptions> options, ILogger<EmbakasiAuthService> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public EmbakasiUserSession? GetSession(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var token) || string.IsNullOrEmpty(token))
        {
            return null;
        }

        if (!Sessions.TryGetValue(token, out var session))
        {
            return null;
        }

        if (session.ExpiresUtc < DateTime.UtcNow)
        {
            Sessions.TryRemove(token, out _);
            return null;
        }

        session.ExpiresUtc = DateTime.UtcNow.AddHours(8);
        return session;
    }

    public async Task<EmbakasiUserSession?> SignInAsync(HttpContext context, string username, string password, CancellationToken cancellationToken)
    {
        var (domain, user) = SplitUser(username);
        if (user.Length == 0 || password.Length == 0)
        {
            return null;
        }

        if (!await ValidateAsync(user, domain, password, cancellationToken))
        {
            return null;
        }

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var session = new EmbakasiUserSession
        {
            Token = token,
            DisplayName = string.IsNullOrWhiteSpace(domain) ? user : $"{domain}\\{user}",
            UserName = user,
            Domain = domain,
            Password = password,
            ExpiresUtc = DateTime.UtcNow.AddHours(8)
        };

        Sessions[token] = session;

        context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = context.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            IsEssential = true,
            Expires = DateTimeOffset.UtcNow.AddHours(8)
        });

        return session;
    }

    public void SignOut(HttpContext context)
    {
        if (context.Request.Cookies.TryGetValue(CookieName, out var token) && !string.IsNullOrEmpty(token))
        {
            Sessions.TryRemove(token, out _);
        }

        context.Response.Cookies.Delete(CookieName);
    }

    private static (string? Domain, string User) SplitUser(string username)
    {
        var value = (username ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return (null, string.Empty);
        }

        var slash = value.IndexOf('\\');
        if (slash > 0 && slash < value.Length - 1)
        {
            return (value[..slash].Trim(), value[(slash + 1)..].Trim());
        }

        return (null, value);
    }

    /// <summary>Validate the credentials with a real OData request to BC (401 = wrong password).</summary>
    private async Task<bool> ValidateAsync(string user, string? domain, string password, CancellationToken cancellationToken)
    {
        try
        {
            using var handler = EmbakasiHttp.CreateHandler(user, password, domain);
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            var url = _options.BaseUrl.TrimEnd('/') + "/Transtypes?$top=1";
            using var response = await client.GetAsync(url, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return true;
            }

            _logger.LogInformation("BC sign-in for {User} rejected with {Status}", user, (int)response.StatusCode);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "BC sign-in for {User} failed", user);
            return false;
        }
    }
}

/// <summary>HTTP plumbing shared by the portal services: NTLM credentials + IPv4-first connect (NAT64-safe).</summary>
internal static class EmbakasiHttp
{
    public static SocketsHttpHandler CreateHandler(string? username, string? password, string? domain)
    {
        var credential = string.IsNullOrWhiteSpace(domain)
            ? new NetworkCredential(username, password)
            : new NetworkCredential(username, password, domain);

        return new SocketsHttpHandler
        {
            PreAuthenticate = true,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            Credentials = credential,
            ConnectCallback = async (context, cancellationToken) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
                var ordered = addresses
                    .OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                    .ToList();

                Exception? lastError = null;
                foreach (var address in ordered)
                {
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        socket.Dispose();
                        if (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                    }
                }

                throw lastError ?? new IOException($"Could not connect to {context.DnsEndPoint}.");
            }
        };
    }
}
