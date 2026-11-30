using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Orbit.Application.Models;
using Orbit.Data;
using Orbit.Data.Entities;

namespace Orbit.Application.Services;

/// <summary>
/// The Planning page's reads (spec §6.3, decisions 140, 141 and 153): the sprint being planned, the open tasks by project with their
/// placement, each task's place in the tree and a parent's branch summary (<see cref="TaskTreeReader"/>, as on the Tasks list), the
/// sprint's own tasks for each person's load, the time logged on them, and each person's capacity in the sprint. It only reads.
/// Planning a task goes through <see cref="TaskService.MoveToSprintAsync"/>, which checks <c>tasks.plan</c> and audits the move.
/// </summary>
public sealed class SprintPlanningService(
    ApplicationDbContext db,
    IActorProvider actors,
    SprintService sprints,
    TaskTreeReader trees,
    WorkingCalendarService calendar,
    IOptions<CriticalPathOptions> options)
{
    public async Task<SprintPlanning> GetAsync(SprintPlanningFilter f, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var open = await sprints.ListOpenAsync(ct);
        var target = SprintPlanningRules.DefaultTarget(open, f.SprintId);

        // The tasks the viewer may see (tasks.view, §6.5), as on the Backlog, narrowed by the page's filters.
        var scoped = SprintPlanningRules.Shown(Scoping.Tasks(db.Tasks.AsNoTracking(), actor));
        var q = scoped;
        if (f.DepartmentId is Guid departmentId) q = q.Where(t => t.DepartmentId == departmentId);
        if (f.Unassigned) q = q.Where(t => !t.Assignments.Any());
        else if (f.AssigneeId is Guid assigneeId) q = q.Where(t => t.Assignments.Any(x => x.UserId == assigneeId));
        q = TaskService.Matching(q, f.Search);

        // Not paged: only open tasks are read, and the page needs them all for its totals.
        var tasks = await WithIncludes(q).ToListAsync(ct);

        // The open ancestors that aren't listed, unscoped, as on the Tasks list: they are shown for their place (title only if unseen).
        // Then every branch below the rows, closed subtasks included, for the summaries.
        var nodes = await trees.WithAncestorsAsync(tasks.Select(t => TaskTreeNode.Of(t, true)), ct);
        var ancestorIds = nodes.Where(n => !n.Matched && !n.IsClosed).Select(n => n.Id).ToList();
        List<TaskItem> ancestors = ancestorIds.Count == 0 ? []
            : await WithIncludes(db.Tasks.AsNoTracking().Where(t => ancestorIds.Contains(t.Id))).ToListAsync(ct);
        var branches = await trees.BranchesAsync(actor, [.. tasks.Select(t => t.Id), .. ancestorIds], ct);

        // Each person's load is all their work in the sprint the viewer may see, whatever the filters (PLN-008). Unfiltered, that is
        // among the tasks just read; the assignees come with every task (auto-included).
        List<TaskItem> sprintTasks = target is not { } sprint ? []
            : f.Narrows ? await scoped.Where(t => t.SprintId == sprint.Id).ToListAsync(ct)
            : tasks.Where(t => t.SprintId == sprint.Id).ToList();

        // All the time logged on those tasks so far, by anyone, for what is left of each estimate.
        var ids = tasks.Select(t => t.Id).Union(ancestorIds).Union(sprintTasks.Select(t => t.Id)).ToList();
        var logged = await db.TimeEntries.AsNoTracking()
            .Where(e => ids.Contains(e.TaskId))
            .GroupBy(e => e.TaskId)
            .Select(g => new { TaskId = g.Key, Minutes = g.Sum(e => e.DurationMinutes) })
            .ToDictionaryAsync(x => x.TaskId, x => x.Minutes, ct);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var workingDays = target is null ? 0 : SprintPlanningRules.WorkingDays(await calendar.BuildAsync(ct), target, today);
        var workingDayMinutes = Math.Max(1, options.Value.HoursPerWorkingDay) * 60;

        return SprintPlanningRules.Build(open, target, tasks, sprintTasks, logged, today, workingDays, workingDayMinutes,
            new PlanningTree(ancestors, t => !AccessPolicy.CanViewTask(actor, t), t => branches.Summary(t, today)));
    }

    private static IQueryable<TaskItem> WithIncludes(IQueryable<TaskItem> q) => q
        .Include(t => t.Department)
        .Include(t => t.Project).ThenInclude(p => p!.Department)
        .Include(t => t.Sprint)
        .Include(t => t.ParentTask)
        .Include(t => t.Asset);
}
