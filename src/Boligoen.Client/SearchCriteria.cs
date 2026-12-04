namespace Boligoen.Client;

/// <summary>The fields of the search form on /soeg-bolig/. Defaults = everything.</summary>
public sealed record SearchCriteria
{
    /// <summary>Region codes (from /umbraco/api/search/GetRegionsAndCoordinatesWithoutChilds). Default = all of Fyn.</summary>
    public string Areas { get; init; } = "10,15,20,30,40,50,60,70,80";
    public int RoomsMin { get; init; } = 1;
    public int RoomsMax { get; init; } = 6;
    public int SizeMin { get; init; } = 10;
    public int SizeMax { get; init; } = 150;
    public int NetRentMax { get; init; } = 15000;
    /// <summary>Server-side "kun ledige" filter. Off by default; we filter client-side so all variants are seen.</summary>
    public bool OnlyAvailable { get; init; }
    public bool OnlyAvailableTimeLimited { get; init; }
    public bool Pets { get; init; }
    public string FreeText { get; init; } = "";

    internal MultipartFormDataContent ToForm(string ufprt)
    {
        static string B(bool b) => b ? "true" : "false";
        return new MultipartFormDataContent
        {
            { new StringContent("False"), "SelectOnMap" },
            { new StringContent(Areas), "Areas" },
            { new StringContent(RoomsMin.ToString()), "Rooms.PresetLow" },
            { new StringContent(RoomsMax.ToString()), "Rooms.PresetHigh" },
            { new StringContent(SizeMin.ToString()), "Size.PresetLow" },
            { new StringContent(SizeMax.ToString()), "Size.PresetHigh" },
            { new StringContent(NetRentMax.ToString()), "NetRent.PresetHigh" },
            { new StringContent(B(Pets)), "Pets" },
            { new StringContent(B(OnlyAvailable)), "Available" },
            { new StringContent("false"), "HasAdvantages" },
            { new StringContent(B(OnlyAvailableTimeLimited)), "AvailableTimeLimited" },
            { new StringContent(FreeText), "FreeText" },
            { new StringContent(ufprt), "ufprt" },
        };
    }
}
