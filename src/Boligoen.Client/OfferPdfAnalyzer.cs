using System.Globalization;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace Boligoen.Client;

/// <summary>What the offer letter says about a time-limited lease ("tidsbegrænset udlejning"). Dates are yyyy-MM-dd.</summary>
public sealed record TimeLimitResult(
    bool TimeLimited,
    string? MoveIn,        // "indflytning pr."
    string? EndDate,       // "tidsbegrænset udlejning til d."
    string? LatestMoveOut, // "senest fraflytning d."
    string? Quote,         // the sentence(s) from the letter, verbatim
    string Summary)        // one short Danish sentence for the UI
{
    /// <summary>Days from move-in to the last day you can live there (latest move-out, else the end date).</summary>
    public int? Days => Parse(MoveIn) is { } a && Parse(LatestMoveOut ?? EndDate) is { } b ? b.DayNumber - a.DayNumber : null;

    private static DateOnly? Parse(string? s) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}

/// <summary>
/// Reads an offer PDF with Claude and pulls out the time-limited lease terms. Read-only: only the PDF bytes are sent,
/// never credentials. Results are cached by the PDF's hash, so the same letter is only read once.
/// </summary>
public sealed class OfferPdfAnalyzer(string apiKey)
{
    private const string Model = "claude-opus-5-5";
    private readonly AnthropicClient _client = new() { ApiKey = apiKey };
    private readonly Dictionary<string, TimeLimitResult> _cache = [];
    private readonly Lock _lock = new();

    private const string Prompt = """
        Dette er et boligtilbud fra en almen boligorganisation (boligøen.dk). Find ud af, om lejemålet er tidsbegrænset
        (fx "Tidsbegrænset udlejning til d. ...", "Dette lejemål er tidsbegrænset", "senest fraflytning d. ...").

        Udfyld felterne:
        - time_limited: true kun hvis brevet siger at netop dette lejemål er tidsbegrænset.
        - move_in: indflytningsdato (fx "indflytning pr. ..."), ellers "".
        - end_date: datoen lejemålet ophører / er tidsbegrænset til, ellers "".
        - latest_move_out: "senest fraflytning d. ...", ellers "".
        - quote: de præcise sætninger fra brevet om tidsbegrænsningen, ordret, ellers "".
        - summary: én kort dansk sætning til lejeren, fx "Tidsbegrænset til 15-03-2027, fraflytning senest 01-03-2027."
          eller "Brevet nævner ikke tidsbegrænset udlejning."
        Alle datoer som yyyy-MM-dd. Gæt ikke: står en dato ikke i brevet, brug "".
        """;

    public async Task<TimeLimitResult> AnalyzeAsync(byte[] pdf, CancellationToken ct = default)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pdf));
        lock (_lock) if (_cache.TryGetValue(hash, out var hit)) return hit;

        var response = await _client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = Model,
            MaxTokens = 4000,
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
            OutputConfig = new BetaOutputConfig
            {
                Effort = Effort.Low,
                Format = new BetaJsonOutputFormat { Schema = Schema },
            },
            Messages =
            [
                new BetaUserMessageParam
                {
                    Content = new List<BetaContentBlockParam>
                    {
                        new BetaRequestDocumentBlock { Source = new BetaBase64PdfSource { Data = Convert.ToBase64String(pdf) } },
                        new BetaTextBlockParam { Text = Prompt },
                    },
                },
            ],
        }, ct);

        if (response.StopReason == "refusal")
            throw new InvalidOperationException("Claude declined to read the offer letter.");
        var json = string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
        var r = Parse(json);
        lock (_lock) _cache[hash] = r;
        return r;
    }

    public static TimeLimitResult Parse(string json)
    {
        var o = JsonSerializer.Deserialize<Raw>(json, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
            ?? throw new InvalidOperationException("Empty answer from Claude.");
        static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        return new(o.TimeLimited, N(o.MoveIn), N(o.EndDate), N(o.LatestMoveOut), N(o.Quote), N(o.Summary) ?? "");
    }

    private sealed record Raw(bool TimeLimited, string? MoveIn, string? EndDate, string? LatestMoveOut, string? Quote, string? Summary);

    private static readonly Dictionary<string, JsonElement> Schema = new()
    {
        ["type"] = JsonSerializer.SerializeToElement("object"),
        ["properties"] = JsonSerializer.SerializeToElement(new
        {
            time_limited = new { type = "boolean" },
            move_in = new { type = "string" },
            end_date = new { type = "string" },
            latest_move_out = new { type = "string" },
            quote = new { type = "string" },
            summary = new { type = "string" },
        }),
        ["required"] = JsonSerializer.SerializeToElement(new[] { "time_limited", "move_in", "end_date", "latest_move_out", "quote", "summary" }),
        ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
    };
}
