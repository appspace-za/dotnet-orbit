using Orbit.Application.Models;

namespace Orbit.Application;

/// <summary>What the Activity Log's Actor and Action filters offer (spec §6.5, decision 155), from the entries in the window shown.</summary>
public static class ActivityLogRules
{
    /// <summary>
    /// Whoever acted - people, API keys, the system - once each, by name. One whose entries carry more than one name was renamed and
    /// goes by the latest. The log is history, so nobody is marked inactive.
    /// </summary>
    public static IReadOnlyList<ReportPerson> Actors(IEnumerable<AuditActorName> names) =>
        names.GroupBy(n => n.ActorId)
            .Select(g => new ReportPerson(g.Key, g.MaxBy(n => n.Last)!.Name, true))
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>"All", then what was done, by name. An action chosen that isn't among them stays offered, so the filter visibly stays on.</summary>
    public static IReadOnlyList<(string Value, string Text)> ActionOptions(IEnumerable<string> actions, string? chosen)
    {
        var offered = actions.ToHashSet(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(chosen)) offered.Add(chosen.Trim());
        return [("", "All"), .. offered.Order(StringComparer.OrdinalIgnoreCase).Select(a => (a, a))];
    }
}
