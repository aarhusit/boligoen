using System.Security.Cryptography;
using Boligoen.Client;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Boligoen.Web;

public sealed class BoligoenOptions
{
    /// <summary>How old a user's cached search may get before the next request triggers a refresh.</summary>
    public int RefreshMinutes { get; set; } = 15;
    /// <summary>A session that has not been used for this long is dropped, and the user logs in again.</summary>
    public int IdleMinutes { get; set; } = 120;
    /// <summary>Upper bound on concurrent sessions held in memory.</summary>
    public int MaxSessions { get; set; } = 200;
}

/// <summary>The boligoen.dk session lost its login (expired or logged out on the site).</summary>
public sealed class SessionExpiredException() : Exception("The boligoen.dk session has expired.");

/// <summary>
/// One logged-in visitor. Holds only the boligoen.dk cookies (inside the client) and that user's own snapshot.
/// The password is used once for the login and never stored.
/// </summary>
public sealed class UserSession(BoligoenClient client, Member member, TimeProvider time, BoligoenOptions options, ILogger log) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ListingSnapshot? _snapshot;

    public Member Member { get; } = member;

    public async Task<ListingSnapshot> GetAsync(bool force, CancellationToken ct)
    {
        if (IsFresh(_snapshot, force)) return _snapshot!;

        await _gate.WaitAsync(ct);
        try
        {
            if (IsFresh(_snapshot, force)) return _snapshot!;
            if (await client.GetMemberAsync(ct) is null) throw new SessionExpiredException();

            var departments = await client.SearchAsync(ct: ct);
            IReadOnlyList<WaitlistDepartment> waitlist = [];
            try
            {
                waitlist = await client.GetWaitlistAsync(ct);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
            {
                log.LogWarning(ex, "Waiting list could not be fetched; showing listings without queue numbers");
            }
            IReadOnlyList<Offer> offers = [];
            try
            {
                offers = await client.GetOffersAsync(ct);
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
            {
                log.LogWarning(ex, "Offers could not be fetched");
            }
            _snapshot = Listings.Build(departments, time.GetUtcNow(), waitlist, offers);
            log.LogInformation("Refreshed: {Departments} departments, {Listings} free tenancies", departments.Count, _snapshot.Listings.Count);
            return _snapshot;
        }
        finally
        {
            _gate.Release();
        }
    }

    // A forced refresh still waits a minute, so the button can't hammer the site.
    private bool IsFresh(ListingSnapshot? s, bool force) =>
        s is not null && time.GetUtcNow() - s.Updated < (force ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(options.RefreshMinutes));

    public void Dispose()
    {
        client.Dispose();
        _gate.Dispose();
    }
}

/// <summary>In-memory sessions keyed by a random cookie value. Nothing is written to disk; a restart logs everyone out.</summary>
public sealed class UserSessions(IOptions<BoligoenOptions> options, TimeProvider time, ILogger<UserSessions> log) : IDisposable
{
    public const string CookieName = "bo_session";

    private readonly MemoryCache _sessions = new(new MemoryCacheOptions { SizeLimit = options.Value.MaxSessions });

    /// <summary>Logs in on boligoen.dk. Returns the new session id, or null when the site rejects the credentials.</summary>
    public async Task<string?> LoginAsync(string username, string password, CancellationToken ct)
    {
        var client = new BoligoenClient();
        try
        {
            await client.LoginAsync(username, password, ct);
            var member = await client.GetMemberAsync(ct) ?? throw new InvalidOperationException("No member after login.");
            var id = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var session = new UserSession(client, member, time, options.Value, log);
            _sessions.Set(id, session, new MemoryCacheEntryOptions
            {
                Size = 1,
                SlidingExpiration = TimeSpan.FromMinutes(options.Value.IdleMinutes),
                PostEvictionCallbacks = { new PostEvictionCallbackRegistration { EvictionCallback = (_, v, _, _) => (v as IDisposable)?.Dispose() } },
            });
            return id;
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Login failed", StringComparison.Ordinal))
        {
            client.Dispose();
            return null;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public UserSession? Find(string? id) => id is not null && _sessions.TryGetValue(id, out UserSession? s) ? s : null;

    public void Remove(string? id)
    {
        if (id is not null) _sessions.Remove(id);
    }

    public void Dispose() => _sessions.Dispose();
}
