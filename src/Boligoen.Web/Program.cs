using System.Threading.RateLimiting;
using Boligoen.Web;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<BoligoenOptions>(builder.Configuration.GetSection("Boligoen"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<UserSessions>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.WriteIndented = false);

// Coolify's proxy terminates TLS; trust its X-Forwarded-* so cookies get Secure and rate limits see the real client IP.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// Each login attempt hits boligoen.dk, so cap attempts per client IP.
builder.Services.AddRateLimiter(o =>
{
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "?",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(5) }));
    o.OnRejected = (ctx, _) =>
    {
        ctx.HttpContext.Response.Redirect("/login.html?fejl=mange");
        return ValueTask.CompletedTask;
    };
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseRateLimiter();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // Revalidate every app file (cheap 304s via ETag), so a new deploy is never hidden behind a stale cache.
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
});

// A plain form POST (not fetch) so password managers recognise the login and offer to save/fill it.
app.MapPost("/login", async (HttpContext http, UserSessions sessions, CancellationToken ct) =>
{
    if (!SameOrigin(http.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    var form = await http.Request.ReadFormAsync(ct);
    var username = form["username"].ToString().Trim();
    var password = form["password"].ToString();
    if (username.Length == 0 || password.Length == 0) return Results.Redirect("/login.html?fejl=tom");

    string? id;
    try
    {
        id = await sessions.LoginAsync(username, password, ct);
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
    {
        app.Logger.LogError(ex, "Login on boligoen.dk failed");
        return Results.Redirect("/login.html?fejl=net");
    }
    if (id is null) return Results.Redirect("/login.html?fejl=login");

    // No Expires/Max-Age: a session cookie that dies with the browser session.
    http.Response.Cookies.Append(UserSessions.CookieName, id, new CookieOptions
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/",
    });
    return Results.Redirect("/");
}).RequireRateLimiting("login").DisableAntiforgery();

app.MapPost("/logout", (HttpContext http, UserSessions sessions) =>
{
    if (!SameOrigin(http.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    sessions.Remove(http.Request.Cookies[UserSessions.CookieName]);
    http.Response.Cookies.Delete(UserSessions.CookieName, new CookieOptions { Path = "/" });
    return Results.Redirect("/login.html?ud=1");
}).DisableAntiforgery();

app.MapGet("/api/me", (HttpContext http, UserSessions sessions) =>
    sessions.Find(http.Request.Cookies[UserSessions.CookieName]) is { } s
        ? Results.Ok(new { s.Member.Name })
        : Results.Unauthorized());

app.MapGet("/api/listings", async (HttpContext http, UserSessions sessions, bool? refresh, CancellationToken ct) =>
{
    var id = http.Request.Cookies[UserSessions.CookieName];
    if (sessions.Find(id) is not { } session) return Results.Unauthorized();
    http.Response.Headers.CacheControl = "no-store";
    try
    {
        return Results.Ok(await session.GetAsync(refresh == true, ct));
    }
    catch (SessionExpiredException)
    {
        sessions.Remove(id);
        return Results.Unauthorized();
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
    {
        app.Logger.LogError(ex, "Fetching listings failed");
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
    }
});

app.MapGet("/health", () => Results.Ok("ok"));

app.Run();

// Login CSRF guard: a browser always sends Origin on a cross-site POST, so reject one that names another host.
static bool SameOrigin(HttpRequest r) =>
    !r.Headers.Origin.Any() || Uri.TryCreate(r.Headers.Origin.ToString(), UriKind.Absolute, out var o) && o.Authority == r.Host.Value;
