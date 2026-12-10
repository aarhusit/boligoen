namespace Boligoen.Client;

/// <summary>An "afdeling" as returned by /BoligExtra/aspx/DoSearch.</summary>
public sealed record Department(
    int CompanyNo,
    int DepartmentNo,
    string Key,
    string Name,
    string? Address,
    string? ZipCity,
    string? WebAddress,
    bool ShortWaittime,
    bool FlexibleRenting,
    bool FocusDepartment,
    MapPoint? MapData,
    IReadOnlyList<DepartmentText>? DepartmentTexts,
    IReadOnlyList<DepartmentImage>? DepartmentImages,
    IReadOnlyList<TenancyRenderGroup>? TenancyRenderGroups);

/// <summary>Site-relative image path, e.g. /Media/BoligExtra/DepartmentImages/167/311/1/x.JPG.</summary>
public sealed record DepartmentImage(string? Link, int? FileIndex);

/// <summary>Department location. The site stores latitude in X and longitude in Y.</summary>
public sealed record MapPoint(double X, double Y)
{
    public double Lat => X;
    public double Lng => Y;
}

public sealed record DepartmentText(string? Headline, string? Text);

/// <summary>One apartment-type block in a department (the row that carries the "Vis ledige lejemål" button).</summary>
public sealed record TenancyRenderGroup(
    int ApartmentType,
    string ApartmentTypeText,
    bool HasAvaliable,            // sic: the site spells it this way -> "Vis ledige lejemål"
    bool HasAvaliableTimeLimited, // -> "Vis tidsbegrænsede lejemål"
    IReadOnlyList<Tenancy> Tenancies);

public sealed record Tenancy(
    int CompanyNo,
    int DepartmentNo,
    int TenancyNo,
    string Key,
    int Rooms,
    int TenancyType,
    int ApartmentType,
    string? ApartmentTypeText,
    string? Address,
    string? ZipCity,
    int BbrSqm,
    decimal Deposit,
    decimal RentGross,
    decimal RentNet,
    bool Available,
    bool Elevator,
    bool IsOnWaitingList,
    bool NoSignUp,
    string? RelocationDateAsString,
    string? LimitedTimeEndDateAsString,
    string? TenancyText,
    IReadOnlyList<FloorPlan>? FloorPlans);

/// <summary>Site-relative floor plan (PDF or image), e.g. /Media/BoligExtra/Floorplans/167/11/1418/01-011-1111.pdf.</summary>
public sealed record FloorPlan(string? Link);

public enum AvailabilityKind
{
    /// <summary>Group has the "Vis ledige lejemål" button.</summary>
    Available,
    /// <summary>Group has the "Vis tidsbegrænsede lejemål" button.</summary>
    TimeLimited,
    /// <summary>Department is flagged "kort ventetid".</summary>
    ShortWaittime,
}

/// <summary>A flattened, display-friendly hit: one department/apartment-type with its free tenancies.</summary>
public sealed record AvailableGroup(
    string ButtonKey, // {ApartmentType}_{CompanyNo}_{DepartmentNo}, same as freeBtn_<key> on the site
    Department Department,
    string ApartmentTypeText,
    IReadOnlySet<AvailabilityKind> Kinds,
    IReadOnlyList<Tenancy> Tenancies);

/// <summary>A department on the member's waiting list (/umbraco/surface/wish/GetMemberWaitlistGrouped).</summary>
public sealed record WaitlistDepartment(
    int CompanyNo,
    int DepartmentNo,
    string? DepartmentName,
    IReadOnlyList<WaitlistRenderGroup>? WaitlistRenderGroups);

public sealed record WaitlistRenderGroup(string? ApartmentTypeText, IReadOnlyList<WaitlistEntry>? DepartmentWaitList);

/// <summary>One tenancy type the member is signed up for. PrioNo is the member's number in the queue (0 = no number).</summary>
public sealed record WaitlistEntry(
    int CompanyNo,
    int DepartmentNo,
    int TenancyNo,
    string Key,
    int Rooms,
    double Sqm,
    int LMType,
    string? LejlTypeNavn,
    decimal RentGross,
    int PrioNo,
    string? DepartmentName,
    string? Address,
    string? ZipCity);

/// <summary>A housing offer to the member (/umbraco/api/offers/getofferlist).</summary>
public sealed record Offer(
    int CompanyNo,
    int DepartmentNo,
    int TenancyNo,
    DateTime? DateAvailable,
    DateTime? OfferDate,
    DateTime? AnswerDate,
    string? DepartmentName,
    string? CompanyName,
    string? Address,
    string? Location,
    string? TenancyFloorPlan,
    int OfferState,
    OfferTenancy? Tenancy,
    string? Answer = null, // "Nej" once the member has declined; empty while unanswered
    string? OfferPdfLink = null,
    System.Text.Json.JsonElement? Priority = null); // "Din plads på ventelisten"; read loosely so an odd value never hides the offers

public sealed record OfferTenancy(int Rooms, int BbrSqm, decimal Deposit, decimal RentNet, string? ZipCity, IReadOnlyList<RentLine>? Rents);

/// <summary>Rent breakdown. Fields 1-10 are the monthly lines (rent, heating, water, ...); 11-20 repeat them for another period.</summary>
public sealed record RentLine(string? Text, int Field, decimal Value);
