# Subtasks under their parent on the sprint planning page

Date: 2026-11-30. Status: approved. Extends `2026-11-09-task-tree-view-design.md` (decision 145), which left the
Planning page out of scope. Spec sections affected: §6.2, §6.3, §6.15. Decision log entry: 153.

## Intent

In a planning meeting it is hard to see which tasks relate to others: the Planning page (`/Sprints/Planning`) lists each
project's tasks flat, with the parent only named in small print. It should show them as the Tasks page does.

## Goals

- Each project panel (and *No project*) is a tree that looks and works like the Tasks page's: indent, collapse, greyed
  ancestors above filter matches, and the branch summary under a parent's own values.
- The same parent shows the same summary on both pages.
- A whole branch can be ticked, and so planned, in one click.

## Non-goals

- The project page: it already has the tree. A sprint's own page and Today stay flat.
- Any change to how a task is moved, to `tasks.plan`, to the MCP tools, or to stored data. No migration.
- Moving subtasks with a row's own *Plan* / *Move here* / *Remove* button: it still moves that one task.
- Splitting a parent's estimate total into done and open.

## Anti-goals

- A closed task listed as a row, greyed or not.
- A second copy of the rules for what a viewer sees in a tree, or what a summary counts.
- A ticked task moving when nothing on screen says it is ticked.
- A row changing place because it was planned.

## Constraints

- A parent stays a normal task with its own values (decision 145). Parent and child are always on the same project, or both
  standalone (§6.15), so a branch never spans panels.
- Services hold all authorisation; the page and `TaskTable` stay thin. Pure rules are unit-tested; there are no database tests.
- `TaskTable` is shared by every task table: the flat ones and the Tasks and project pages' trees must not change.

## Approaches

1. **Share the Tasks page's reads (picked).** Take the two lookups out of `TaskService.ListTreeAsync` (ancestors of the
   matches; the subtasks below the rows) into one place that `SprintPlanningService` also calls. `SprintPlanningRules` builds
   each panel's tree with the existing tree and summary rules. Trade-off: it moves code behind the Tasks page, which must be
   rechecked.
2. **Planning's own reads**, sharing only the display rules. The Tasks page's reads stay untouched, but what a viewer sees and
   what counts would be written twice and could drift.
3. **Planning calls `ListTreeAsync`.** It pages at 50 rows, sorts by due date and has its own filter, none of which fit
   Planning, so one method would carry two pages' special cases.

Picked 1: the point of the change is that the two pages behave the same.

## Decided

### Rows

- The **matches** are what the page lists today (`SprintPlanningRules.Shown`, the viewer's scope, the page's filters).
- An **open** ancestor that isn't a match is a greyed context row: no tick box, no controls, no *Plan* button, no toggle, always
  open. One the viewer can't open shows its number and title only. This is decision 145's rule. Without a filter it arises for
  a parent the viewer can't see and for a standalone Not Planned parent of a planned subtask.
- A **closed** ancestor is never shown. An open subtask of one (possible only by reopening it) sits at the top level and keeps
  its `in: Parent` line. Every other row drops that line.
- **Order** inside a panel, among branches and siblings alike, is Planning's own: priority (highest first), due date (none
  last), number. A branch sits where its first match would. Planning a task doesn't move its row.
- A parent with no listed subtasks (all closed, or filtered out) keeps its count and summary and has no toggle.

### Branch summary

- Exactly the Tasks page's (`BranchSummaryRules`): the whole branch the viewer may see, whatever the page's filters.
- The count, status chips and estimate total **include closed subtasks** (the total leaves out cancelled ones). Priority,
  sprint, due range and people cover open ones.
- The tiles, bar, panel counts and load per person don't change: each open task once, context rows never. A parent's total can
  therefore be more than its share of the panel's hours.

### Collapse

- The same remembered set as the Tasks and project pages (`BrowserTreeMemory`), with *Expand all* / *Collapse all* in each
  panel that has a parent.
- The page bar's buttons, which act on the panels, are renamed **Expand projects** and **Collapse projects**.

### Ticking

- Ticking a parent ticks every row listed under it, at every level, that the viewer may plan, hidden or not. Unticking it clears
  them. Filtered-out and closed subtasks are never ticked.
- Unticking a subtask leaves its parent ticked; ticking every subtask doesn't tick the parent.
- *Select all* covers rows hidden under a collapsed parent and leaves out context rows.
- A collapsed parent hiding ticked rows says how many (`2 ticked`).
- A branch tick can move a subtask already in another sprint; accepted.

## Left to the builder

- Where the shared reads live and their shape, and how the tree rules take Planning's order (the node has no number today).
- Whether branch ticking is a `TaskTable` parameter or follows from having both a tree and tick boxes. A sprint page's flat
  table must tick as it does now.
- Context rows are read with what a normal row shows: the Gated badge and time logged take them in, and the Department
  column's rule looks at the listed rows.
- Wording and placing of `2 ticked`.

## Testing

Unit tests, with new ids after TREE-006 / TREE-020 and PLN-010:

- Planning's order in the tree: branches, siblings, and no effect of placement.
- Context rows from a filter; a closed ancestor left out and its open subtask at the top level.
- Branches grouped by project, the standalone ones last; counts and totals unchanged by context rows.
- The rows under a parent for ticking: every level, hidden rows included, context rows and unplannable rows left out; *Select
  all*; the hidden-tick count.
- The existing TREE and PLN tests still pass.

By running the app:

- **Planning:** unfiltered and with each filter; ticking and unticking a branch, expanded and collapsed; *Plan selected* on a
  branch; a row's button moving only its task, in place; collapse shared with the Tasks page; the same parent's summary on both.
- **Tasks page:** rows, context rows, summaries and paging as before, since its reads move.
- **A sprint's page:** flat, ticking as before.

## Documentation

`orbit-spec.md` (§6.2, §6.3, §6.15, decision 153, a §14 step), the README's *Sprint planning* section, and CLAUDE.md where it
describes `TaskTable` and the tree.
