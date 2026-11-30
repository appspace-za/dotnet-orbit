using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Orbit.Application.Models;
using Orbit.Data;
using Orbit.Data.Entities;

namespace Orbit.Application.Services;

/// <summary>
/// The reads behind a task tree (spec §6.15, decisions 145 and 153), shared by the Tasks list (<see cref="TaskService.ListTreeAsync"/>)
/// and the Planning page (<see cref="SprintPlanningService"/>), so both show the same ancestors and summarise the same subtasks. No
/// access check beyond the viewer's scope in <see cref="BranchesAsync"/>: an ancestor is read for its place in the tree, and the caller
/// decides what of it is shown.
/// </summary>
public sealed class TaskTreeReader(ApplicationDbContext db)
{
    /// <summary>A task as the tree sees it, read in SQL.</summary>
    public static Expression<Func<TaskItem, TaskTreeNode>> Node(bool matched) => t =>
        new TaskTreeNode(t.Id, t.ParentTaskId, matched, t.Status == TaskItemStatus.Done || t.Status == TaskItemStatus.Cancelled,
            t.DueDate, t.Priority, t.CreatedAt, t.Number);

    /// <summary>
    /// The matches and every ancestor of theirs that isn't one, unmatched, level by level: unscoped, since an ancestor is shown for its
    /// place (title only if unseen).
    /// </summary>
    public async Task<IReadOnlyList<TaskTreeNode>> WithAncestorsAsync(IEnumerable<TaskTreeNode> matches, CancellationToken ct = default)
    {
        var nodes = matches.ToList();
        var asked = nodes.Select(n => n.Id).ToHashSet();
        for (var round = 0; round < TaskTreeRules.MaxDepth; round++)
        {
            var missing = nodes.Where(n => n.ParentId is Guid p && !asked.Contains(p)).Select(n => n.ParentId!.Value).Distinct().ToList();
            if (missing.Count == 0) break;
            asked.UnionWith(missing);
            nodes.AddRange(await db.Tasks.AsNoTracking().Where(t => missing.Contains(t.Id)).Select(Node(false)).ToListAsync(ct));
        }
        return nodes;
    }

    /// <summary>
    /// The branches below the rows. Every task below them is walked unscoped, so that a subtask under one the viewer can't see still
    /// counts; then the ones the viewer may see are read, open or closed, which are what a summary counts.
    /// </summary>
    public async Task<TaskBranches> BranchesAsync(Actor actor, IReadOnlyCollection<Guid> rowIds, CancellationToken ct = default)
    {
        var pairs = new List<(Guid Id, Guid? ParentId)>();
        var walked = rowIds.ToHashSet();
        var frontier = walked.ToList();
        for (var round = 0; round < TaskTreeRules.MaxDepth && frontier.Count > 0; round++)
        {
            var parents = frontier;
            var level = await db.Tasks.AsNoTracking().Where(t => t.ParentTaskId != null && parents.Contains(t.ParentTaskId.Value))
                .Select(t => new { t.Id, t.ParentTaskId }).ToListAsync(ct);
            frontier = [];
            foreach (var x in level)
            {
                pairs.Add((x.Id, x.ParentTaskId));
                if (walked.Add(x.Id)) frontier.Add(x.Id);
            }
        }
        var below = pairs.Select(p => p.Id).Distinct().ToList();
        var countable = await Scoping.Tasks(db.Tasks.AsNoTracking().Include(t => t.Sprint), actor)
            .Where(t => below.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        return new TaskBranches(pairs.ToLookup(p => p.ParentId, p => p.Id), countable);
    }
}
