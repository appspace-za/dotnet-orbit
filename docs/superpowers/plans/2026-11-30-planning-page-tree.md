# Planning Page Tree Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show subtasks under their parent on the sprint Planning page as the Tasks page does, with the same branch summary, and let a branch be ticked in one click.

**Architecture:** The two lookups inside `TaskService.ListTreeAsync` (ancestors, branches) move to a scoped `TaskTreeReader` that `SprintPlanningService` also uses. `SprintPlanningRules.Build` turns each panel's tasks into tree rows with the existing `TaskTreeRules` / `BranchSummaryRules`, in Planning's own order. `TaskTable`'s existing tree mode draws them; ticking a branch follows from a table having both a `Tree` and tick boxes.

**Tech Stack:** .NET 10, Blazor Server + MudBlazor, EF Core + PostgreSQL, xunit.

**Spec:** `docs/superpowers/specs/2026-11-30-planning-page-tree-design.md` (read it first; this plan argues from it).

## Global Constraints

- Branch: `feature/planning-tree`. `dotnet-orbit/` at the repo root is an untracked second clone: never edit it or `git add` it (add files by name).
- Namespaces are `Orbit.*`, never `Orbit.Web.*`. British spelling in prose and identifiers.
- No migration, stored field, permission or MCP change; no change to `MoveToSprintAsync`, `BranchSummaryRules`, the project page, or any flat `TaskTable`.
- A closed task is never a Planning row. The branch summary counts closed subtasks, through `BranchSummaryRules` unchanged.
- Blazor components never inject an Orbit service; services hold all authorisation. Pure rules have no DB access and their tests cite an id in a `/// <summary>`.
- Build and test in Release: `dotnet build Orbit.slnx -c Release`; `dotnet test Orbit.Tests -c Release`. Baseline: 657 pass.
- Keep each file's line endings (`git ls-files --eol <file>`). LF on disk: `SprintPlanningModels.cs`, `SprintPlanningService.cs`, `SprintPlanningPage.razor`, `PlanningLook.cs`, `PlanningLookTests.cs`. CRLF: every other file modified here.
- Commit messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Ticking a parent whose branch holds a task you may not plan** (another department's): it isn't ticked, since `MoveToSprintAsync` refuses the whole move for one such task. Pinned by TREE-021 (Task 1).
2. **A visible subtask under one the viewer can't see** (A → hidden B → C): C is listed under A with B as a title-only context row, and ticking A ticks C. Pinned by PLN-012 (Task 3) and TREE-021 (Task 1).
3. **Filtering while rows are ticked:** a tick on a row the filter hides is dropped, as today, and ticking a parent under a filter takes only the listed rows. Run in Task 5.
4. **A reopened subtask of a closed parent:** listed at the top level with its `in:` line, not lost. Pinned by PLN-012 (Task 3).
5. **A parent in another panel** (old data across projects): its child is listed at the top level of its own panel, once. Pinned by PLN-013 (Task 3).

## File Structure

| File | Responsibility |
|---|---|
| Modify `Orbit.Web/Application/TaskTreeRules.cs` | `TaskTreeNode.Number`, `Build`'s order, the tick rules |
| Create `Orbit.Web/Application/Services/TaskTreeReader.cs` | The ancestor and branch reads both pages share |
| Modify `Orbit.Web/Application/Models/TaskTreeModels.cs` | `TaskBranches` |
| Modify `Orbit.Web/Application/Services/TaskService.cs`, `Orbit.Web/Program.cs` | `ListTreeAsync` uses the reader; registration |
| Modify `Orbit.Web/Application/Models/SprintPlanningModels.cs`, `Orbit.Web/Application/SprintPlanningRules.cs`, `Orbit.Web/Application/Services/SprintPlanningService.cs`, `Orbit.Web/Components/Planning/PlanningLook.cs` | `PlanningTree`, `PlanningGroup.Rows`, how they are built and read |
| Modify `Orbit.Web/Components/Tasks/TaskTable.razor`, `Orbit.Web/Components/Pages/Sprints/SprintPlanningPage.razor`, `Orbit.Web/wwwroot/css/app.css` | Ticking in tree mode; the page |
| Modify `Orbit.Tests/Tasks/TaskTreeRulesTests.cs`, `Orbit.Tests/Tasks/BranchSummaryRulesTests.cs`, `Orbit.Tests/Sprints/SprintPlanningRulesTests.cs`, `Orbit.Tests/Sprints/PlanningLookTests.cs` | TREE-007, 018, 021 to 023; PLN-009, 011 to 013 |
| Modify `orbit-spec.md`, `README.md`, `CLAUDE.md` | Documentation |

---

### Task 1: Tree order and tick rules

**Files:**
- Modify: `Orbit.Web/Application/TaskTreeRules.cs`, `Orbit.Web/Application/Services/TaskService.cs` (`TreeNode` only)
- Test: `Orbit.Tests/Tasks/TaskTreeRulesTests.cs`

**Interfaces:**
- Produces:
  - `TaskTreeNode(..., DateTime CreatedAt, string Number = "")`; `TaskTreeNode.Of` fills it.
  - `TaskTreeRules.Build(IReadOnlyCollection<TaskTreeNode> nodes, IComparer<TaskTreeNode>? order = null)`; null is today's list order.
  - `TaskTreeRules.Tickable(IReadOnlyList<TaskTreeEntry> rows, Func<TaskItem, bool> canTick) : IReadOnlyList<Guid>`
  - `TaskTreeRules.TickTargets(IReadOnlyList<TaskTreeEntry> rows, Guid id, Func<TaskItem, bool> canTick) : IReadOnlyList<Guid>`
  - `TaskTreeRules.HiddenTicks(IReadOnlyList<TaskTreeEntry> rows, Guid id, IReadOnlySet<Guid> ticked) : int`

- [ ] **Step 1: Write the failing tests** (add `using Orbit.Application.Models;`)

```csharp
private static TaskTreeEntry E(TaskItem task, int depth, bool context = false) => new(task, depth, context, false, false, null);

/// <summary>TREE-007: a given order replaces the list's, for branches (by their first match) and siblings alike.</summary>
[Fact]
public void A_given_order_replaces_the_lists()
{
    Guid top = G(), a = G(), b = G(), other = G();
    TaskTreeNode[] nodes = [N(top, due: D(1)) with { Number = "T-9" }, N(a, top, due: D(2)) with { Number = "T-3" },
        N(b, top, due: D(3)) with { Number = "T-1" }, N(other, due: D(30)) with { Number = "T-2" }];
    var byNumber = Comparer<TaskTreeNode>.Create((x, y) => string.CompareOrdinal(x.Number, y.Number));
    Assert.Equal([top, b, a, other], TaskTreeRules.Build(nodes, byNumber).Select(r => r.Id));
    Assert.Equal([top, a, b, other], TaskTreeRules.Build(nodes).Select(r => r.Id));
}

/// <summary>TREE-021: ticking a row takes it and every row under it, at any depth; never a context row or one that can't be ticked.</summary>
[Fact]
public void Ticking_a_parent_takes_the_rows_under_it()
{
    var a = Item(); var context = Item(); var deep = Item(); var refused = Item(); var other = Item();
    TaskTreeEntry[] rows = [E(a, 0), E(context, 1, context: true), E(deep, 2), E(refused, 1), E(other, 0)];
    Assert.Equal([a.Id, deep.Id], TaskTreeRules.TickTargets(rows, a.Id, t => t != refused));
    Assert.Equal([deep.Id], TaskTreeRules.TickTargets(rows, deep.Id, t => t != refused));
    Assert.Equal([other.Id], TaskTreeRules.TickTargets(rows, other.Id, t => t != refused));
    Assert.Empty(TaskTreeRules.TickTargets(rows, G(), _ => true));
}

/// <summary>TREE-022: Select all covers every row that can be ticked, whatever is collapsed, and no context row.</summary>
[Fact]
public void Select_all_covers_every_tickable_row()
{
    var a = Item(); var context = Item(); var deep = Item(); var refused = Item();
    TaskTreeEntry[] rows = [E(a, 0), E(context, 1, context: true), E(deep, 2), E(refused, 1)];
    Assert.Equal([a.Id, deep.Id], TaskTreeRules.Tickable(rows, t => t != refused));
}

/// <summary>TREE-023: a collapsed parent counts the ticked rows under it, not its own tick or one beside it.</summary>
[Fact]
public void A_collapsed_parent_counts_the_ticks_it_hides()
{
    var a = Item(); var child = Item(); var deep = Item(); var other = Item();
    TaskTreeEntry[] rows = [E(a, 0), E(child, 1), E(deep, 2), E(other, 0)];
    Assert.Equal(1, TaskTreeRules.HiddenTicks(rows, a.Id, new HashSet<Guid> { a.Id, deep.Id, other.Id }));
    Assert.Equal(0, TaskTreeRules.HiddenTicks(rows, other.Id, new HashSet<Guid> { a.Id, other.Id }));
}
```

- [ ] **Step 2: Run to see them fail**

Run: `dotnet test Orbit.Tests -c Release --filter "FullyQualifiedName~TaskTreeRulesTests"`
Expected: build error, `Number` / `TickTargets` not defined.

- [ ] **Step 3: Implement in `TaskTreeRules.cs`** the signatures above. `Build` compares with `order ?? Comparer<TaskTreeNode>.Create(Compare)` everywhere it calls `Compare` today. "Under a row" is every following row deeper than it, until one at its depth or above (as `Hidden`); share that walk between `TickTargets` and `HiddenTicks` in a private helper. `TickTargets` and `Tickable` keep rows where `!IsContext && canTick(Task)`, in row order. The class summary names the Planning page beside the two pages it lists.

- [ ] **Step 4: Pass `t.Number` in `TaskService.TreeNode`** (an expression tree can't leave out an optional argument), then run the class again. Expected: PASS.

- [ ] **Step 5: Commit** `TaskTreeRules.cs`, `TaskService.cs`, `TaskTreeRulesTests.cs`: "Tree rules: a given order and ticking a branch (TREE-007, TREE-021 to TREE-023)".

---

### Task 2: Share the Tasks page's reads

**Files:**
- Create: `Orbit.Web/Application/Services/TaskTreeReader.cs`
- Modify: `Orbit.Web/Application/Models/TaskTreeModels.cs`, `Orbit.Web/Application/Services/TaskService.cs` (`ListTreeAsync`, `TreeNode`, constructor), `Orbit.Web/Program.cs` (beside `TaskStructureService`)
- Test: `Orbit.Tests/Tasks/BranchSummaryRulesTests.cs`

**Interfaces:**
- Consumes: `TaskTreeNode` with `Number` (Task 1).
- Produces:
  - `public sealed class TaskTreeReader(ApplicationDbContext db)`, scoped, with
    `static Expression<Func<TaskItem, TaskTreeNode>> Node(bool matched)`,
    `Task<IReadOnlyList<TaskTreeNode>> WithAncestorsAsync(IEnumerable<TaskTreeNode> matches, CancellationToken ct = default)` and
    `Task<TaskBranches> BranchesAsync(Actor actor, IReadOnlyCollection<Guid> rowIds, CancellationToken ct = default)`.
  - `public sealed record TaskBranches(ILookup<Guid?, Guid> IdsByParent, IReadOnlyDictionary<Guid, TaskItem> Countable)` with `BranchSummary? Summary(TaskItem parent, DateOnly today)`.

- [ ] **Step 1: Write the failing test** (add `using Orbit.Application.Models;`)

```csharp
/// <summary>TREE-018: a parent's summary from the branches read: closed subtasks count, ones the viewer may not see don't.</summary>
[Fact]
public void The_branches_read_summarise_a_parent()
{
    var parent = T(est: 120); var open = T(est: 60); var done = T(Done, est: 180); var unseen = T(est: 999);
    foreach (var t in new[] { open, done, unseen }) t.ParentTaskId = parent.Id;
    var branches = new TaskBranches(new[] { open, done, unseen }.ToLookup(t => t.ParentTaskId, t => t.Id),
        new[] { open, done }.ToDictionary(t => t.Id));
    var s = branches.Summary(parent, Today)!;
    Assert.Equal(2, s.SubtaskCount);
    Assert.Equal([new StatusCount(Todo, 1), new StatusCount(Done, 1)], s.Statuses);
    Assert.Equal(360, s.EstimateTotal);
    Assert.Null(branches.Summary(open, Today));
}
```

- [ ] **Step 2: Run** `dotnet test Orbit.Tests -c Release --filter "FullyQualifiedName~BranchSummaryRulesTests"`. Expected: build error, `TaskBranches` not defined.

- [ ] **Step 3: Implement.** Move the code of `ListTreeAsync` as it stands, with its comments: the ancestor loop to `WithAncestorsAsync` (unscoped, level by level, `MaxDepth` rounds), the descendant walk and the `Scoping.Tasks` read to `BranchesAsync`, `TreeNode` to `Node`. `ListTreeAsync` then filters, calls the reader, cuts, loads its page and builds its entries with `branches.Summary(t, today)`; its result must not change. The reader's doc comment says it makes no access check beyond the scope in `BranchesAsync`, and that an ancestor's caller decides what of it is shown.

- [ ] **Step 4: Run all tests.** Run: `dotnet test Orbit.Tests -c Release`. Expected: PASS, no new build warnings.

- [ ] **Step 5: Commit** the five files: "Share the task tree's reads (TREE-018)".

---

### Task 3: Planning panels as trees

**Files:**
- Modify: `Orbit.Web/Application/Models/SprintPlanningModels.cs`, `Orbit.Web/Application/SprintPlanningRules.cs`, `Orbit.Web/Application/Services/SprintPlanningService.cs`, `Orbit.Web/Components/Planning/PlanningLook.cs`
- Test: `Orbit.Tests/Sprints/SprintPlanningRulesTests.cs`, `Orbit.Tests/Sprints/PlanningLookTests.cs`

**Interfaces:**
- Consumes: `TaskTreeRules.Build(nodes, order)`, `TaskTreeReader`, `TaskBranches.Summary`.
- Produces:
  - `PlanningGroup(Project? Project, IReadOnlyList<TaskItem> Tasks, IReadOnlyList<TaskTreeEntry> Rows, PlanningCounts Counts)`: `Tasks` the matches (counts, ticks, as today), `Rows` the tree drawn.
  - `PlanningTree(IReadOnlyCollection<TaskItem> Ancestors, Func<TaskItem, bool> TitleOnly, Func<TaskItem, BranchSummary?> Summary)` with `static readonly PlanningTree None` (no ancestors, false, null).
  - `SprintPlanningRules.RowOrder : IComparer<TaskTreeNode>`; `Build(..., int workingDayMinutes, PlanningTree tree)`.

- [ ] **Step 1: Write the failing tests.** In `SprintPlanningRulesTests` the `Build` helper takes `PlanningTree? tree = null` and passes `tree ?? PlanningTree.None`. Add:

```csharp
private static TaskItem Under(TaskItem parent, TaskItem child)
{
    child.ParentTaskId = parent.Id;
    child.ParentTask = parent;
    return child;
}

/// <summary>PLN-011: a panel's rows are a tree in the panel's order; a branch sits at its first match and planning moves nothing.</summary>
[Fact]
public void A_panels_rows_are_a_tree_in_its_order()
{
    var website = Project("Website", "P-26-001", It);
    var parent = Task("T-1", website, priority: TaskPriority.Low);
    var critical = Under(parent, Task("T-3", website, backlog: true, priority: TaskPriority.Critical));
    var medium = Under(parent, Task("T-2", website));
    var high = Task("T-4", website, priority: TaskPriority.High);
    TaskItem[] tasks = [high, medium, parent, critical];
    var group = Assert.Single(Build(Next, tasks).Groups);
    Assert.Equal(["T-1", "T-3", "T-2", "T-4"], group.Rows.Select(r => r.Task.Number));
    Assert.Equal([0, 1, 1, 0], group.Rows.Select(r => r.Depth));
    Assert.Equal(["T-3", "T-4", "T-2", "T-1"], group.Tasks.Select(t => t.Number));

    SprintPlacement.In(Next.Id).ApplyTo(critical);
    Assert.Equal(["T-1", "T-3", "T-2", "T-4"], Build(Next, tasks).Groups[0].Rows.Select(r => r.Task.Number));
}

/// <summary>PLN-012: open ancestors that aren't listed are context rows, title only when unseen; a closed one is never a row, so its open subtask is at the top.</summary>
[Fact]
public void Unlisted_open_ancestors_are_context_and_closed_ones_are_left_out()
{
    var website = Project("Website", "P-26-001", It);
    var top = Task("T-1", website);
    var unseen = Under(top, Task("T-2", website));
    var match = Under(unseen, Task("T-3", website));
    var closed = Under(top, Task("T-4", website, status: TaskItemStatus.Done));
    var reopened = Under(closed, Task("T-5", website));
    var summary = BranchSummaryRules.Summarise(top, [unseen, match], Today);

    var rows = Build(Next, [top, match, reopened], tree: new PlanningTree([unseen, closed], t => t == unseen, t => t == top ? summary : null)).Groups[0].Rows;

    Assert.Equal(["T-1", "T-2", "T-3", "T-5"], rows.Select(r => r.Task.Number));
    Assert.Equal([0, 1, 2, 0], rows.Select(r => r.Depth));
    Assert.Equal([false, true, false, false], rows.Select(r => r.IsContext));
    Assert.Equal([false, true, false, false], rows.Select(r => r.TitleOnly));
    Assert.Same(summary, rows[0].Summary);
}

/// <summary>PLN-013: context rows count nowhere and stay in their subtask's panel; a parent listed in another panel doesn't pull its subtask there.</summary>
[Fact]
public void Context_rows_count_nowhere_and_panels_keep_their_tasks()
{
    var website = Project("Website", "P-26-001", It);
    var support = Task("T-1", estimate: 600); // standalone and Not Planned, so not listed
    var planned = Under(support, Task("T-2", backlog: true, estimate: 60));
    var parent = Task("T-3", website, Next, estimate: 30);
    var strayed = Under(parent, Task("T-4", backlog: true));

    var planning = Build(Next, [planned, parent, strayed], tree: new PlanningTree([support], _ => false, _ => null));

    Assert.Equal(["T-3"], planning.Groups[0].Rows.Select(r => r.Task.Number));
    Assert.Equal(["T-1", "T-2", "T-4"], planning.Groups[1].Rows.Select(r => r.Task.Number));
    Assert.Equal([0, 1, 0], planning.Groups[1].Rows.Select(r => r.Depth));
    Assert.Equal(2, planning.Groups[1].Counts.Open);
    Assert.Equal(new PlanningLoad(2, 1, 60, 60), planning.BacklogTotals);
    Assert.Equal(new PlanningLoad(1, 0, 30, 30), planning.TargetTotals);
}
```

In `PlanningLookTests`, `Group` passes `tasks.Select(t => new TaskTreeEntry(t, 0, false, false, false, null)).ToList()` as `Rows`, and PLN-009 gains (doc comment: a context row counts too, since it shows its department):

```csharp
var own = Task(Finance, website);
var withContext = Group(website, own) with { Rows = [new(Task(It, website), 0, true, true, false, null), new(own, 1, false, false, false, null)] };
Assert.True(PlanningLook.ShowsDepartment(withContext, admin));
```

- [ ] **Step 2: Run** `dotnet test Orbit.Tests -c Release --filter "FullyQualifiedName~Sprints"`. Expected: build error, `PlanningTree` not defined.

- [ ] **Step 3: Implement the models and rules.** `RowOrder`: priority highest first, due date (none last), number ordinal, then id. A group orders `Tasks` with `RowOrder` over `TaskTreeNode.Of(t, true)`, replacing the LINQ chain, and builds `Rows` from `TaskTreeRules.NodesFor` over its tasks and the **open** `tree.Ancestors` (matched: its own tasks), `Build(nodes, RowOrder)` and `Entries(..., tree.TitleOnly, tree.Summary)`. `ShowsDepartment` reads `group.Rows`' tasks. Doc comments cite PLN-011 to 013.

- [ ] **Step 4: Implement the service.** `SprintPlanningService` takes a `TaskTreeReader`. After `tasks` is read: `WithAncestorsAsync` over `TaskTreeNode.Of(t, true)`; load the unmatched nodes' tasks that are open, unscoped, with the same includes as `tasks` (one private `WithIncludes`); no query when there are none. `BranchesAsync(actor, ...)` over both sets' ids. The time logged covers the ancestors too. Pass `new PlanningTree(ancestors, t => !AccessPolicy.CanViewTask(actor, t), t => branches.Summary(t, today))`.

- [ ] **Step 5: Run all tests.** Expected: PASS (PLN-001 to 010 unchanged but for the helpers).

- [ ] **Step 6: Commit** the six files: "Planning panels as task trees (PLN-011 to PLN-013)".

---

### Task 4: The table and the page

**Files:**
- Modify: `Orbit.Web/Components/Tasks/TaskTable.razor`, `Orbit.Web/Components/Pages/Sprints/SprintPlanningPage.razor`, `Orbit.Web/wwwroot/css/app.css`

**Interfaces:**
- Consumes: `TickTargets`, `Tickable`, `HiddenTicks` (Task 1); `PlanningGroup.Rows` (Task 3).

- [ ] **Step 1: `TaskTable.razor`**, with no new parameter and the flat path unchanged:
  - `ToggleAsync`: with a `Tree`, adds or removes every id of `TickTargets(Tree, id, t => AccessPolicy.CanPlanTask(Actor, t))`.
  - `Selectables`: with a `Tree`, `Tickable(Tree, ...)`, so collapsed rows are in and context rows out.
  - A row with `entry.HasChildren` has the tick box label and tooltip `Select {Number} and the rows under it`.
  - After the branch count, on a collapsed parent where `Selectable` and `HiddenTicks` is over 0: `<span class="orbit-branch-count" title="Ticked rows in its collapsed branch">{n} ticked</span>`.
  - `RowActions` isn't drawn on a context row (the empty cell is).
  - The `in:` line shows when `t.ParentTask is not null && (entry is null || entry.Depth == 0)`.
  - The header comment and the `Tree`, `Selectable` and `RowActions` doc comments say so.

- [ ] **Step 2: `SprintPlanningPage.razor`:** `Tree="g.Rows"` in place of `Tasks="g.Tasks"`; `_waiting` from `plan.Groups.SelectMany(g => g.Rows).Select(r => r.Task)`; `_selected.IntersectWith` still from `g.Tasks`; the bar's buttons read **Expand projects** and **Collapse projects**; the header comment describes the tree and cites decision 153.

- [ ] **Step 3: `app.css`:** in a panel, the line above the table sits above `.orbit-tree-tools` when those are shown, not between them and the table (`.orbit-plan-panels` block). The tree block's comment names the Planning page.

- [ ] **Step 4: Build and test.** Run: `dotnet build Orbit.slnx -c Release` and `dotnet test Orbit.Tests -c Release`. Expected: no new warnings; PASS.

- [ ] **Step 5: Commit** the three files: "Planning page shows subtasks under their parent (decision 153)".

---

### Task 5: Run it and document it

**Files:**
- Modify: `orbit-spec.md`, `README.md`, `CLAUDE.md`; whatever the run finds

- [ ] **Step 1: Run the app safely** against the dev database, jobs and migrations off; the user signs in. Ask the user before any step that writes (plan, estimate), and put each one back.

```bash
ASPNETCORE_ENVIRONMENT=Development Database__ApplyMigrations=false Jobs__RecurringTasks__Enabled=false Jobs__DueDateNotifications__Enabled=false Jobs__ClockSweep__Enabled=false Jobs__RequestActions__Enabled=false Jobs__EmailDispatch__Enabled=false Jobs__Nagios__Enabled=false dotnet run --project Orbit.Web -c Release --no-launch-profile --urls http://localhost:5099
```

- [ ] **Step 2: Check `/Sprints/Planning`:**
  - the tree, unfiltered and under each filter (Search, Department, Assignee), with greyed parents having no tick box or button;
  - no closed task as a row; the same parent's count, chips and total as on `/Tasks`;
  - ticking and unticking a parent, expanded and collapsed; `n ticked`; *Select all* with a branch collapsed; a tick dropped when a filter hides its row;
  - *Plan selected* on a branch; a row's button moving only its task, the row staying put, panels and branches staying as they were;
  - collapse shared with `/Tasks`; *Expand projects* / *Collapse projects*; the panel's tools and line; no console errors.

- [ ] **Step 3: Check the pages that share code:** `/Tasks` (unfiltered, a Status filter's context row, a second page, summaries), a project page, and a sprint page (flat, ticks one row at a time, `in:` lines).

- [ ] **Step 4: `orbit-spec.md`:** §6.2 *Subtasks under their parent* and §6.15 *No stored roll-up* and *Task tables* (Planning is a tree; sprint and Today stay flat); §6.3 *Planning view* (tree, ticking, button names) and its acceptance (PLN-011 to 013); §6.15 acceptance (TREE-007, 018, 021 to 023); §13 decision **153** (asked as the user's words, the decisions and declined options from the design, what was verified and what wasn't); §14 step **137**.

- [ ] **Step 5: `README.md`** (*Sprint planning*: the tree, ticking a parent, the renamed buttons; *Subtasks sit under their parent*: names the Planning page) and **`CLAUDE.md`** (`TaskTable`: a `Tree` with `Selectable` ticks a branch; the reads are `TaskTreeReader`).

- [ ] **Step 6: Run all tests and commit** by file name: "Document the Planning page's task tree (decision 153)".
