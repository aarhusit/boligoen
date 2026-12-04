namespace Boligoen.Client;

public static class Availability
{
    /// <summary>
    /// Picks the groups the site marks as free: "Vis ledige lejemål", "Vis tidsbegrænsede lejemål",
    /// and departments flagged with short waiting time.
    /// Mirrors the site's own jsrender templates (HasAvaliable / HasAvaliableTimeLimited / IsAvailable).
    /// </summary>
    public static IReadOnlyList<AvailableGroup> FindAvailable(IEnumerable<Department> departments, bool includeShortWaittime = true) =>
        [.. departments.SelectMany(dep => (dep.TenancyRenderGroups ?? []).Select(g => ToGroup(dep, g, includeShortWaittime)))
            .OfType<AvailableGroup>()];

    private static AvailableGroup? ToGroup(Department dep, TenancyRenderGroup g, bool includeShortWaittime)
    {
        var kinds = new HashSet<AvailabilityKind>();
        if (g.HasAvaliable) kinds.Add(AvailabilityKind.Available);
        if (g.HasAvaliableTimeLimited) kinds.Add(AvailabilityKind.TimeLimited);
        if (includeShortWaittime && dep.ShortWaittime) kinds.Add(AvailabilityKind.ShortWaittime);
        if (kinds.Count == 0) return null;

        // Same rule as the site's ~IsAvailable helper.
        var free = g.Tenancies.Where(IsAvailable).ToList();
        return new($"{g.ApartmentType}_{dep.CompanyNo}_{dep.DepartmentNo}", dep, g.ApartmentTypeText, kinds, free);
    }

    public static bool IsAvailable(Tenancy t) => t.Available || !string.IsNullOrEmpty(t.LimitedTimeEndDateAsString);
}
