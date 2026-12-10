using System.Threading.RateLimiting;
using Boligoen.Client;
using Boligoen.Web;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<BoligoenOptions>(builder.Configuration.GetSection("Boligoen"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<UserSessions>();
builder.Services.AddSingleton<PublicSearch>();
builder.Services.AddSingleton<Geocoder>();
// Reading offer letters with Claude is optional: without Anthropic:ApiKey (env Anthropic__ApiKey) the button is hidden.
if (builder.Configuration["Anthropic:ApiKey"] is { Length: > 0 } anthropicKey)
    builder.Services.AddSingleton(new OfferPdfAnalyzer(anthropicKey));
builder.Services.AddHttpClient(Geocoder.ClientName, c =>
{
    c.BaseAddress = new Uri("https://nominatim.openstreetmap.org/");
    c.DefaultRequestHeaders.UserAgent.ParseAdd("boligoen-pwa/1.0 (+https://github.com/aarhusit/boligoen)");
    c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("da");
});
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
    return Results.Redirect("/");
}).DisableAntiforgery();

app.MapGet("/api/me", (HttpContext http, UserSessions sessions, IServiceProvider sp) =>
    sessions.Find(http.Request.Cookies[UserSessions.CookieName]) is { } s
        ? Results.Ok(new { s.Member.Name, ReadsLetters = sp.GetService<OfferPdfAnalyzer>() is not null })
        : Results.Unauthorized());

// Public listings for everyone; queue numbers, waiting list and offers only for a logged-in session.
app.MapGet("/api/listings", async (HttpContext http, UserSessions sessions, PublicSearch search, Geocoder geocoder, bool? refresh, CancellationToken ct) =>
{
    var force = refresh == true;
    http.Response.Headers.CacheControl = "no-store";
    try
    {
        var id = http.Request.Cookies[UserSessions.CookieName];
        var personalTask = sessions.Find(id) is { } session ? session.GetAsync(force, ct) : null;
        var (departments, updated) = await search.GetAsync(force, ct);

        PersonalData? personal = null;
        try
        {
            if (personalTask is not null) personal = await personalTask;
        }
        catch (SessionExpiredException)
        {
            sessions.Remove(id);
            http.Response.Cookies.Delete(UserSessions.CookieName, new CookieOptions { Path = "/" });
            http.Response.Headers["X-Session"] = "expired";
        }
        var snapshot = Listings.Build(departments, updated, personal?.Waitlist, personal?.Offers);
        // Offers sit on their own street address; listings keep the department's point.
        return Results.Ok(snapshot.Offers.Count == 0 ? snapshot : snapshot with { Offers = await geocoder.PlaceAsync(snapshot.Offers, ct) });
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
    {
        app.Logger.LogError(ex, "Fetching listings failed");
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
    }
});

// Reads the member's own offer letter with Claude and reports what it says about a time-limited lease.
// The PDF is fetched with their boligoen.dk session; only the PDF (no login data) is sent to Claude.
app.MapPost("/api/offers/{key}/timelimit", async (string key, HttpContext http, UserSessions sessions, IServiceProvider sp, CancellationToken ct) =>
{
    if (!SameOrigin(http.Request)) return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (sp.GetService<OfferPdfAnalyzer>() is not { } analyzer) return Results.Problem("Claude er ikke sat op (Anthropic:ApiKey).", statusCode: StatusCodes.Status503ServiceUnavailable);
    if (sessions.Find(http.Request.Cookies[UserSessions.CookieName]) is not { } session) return Results.Unauthorized();
    if (!System.Text.RegularExpressions.Regex.IsMatch(key, @"^\d+_\d+_\d+$")) return Results.NotFound();
    try
    {
        var pdf = await session.GetOfferPdfAsync(key, ct);
        if (pdf is null) return Results.Problem("Tilbudsbrevet (PDF) kunne ikke hentes fra boligøen.dk.", statusCode: StatusCodes.Status404NotFound);
        return Results.Ok(await analyzer.AnalyzeAsync(pdf, ct));
    }
    catch (SessionExpiredException)
    {
        return Results.Unauthorized();
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException or Anthropic.Exceptions.AnthropicException)
    {
        app.Logger.LogError(ex, "Reading offer letter failed");
        return Results.Problem("Tilbudsbrevet kunne ikke læses lige nu. Prøv igen om lidt.", statusCode: StatusCodes.Status502BadGateway);
    }
});

app.MapGet("/health", () => Results.Ok("ok"));

app.Run();

// Login CSRF guard: a browser always sends Origin on a cross-site POST, so reject one that names another host.
static bool SameOrigin(HttpRequest r) =>
    !r.Headers.Origin.Any() || Uri.TryCreate(r.Headers.Origin.ToString(), UriKind.Absolute, out var o) && o.Authority == r.Host.Value;
