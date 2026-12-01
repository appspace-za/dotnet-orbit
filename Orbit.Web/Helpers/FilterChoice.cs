using Orbit.Application.Models;

namespace Orbit.Helpers;

/// <summary>
/// A list filter's select that offers "None" beside its items (spec §6.2): the Project, Assignee and Requestee filters of the
/// Tasks list and the Backlog. The select posts <see cref="None"/> or an id under the filter's usual address key, and the page
/// maps the value onto the typed filter, so there is one way to say it.
/// </summary>
public static class FilterChoice
{
    public const string None = "none";

    public static bool IsNone(string? value) => string.Equals(value?.Trim(), None, StringComparison.OrdinalIgnoreCase);

    /// <summary>The chosen id, or null for "All", "None" or a value that isn't one.</summary>
    public static Guid? Id(string? value) => Guid.TryParse(value?.Trim(), out var id) ? id : null;

    /// <summary>
    /// A person filter's options (the Projects list's Owner, the Activity Log's Actor, the reports' people), in the order given. One chosen but not offered
    /// (from a pasted link) stays selected, as "Unknown". <paramref name="me"/> is the viewer, where the filter offers them as "Me"
    /// among its special entries: they are left out, and never "Unknown".
    /// </summary>
    public static List<(string Value, string Text)> PersonOptions(IReadOnlyList<ReportPerson> people, Guid? selected, Guid? me = null)
    {
        var items = people.Where(x => x.Id != me).Select(x => (x.Id.ToString(), x.IsActive ? x.Name : $"{x.Name} (inactive)")).ToList();
        if (selected is Guid s && s != me && people.All(x => x.Id != s)) items.Add((s.ToString(), PersonName(people, s)));
        return items;
    }

    public static string PersonName(IReadOnlyList<ReportPerson> people, Guid id) => people.FirstOrDefault(x => x.Id == id)?.Name ?? "Unknown";
}
