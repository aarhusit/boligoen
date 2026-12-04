namespace Boligoen.Client;

/// <summary>
/// Housing companies (boligselskaber) behind boligoen.dk's company numbers. The site has no API for this;
/// the list mirrors its own SetCompanyName helper in /BoligExtra/Scripts/jsrender.extensions.js.
/// A tenancy id is {CompanyNo}_{DepartmentNo}_{TenancyNo}, e.g. 167_311_252 = Civica, afdeling 311, lejemål 252.
/// </summary>
public static class Companies
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [13] = "BOSERA",
        [21] = "Bikuben",
        [40] = "Kaj Munk Kollegiet",
        [42] = "Landø Kollegiet",
        [43] = "H. C. Ørsteds Kollegiet",
        [45] = "Langelinie Kollegiet",
        [167] = "Civica",
        [168] = "Dalum Bygge- og Boligforening",
        [173] = "Fyns Almennyttige Boligselskab",
        [175] = "Smede- og Maskinarbejdernes A/B",
        [190] = "Arbejdernes Boligforening Odense",
        [232] = "Socialt Boligbyggeri i Odense",
        [448] = "Odense Boligselskab",
        [510] = "Postbudenes Alderdomshjem",
        [806] = "Paarup Boligforening",
        [972] = "Kollegieboligselskabet",
    };

    public static string Name(int companyNo) => Names.TryGetValue(companyNo, out var n) ? n : $"Boligselskab {companyNo}";
}
