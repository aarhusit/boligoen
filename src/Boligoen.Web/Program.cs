using Boligoen.Web;

var builder = WebApplication.CreateBuilder(args);

// Boligoen__Username / Boligoen__Password (env) or user-secrets in development.
builder.Services.Configure<BoligoenOptions>(builder.Configuration.GetSection("Boligoen"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ListingCache>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.WriteIndented = false);

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        // The service worker and manifest must not be cached by the browser, or updates never arrive.
        if (ctx.File.Name is "sw.js" or "manifest.webmanifest" or "index.html")
            ctx.Context.Response.Headers.CacheControl = "no-cache";
    },
});

app.MapGet("/api/listings", async (ListingCache cache, bool? refresh, CancellationToken ct) =>
{
    try
    {
        return Results.Ok(await cache.GetAsync(refresh == true, ct));
    }
    catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
    {
        app.Logger.LogError(ex, "Fetching listings failed");
        return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
    }
});

app.MapGet("/health", () => Results.Ok("ok"));

app.Run();
