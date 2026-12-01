using System.Reflection;
using Orbit.Application;
using Orbit.Application.Models;
using Orbit.Helpers;

namespace Orbit.Tests.Audit;

/// <summary>What the Activity Log's filters offer (spec §6.5, decision 155).</summary>
public class ActivityLogRulesTests
{
    private static readonly DateTime Monday = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();
    private static readonly Guid Key = Guid.NewGuid();

    /// <summary>AUD-001: the Actor filter offers whoever acted in the window - people, API keys, the system - once each, by name.</summary>
    [Fact]
    public void Actors_are_offered_by_name_whatever_the_case()
    {
        var actors = ActivityLogRules.Actors(
        [
            new(Guid.Empty, "System", Monday), new(Bob, "bob", Monday), new(Key, "Claude (Laptop)", Monday), new(Alice, "Alice", Monday)
        ]);

        Assert.Equal([(Alice, "Alice"), (Bob, "bob"), (Key, "Claude (Laptop)"), (Guid.Empty, "System")], actors.Select(a => (a.Id, a.Name)));
    }

    /// <summary>AUD-001: an actor whose entries carry more than one name (they were renamed) is one choice, under the latest.</summary>
    [Fact]
    public void A_renamed_actor_is_one_choice_under_the_latest_name()
    {
        var actors = ActivityLogRules.Actors(
        [
            new(Alice, "Alice Smith", Monday), new(Alice, "Alice Jones", Monday.AddDays(1)), new(Alice, "A. Smith", Monday.AddDays(-1))
        ]);

        Assert.Equal([(Alice, "Alice Jones")], actors.Select(a => (a.Id, a.Name)));
    }

    /// <summary>AUD-001: the log is history, so a choice reads as the Actor column does and nobody is marked inactive.</summary>
    [Fact]
    public void No_actor_is_marked_inactive() =>
        Assert.Equal([(Alice.ToString(), "Alice"), ("00000000-0000-0000-0000-000000000000", "System")],
            FilterChoice.PersonOptions(ActivityLogRules.Actors([new(Alice, "Alice", Monday), new(Guid.Empty, "System", Monday)]), null));

    /// <summary>AUD-002: the Action filter offers All, then what was done in the window, by name.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Actions_are_offered_by_name_after_All(string? chosen) =>
        Assert.Equal([("", "All"), ("Completed", "Completed"), ("Created", "Created"), ("Updated", "Updated")],
            ActivityLogRules.ActionOptions(["Updated", "Created", "Completed"], chosen));

    /// <summary>AUD-002: an action chosen that the window has none of stays offered, in its place, so the filter visibly stays on.</summary>
    [Fact]
    public void An_action_chosen_but_not_in_the_window_stays_offered() =>
        Assert.Equal([("", "All"), ("Created", "Created"), ("StatusChanged", "StatusChanged"), ("Updated", "Updated")],
            ActivityLogRules.ActionOptions(["Updated", "Created"], "StatusChanged"));

    /// <summary>AUD-002: an action chosen that the window has is offered once.</summary>
    [Theory]
    [InlineData("Updated")]
    [InlineData(" Updated ")]
    public void An_action_chosen_and_in_the_window_is_offered_once(string chosen) =>
        Assert.Equal([("", "All"), ("Created", "Created"), ("Updated", "Updated")], ActivityLogRules.ActionOptions(["Updated", "Created"], chosen));

    /// <summary>AUD-003: the Entity filter offers every kind of entity that is audited, once, so a new kind can't be left out.</summary>
    [Fact]
    public void Every_audited_entity_is_offered_once()
    {
        var kinds = typeof(AuditEntity).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!);

        Assert.Equal(kinds.Order(StringComparer.Ordinal), AuditEntity.All.Order(StringComparer.Ordinal));
    }
}
