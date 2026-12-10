using System.Globalization;
using System.Text.Json;
using Boligoen.Client;
using Microsoft.Extensions.Configuration;

// Credentials: dotnet user-secrets set Boligoen:Username ... / Boligoen:Password ...
// or env vars Boligoen__Username / Boligoen__Password.
var config = new ConfigurationBuilder()
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables()
    .Build();

// boligoen analyze-pdf <tilbud.pdf>: what the offer letter says about time-limited leases (needs Anthropic:ApiKey).
if (args is ["analyze-pdf", var pdfPath, ..])
{
    if (config["Anthropic:ApiKey"] is not { Length: > 0 } key) { Console.Error.WriteLine("Mangler Anthropic:ApiKey (env Anthropic__ApiKey)."); return 1; }
    var result = await new OfferPdfAnalyzer(key).AnalyzeAsync(await File.ReadAllBytesAsync(pdfPath));
    Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    return 0;
}

var username = config["Boligoen:Username"];
var password = config["Boligoen:Password"];
if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
{
    Console.Error.WriteLine("Mangler Boligoen:Username / Boligoen:Password (user-secrets eller env Boligoen__Username / Boligoen__Password).");
    return 1;
}

var asJson = args.Contains("--json");
var includeShort = !args.Contains("--no-short-waittime");

using var client = new BoligoenClient();
await client.LoginAsync(username, password);
var departments = await client.SearchAsync();
var groups = Availability.FindAvailable(departments, includeShort);

if (asJson)
{
    Console.WriteLine(JsonSerializer.Serialize(groups, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
    return 0;
}

var da = CultureInfo.GetCultureInfo("da-DK");
Console.WriteLine($"{departments.Count} afdelinger søgt, {groups.Count} med ledig-markering, {groups.Sum(g => g.Tenancies.Count)} lejemål\n");
foreach (var g in groups.OrderBy(g => g.Department.ZipCity).ThenBy(g => g.Department.Name))
{
    var kinds = string.Join(", ", g.Kinds.Select(k => k switch
    {
        AvailabilityKind.Available => "ledige",
        AvailabilityKind.TimeLimited => "tidsbegrænsede",
        AvailabilityKind.ShortWaittime => "kort ventetid",
        _ => k.ToString(),
    }));
    Console.WriteLine($"{g.Department.Name} ({g.Department.ZipCity?.Trim()}) – {g.ApartmentTypeText} [{kinds}]  freeBtn_{g.ButtonKey}");
    foreach (var t in g.Tenancies.OrderBy(t => t.RentGross))
    {
        var limited = string.IsNullOrEmpty(t.LimitedTimeEndDateAsString) ? "" : $", tidsbegr. til {t.LimitedTimeEndDateAsString}";
        Console.WriteLine(string.Create(da,
            $"    {t.Address?.Trim()}: {t.Rooms} vær., {t.BbrSqm} m², {t.RentGross:N0} kr./md (netto {t.RentNet:N0}), indflytning {t.RelocationDateAsString}{limited}"));
    }
}
return 0;
