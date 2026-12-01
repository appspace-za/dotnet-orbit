# Orbit

Task and project tracker for the whole business: departments with server-side boundaries, company-wide
sprints, recurring tasks, time tracking, people's availability, reports, an asset register, request flows, tasks raised from Nagios
monitoring, and an MCP server so Claude can create and query work.
Built on ASP.NET Core (.NET 10) with Blazor Server + MudBlazor, EF Core + PostgreSQL, ASP.NET Core
Identity, the `ModelContextProtocol` .NET SDK, Quartz.NET, Ical.Net and QuestPDF. The full specification is in `orbit-spec.md`.

**The web UI is Blazor** (spec §6): Blazor Server with MudBlazor, converted from Razor Pages page by page at the same
URLs, so bookmarks and the links in emails still work. On the lists a filter applies as soon as you change it (the
search box as you type), and it's remembered for the browser session. Four chips beside the Tasks list's title filter
it in one click, in place of the other filters: **My sprint**, your tasks in the active sprint, done ones included
(shown while a sprint is active), **My tasks**, your own open tasks (it replaced the My Tasks page,
whose address still leads there), **Today**, your tasks planned for today, done ones included - your own day,
where the Today page is the team's plan for the morning meeting - and **Unassigned**, the open tasks nobody has
picked up yet. In the task tables (bar the Today page's, which only shows them), changing a task's status,
assignee, due date, sprint or *Today* tick saves at once, with no page reload, and a message at the bottom right
confirms it. The Tasks list, project and sprint pages also have an **Est.** column, where the estimate is typed in
minutes and saved on Enter or on leaving the box (empty for none), and the sprint Planning page changes it and a
task's assignee in place. The task tables keep their controls compact so the title has room, and show a task's
project as a line under its title, as its asset is, rather than in a column. Setting *Done* still asks for solution notes. On the task page, comments, time entries, assignees (picked
by typing a name), dependencies and attachments are added and removed in place, and the clock keeps running while you
work on the page. On an asset's page, checks, holders and the location change in place too, and Quick check refreshes
the list when you close it. Only sign-in and the account pages (ASP.NET Identity's own) and the error page are still
Razor pages, on a slim layout in the same colours with a way back into the app. Signing out, or in as someone else,
reloads Orbit's other open tabs in that browser, so none of them goes on working as the old account.

## Solution layout

`Orbit.slnx` holds five projects, side by side at the root:

| Project | What it is |
|---|---|
| `Orbit.Web/` | The web app: the UI (Blazor, plus Identity's Razor pages), MCP server, background jobs, and the server side of the Orbit Agent. Builds `Orbit.Web.dll`. |
| `Orbit.Agent/` | The **Orbit Agent** - a separate Worker Service that runs inside the corporate network. Published on its own; not part of the web app's output. |
| `Orbit.Agents.Contracts/` | Messages and method names shared by the web app and the agent, so the two can't drift. No dependencies. |
| `Orbit.Scripting/` | The Roslyn script host that runs request actions (spec §6.20), referenced by the web app and the agent so a script compiles the same on both. Brings Npgsql and SqlClient for the scripts' database connections. |
| `Orbit.Tests/` | xunit tests for the pure code: the access rules, permission catalogue, role rules and list scoping (spec §6.5), the working-day calendar, critical path engine and staleness fingerprint (spec §6.17), the asset and request rules (spec §6.19, §6.20), the script host, and the Nagios status parser and incident rules (spec §6.21). |

Plus `deploy/` (systemd units for Orbit and the agent, env file template, least-privilege DB role script,
deployment notes), `orbit-spec.md` and `dotnet-tools.json` (pins `dotnet-ef`).

Inside `Orbit.Web/`, folders stand in for the layers of spec §11, and namespaces follow them (`Orbit.Data`,
`Orbit.Application`, ... - not `Orbit.Web.*`):

| Folder | Contents |
|---|---|
| `Data/` | `ApplicationDbContext`, entities, `DbInitializer` (migrations + seed) |
| `Application/` | Services (`TaskService`, `ProjectService`, `RoleService`, ...), the permission catalogue, `Actor` + `AccessPolicy` + `Scoping` (the §6.5 rules), `RoleRules`, models |
| `Auth/` | API-key and Orbit Agent authentication schemes, `OrbitSignInManager` (directory sign-in), claims factory, actor resolution, page filters |
| `Agents/` | Server side of the Orbit Agent: the SignalR hub agents connect to, the registry of connected agents, the register/de-register endpoints |
| `Mcp/` | `OrbitTools` - the 32 MCP tools, mapped onto the same services the UI uses |
| `Jobs/` | Quartz.NET jobs: recurring-task generation, due-date notifications, the clock sweep, the request action runner, the Nagios check and the email dispatcher, cron-scheduled from `Jobs:*` |
| `Reporting/` | QuestPDF report rendering |
| `Components/` | Blazor UI (MudBlazor): the shell and theme (`Layout/`), `OrbitRunner` and `OrbitComponentBase` (`Infrastructure/`), the task table and its controls (`Tasks/`), the shared pickers and cards (`Shared/`), and the pages (`Pages/`, one folder per area, `Admin/` for the Admin menu) |
| `Pages/` | The Razor pages that remain: the error page, and the layout the Identity pages share |
| `Areas/Identity/` | Overrides of the default Identity UI (login, self-registration disabled, no self-delete) |
| `Migrations/` | EF Core migrations |

```
dotnet build Orbit.slnx                              # all five projects
dotnet run --project Orbit.Web                       # the web app
dotnet test Orbit.slnx                               # the unit tests
dotnet ef migrations add <Name> --project Orbit.Web  # from the solution root (dotnet tool restore first)
```

## First run (development)

1. `Orbit.Web/appsettings.Development.json` (gitignored) points at the local Postgres `orbit` database and seeds a
   first System Admin (`admin@orbit.local`). Change the seed values if you like.
2. Run the app. On startup it applies the migrations in `Orbit.Web/Migrations/` (creating the schema in an empty
   database), creates the built-in **System Administrator** role and
   the shipped **Member** and **Department Admin** roles (once; later edits to them stick), the synthetic
   `Claude` user, and the seed admin if nobody holds the built-in role yet.
3. Sign in as the seed admin, then under **Admin** create departments, users and an API key, and adjust or add
   roles under **Admin > Roles**.

Self-registration is disabled: accounts are created under **Admin > Users** - one at a time, or many at once with
**Import from directory** (below).

A user may be given a **manager** (whom they report to) on their page under **Admin > Users**, and a department a
**manager** (who runs it, in the department or not) under **Admin > Departments**. Both are optional and grant
nothing by themselves: they are who a request flow asks when an approval names *the requester's manager* or *the
manager of the requester's department* (below). Nobody can be their own manager, or report to someone who reports
to them. A user's manager can also be taken from Active Directory: see **Import from directory** below.

## Permissions and scopes

A user or API key has one **role**; a role is a set of **permissions**, each granted at a **scope** (spec §6.5).
Roles are edited under **Admin > Roles**. The built-in **System Administrator** role holds every permission for
all departments and can't be edited or deleted; **Member** and **Department Admin** ship with the grants below
and can be changed like any other role. Scopes: *Own* = tasks assigned to you (alone or with others), created by or
created for you, projects you own, your own time; *Department* = everything in your department, and for tasks also
your own tasks that other departments hold (an API key's lists stay in its department); *All* = every department. A grant covers the
scopes below it, and a role with no grants sees nothing.

| Permission | Scopes | What it gates | Member | Dept Admin |
|---|---|---|---|---|
| `tasks.view` | Own / Dept / All | See tasks, comment, attach; sets the dashboard's widest view and the Department column/filter | Dept | Dept |
| `tasks.create` | Dept / All | Create tasks and recurring definitions; All also files tasks for other departments under a project (spec §6.2.1) | Dept | Dept |
| `tasks.create_for` | Own / Dept / All | Name a task's requestee - the person it is created for (Own: only yourself, so the field isn't offered; Dept: anyone in your department; All: anyone) | Own | Own |
| `tasks.edit` | Own / Dept / All | Edit any field, incl. every status change (close/reopen), parent, dependencies, assignees | Own | Dept |
| `tasks.take` | Dept / All | Take an open task nobody is assigned to for yourself (joining one that has an assignee is an edit) | Dept | Dept |
| `tasks.plan` | Own / Dept / All | Moves between Not Planned, the Backlog and a sprint (incl. the task lists' Sprint column) and the Today tick | Dept | Dept |
| `projects.view` | Own / Dept / All | See projects, comment on them, their files and critical path results | Dept | Dept |
| `projects.create` | Dept / All | Create projects | Dept | Dept |
| `projects.edit` | Own / Dept / All | Edit/archive projects, run the critical path analysis; moving to another department needs All | Own | Dept |
| `time.log` | Own / Dept / All | Log, edit, delete time (Own: yours on tasks you are an assignee of; Dept: for anyone in the department) | Own | Dept |
| `availability.manage` | Own / Dept / All | People's availability: unavailable time (Own: your own) and, from Department up, work patterns | Own | Dept |
| `sprints.manage` | All | Create/start/complete sprints | - | - |
| `reports.view` | Dept / All | Reports (Dept: fixed to your own department) | - | - |
| `audit.view` | Dept / All | Admin > Activity Log and `list_activity` | - | - |
| `users.manage`, `roles.manage`, `api_keys.manage` | All, reserved to the built-in role | Users, roles, API keys | - | - |
| `departments.manage`, `calendar.manage`, `directory.manage`, `agents.manage` | All | Departments, working calendar, directory (LDAP) settings, Orbit Agents | - | - |
| `assets.view` | Own / Dept / All | See assets, comment, attach, link them to tasks (Own: the assets you hold; Dept: the ones your department manages, plus yours) | Own | Dept |
| `assets.create` | Dept / All | Register assets | - | Dept |
| `assets.edit` | Dept / All | Edit assets: status, disposal, type, properties, location, holders; delete one registered in error | - | Dept |
| `assets.check` | Own / Dept / All | Record asset checks (Own: "Confirm I have it" on the assets you hold) | Own | Dept |
| `assets.configure` | Dept / All | The department's asset types (with properties and check intervals) and locations | - | Dept |
| `requests.submit` | Own / Dept | Log requests through any department's request flows, follow the ones you logged or were addressed in, and act on the steps addressed to you (Dept: *Your requests* also follows the ones anyone in your department logged) | Own | Own |
| `requests.configure` | Dept / All | The department's request categories and flows: steps, fields, approvers, dependencies, bindings | - | Dept |
| `requests.manage` | Dept / All | See every request filed with the department, act on any step, cancel, retry or skip a failed step | - | Dept |
| `actions.create` | All | Admin > Actions: the scripts request flows run, and where each runs (C# running as the server or an agent, so granted sparingly) | - | - |
| `nagios.manage` | All | Admin > Nagios: the Nagios instances Orbit watches, their sign-ins, what raises a task and where it goes | - | - |
| `messages.manage` | All | Admin > Messages: the emails Orbit sends when something happens, to whom and saying what, and the emails sent | - | - |

The navbar follows the same grants: Today needs **Edit tasks**, Tasks **View tasks**, Projects **Edit
projects**, Sprints **Plan tasks**, Recurring **Create tasks**, My Time **Log time** and Assets **View assets**, each at
any scope. **Admin > Availability** needs **Manage availability** at *Department* or *All*; at *Own*, My Time links to
your own availability instead. The sprint Planning page has no menu item: its buttons on the Sprints page and a sprint's
page show with **Plan tasks**. Hiding a link blocks nothing - the pages keep their own rules.

The Dashboard is always there. It has three views, switched under its header: **My work** (your own tasks and your
day), **Department** (who carries the department's work and what is stuck) and **Company** (which department is under
load). You get the views your grants reach: anyone who edits tasks gets My work, **View tasks** at Department adds
Department, and at All adds Company too, with a department picker on Department. So Members and Department Admins get
My work and Department, and the System Administrator all three. Someone who can view tasks but not edit them gets the
views their view reaches: Department and Company at All, Department at Department, and My work when they see only
their own tasks. The dashboard opens on the last view you picked in this browser session (My work at first, if you
edit tasks), and each view has its own address to bookmark. Every view leads with six figures - Todo, In Progress,
Waiting, Blocked, Overdue and Due in 7 days - each opening the Tasks list of exactly those tasks, then charts in place
of task lists: open work by priority and by type, tasks created and done over the last 14 days, the active sprint's
work done (cancelled tasks left out) against its time gone, and Today's plan as one donut of closed against planned. The Department view adds
open tasks by assignee, the Company view open tasks by department. Someone who can't see tasks gets links to what they
can use. Anyone who can log requests also gets a **My waiting approvals** card there: the requests waiting for their
approval, oldest first. The Dashboard's header doesn't repeat
the menu: it holds the buttons that start something new, **New task** with **Create tasks**, **New project** with
**Create projects** and **Register asset** with **Register assets**. The same buttons on the list pages follow the same
permissions, and the create pages behind them need them too.
The navbar itself stays at the top of the window while a page scrolls.

**The Today page** (spec §6.12) is the team's plan for the morning meeting, one view at a time, switched like the
dashboard's: **Summary**, **Yesterday** (the last plan, named after its day) and a button per person planned today,
showing how many of their tasks are done. The Summary has the day's figures, any tasks left unfinished on an earlier
plan (with a link to carry them over), a Team table (each person's load against a working day, the time they logged on
the last plan's day, their flagged tasks) and donuts of today's plan and of how the last one went. A person's view is
their stand-up: what became of their part of the last plan, with the time they logged that day on any task; today's
tasks; and the ones worth raising - overdue, blocked or waiting, held up by a dependency, or carried over three times or
more. Yesterday lists by person what was closed, carried over and left unfinished, with the buttons that carry
unfinished tasks over to today. The last plan's figures count that day's tasks only; a task from an older plan is shown
under its own day, and a task closed after the plan's day (this morning, say) says when it was done. The page only shows
tasks: plan with the *Today* tick on the task lists. It always opens on the Summary.

A role with any grant at Department scope needs its users and keys to belong to a department. The same rules
are enforced in `AccessPolicy` and `Scoping` for signed-in users and for API keys; grants are read from the
database on every request, so a role edit applies at once. Upgrading an existing database renames the old
fixed roles in place (`SystemAdmin` becomes the built-in System Administrator) and gives Member and Department
Admin the grants above, so nobody's rights change. The asset, request and Create tasks for others permissions arrived
later; the migrations that added them gave their defaults to the roles still named Member and Department Admin.

A task can have **several assignees** (spec §6.2.3): one person, several who share it, or nobody. They are equal -
there is no lead - and each must be an active person in the task's department, or one whose role sees every
department. The task and recurring forms pick them as chips over a search box (click it empty to list the
department's people); the task page has an **Assignees** card to add or remove one without editing anything else. In
task lists a task with one assignee or none keeps the inline dropdown, and a task with several shows their names. The
task is each assignee's own: any of them can edit it, change its assignees, log their own time on it and is asked
about their own time before setting it Done. Only the people a save adds are checked, so a colleague who has since
been deactivated stays on the task until someone removes them; moving a task to another department re-checks everyone
on it. **Take** is for a task with nobody assigned. Wherever tasks are counted by assignee - the reports, the
dashboard, the Today page - a shared task is under each of its assignees, whole, and once in the total: an estimate
is never split. As shipped, each person added is emailed, and the due-soon reminder goes to every assignee (see
[Messages](#messages)).

A task in no sprint is either on the **Backlog** or **Not Planned** (spec §6.3). The Backlog is the work to discuss and
plan into a sprint at sprint planning, typically project work. Not Planned is work that came up during the sprint
without being planned, typically support: a Nagios alert, a request, a fault reported. Not Planned tasks sit outside
every sprint. A new task starts on the Backlog when it is on a project and Not Planned when it is standalone, whoever
creates it - the task form, Claude, a recurring definition or a request. On the form the Sprint field follows the
project until you pick a value yourself, and the sprint Planning page's *New task* starts on the Backlog. Completing a
sprint puts its open tasks back on the Backlog. The tasks that were in no sprint before Not Planned existed stayed on
the Backlog. There is no Backlog page any more: the sprint Planning page below lists the Backlog beside the sprints,
and the Tasks list's **Sprint** filter finds it.

**Sprint planning** has its own page (spec §6.3), opened with the *Planning* button at the top of the Sprints page, or
from a sprint's page with that sprint chosen. Pick the sprint you are planning at the top: it starts on the next planned
sprint, or the active one when none is planned. The page shows every open task on a project, wherever it sits - in
that sprint, another sprint, on the Backlog or Not Planned - so the meeting sees what is already planned beside what
isn't, plus the standalone tasks on the Backlog or in a sprint (day-to-day support stays out). The tasks are grouped by
project in panels you open and close (*Expand projects*, *Collapse projects*), each headed by the project's counts: open,
in the sprint and on the Backlog with their estimates, in other sprints, and Not Planned. Inside a panel subtasks sit
under their parent, as on the Tasks list. Closed tasks aren't listed, though a parent's summary line counts its closed
subtasks. Each row has one button against the sprint you are planning: *Plan*, *Remove* (back to the Backlog) or *Move
here* (from another sprint), which moves that task alone; tick rows in any panels to move them together. Ticking a parent
ticks every row listed under it that you may plan, even when it is collapsed; untick any you want to leave, and a
collapsed parent says how many ticked rows it hides. Rows keep their place when planned, so only the button and the
sprint chip change. The
estimate and a single assignee can be changed in place; links open in a new tab. At the top are the sprint's tasks,
estimate and remaining estimate (the estimate less the time already logged) and the Backlog's tasks and estimate,
repeated in a bar that stays in view as you scroll. **Load per person** shows each assignee's work in the sprint
against their capacity: the sprint's working days still to come, skipping the working calendar's holidays, times the
working day (`CriticalPath:HoursPerWorkingDay`, 8 hours by default). Anyone with more left than that is flagged
*overloaded*. A shared task counts in full for each assignee, and leave isn't known, so treat the capacity as an upper
bound. A person's load counts all their tasks in the sprint that you can see, whatever the filters; clicking a name shows
only that person's tasks. The search, department and assignee filters are remembered for the browser session, and the
totals and the panels' counts follow them and update as tasks are planned. The sprint you pick isn't remembered: the
Sprints page's *Planning* always opens on the next sprint. The page needs **Plan tasks**; you see the tasks your **View
tasks** scope allows, and plan the ones your **Plan tasks** reach allows.

In the Tasks list and on a project page the **Sprint** column is a dropdown too: pick a planned or active sprint
to plan the task into it, or *Backlog* or *Not Planned* to take it out, without the edit form. It follows
`tasks.plan`, like the Planning page, and is offered on open tasks only; a closed task, or one you can't plan,
shows its sprint as a link. A reopened task still in a completed sprint shows that sprint until it is moved. The
status, assignee, due-date and sprint controls are shared components (`Components/Tasks`). A change through any of
them, the Today tick or *Take* saves without reloading the page, so you keep your place, and the message shows
floating in a corner. The Tasks list also has a **Sprint** filter: a planned or active sprint, *Backlog*, or
*Not Planned*. Its **Project**, **Assignee** and **Requestee** filters each offer *None*: the
standalone tasks on no project, the tasks nobody is assigned to, and the tasks created for nobody else. Assignee
*None* replaced the old *Unassigned* tick box. The Planning page's Assignee filter offers *None* too. A **Due**
filter picks *Overdue* (due before today) or *Due in 7 days* (today to seven days ahead), counted from the day you open
the list, so a saved link or a remembered filter doesn't freeze an old date; the dashboard's due figures open it.
The Projects list filters by **Owner** too: *Me* first, then everyone else who owns a project you can see, a
deactivated owner marked *(inactive)*. It is remembered for the browser session like the list's other filters.
The Activity Log filters by **Actor** (*Me*, then the people, API keys and *System* that acted in the window shown) and
**Action** (what was done in it), beside its window, Entity and Department.

**Subtasks sit under their parent** on the Tasks list, a project's page and the sprint Planning page (spec §6.2, §6.3,
§6.15), indented one step per level. ▸/▾ beside a parent collapses its branch, and the browser remembers it (per user) when you come back; *Expand all*
and *Collapse all* sit above the table. With a filter on, a match shows under its parents, greyed when they don't match
themselves. A parent stays a normal task with its own editable values, and under each one a second line sums up its
subtasks: their statuses with counts, priorities, sprints, due date range, total estimate and people. Nothing is
stored, so counts and reports are unchanged.

**Long lists can be searched by typing** (spec §6.2). The task form's Project, Parent task and Requestee fields, the
recurring form's Project, the project form's Owner, the time card's *For*, the task page's dependency picker and the
asset form's Type and Location are dropdowns you can type into: click to see every option, or type part of a name, a
number (`P-26-0003`, `T-26-00012`) or an email to narrow the list. Parent task searches the project's open tasks as you
type, by title, number or department, so it copes with any number of tasks, and never offers the task's own subtasks; a
closed parent the task already has is shown with its status. A list page's filter with more
than 10 options works the same way, with *All*, *None*, *Me*, *Backlog* and *Not Planned* kept at the top while you
type. Every search box matches what you type literally: `%` and `_` are ordinary characters, not wildcards.

A task has a **type**, the kind of work it is: Meeting, Planning, Task (the default), Training, Audit, Change, Request
or Problem. It is chosen on the task form, shown as a coloured badge beside the title (a plain Task has none in the
lists) and is a filter on the Tasks list. A request flow's task step sets the type of the task it
creates, and `create_task`, `update_task` and `list_tasks` take it as `type`. A type is a label and nothing more: no
workflow comes with one.

A task can be created on someone else's behalf (spec §6.2.2). Besides its **assignees**, who do it, a task may have
a **requestee**, whom it is for; its creator is always the person who actually created it. With **Create tasks for
others** above Own, the task form shows a Requestee field under Assignees: anyone in your department at Department,
anyone at All (which badges the role company-wide). The requestee is emailed (as shipped - see
[Messages](#messages)) and the task counts as their own, so they can open, edit and plan it as its creator can,
wherever it is filed. The edit form changes or clears the
requestee, if your reach covers both the old and the new person. The task lists include your own tasks that other
departments hold - a request flow's task filed for you, say - with a Department column to tell them apart, and the
Tasks list's **Requestee** filter (*Me* first) narrows to the tasks created for one person. The shipped roles hold the permission at Own, so an admin gives
Department or All to the roles that need it (a helpdesk, a PA, a team lead).

Setting a task assigned to you to **Done** in the web UI (the status control on the task page, a task list or the
sprint board, or the edit form) asks first if you haven't logged any time on it and have no clock running on it
(spec §6.10); Cancel leaves the status as it was. On a shared task each assignee is asked about their own time. It's a
reminder, not a rule: nobody else is asked, and neither is MCP's `update_task`.

Setting a task to **Done** needs its **solution notes**: how it was resolved - what was done, the fix, the outcome
(spec §6.2.4). The notes are kept apart from the comment thread, which stays the place for discussion. Picking Done in
a status control opens a **Mark Done** dialog that asks for them. On the edit form a **Solution notes** box appears
under Status. Over MCP, `update_task` takes `solutionNotes`. Cancelled may carry notes too, for a reason, but doesn't
need them. A reopened task keeps its notes, and they are offered again when it is closed. The task page shows them in
a card under the description, and the search box finds a task by them. Tasks closed before solution notes existed
have none, and can still be edited without adding any.

The task clock (**Start Clock**) runs per task: each task page has its own, and leaving a page stops only that page's
clock (spec §6.10). On a task page, subtasks and linked tasks (Waiting on, Blocks) open in a new tab, so you can run
a clock on the task and on a subtask at the same time; overlapping time is logged on both. The page checks in every
minute; a clock whose page stops checking in (a crashed tab, a computer asleep) is stopped and logged up to its last
check-in.

**My Time** shows the time you logged between two dates, the last seven days by default. Its **Sprint** dropdown, beside
*From* and *To*, lists the active and completed sprints, newest first; picking one sets the dates to the sprint's first
and last days, and the dropdown names the sprint while the dates match it (spec §6.10). Each entry shows its task's
**Type** and **Sprint**: the sprint the task is in now, or *Backlog* / *Not Planned*. Above the entries it sets the time
you logged against the time you were available - *Logged 32h of 40h available · 80%* - in amber below the utilisation
target (see [Availability](#availability)). Its **Availability** button, top right, opens your own availability page.

A project is owned by one department, but someone whose role may create tasks in every department can file
tasks under it for other departments (unassigned, or assigned to someone in that department). Each such task
belongs to its own department, which sees and works it as usual; a department with tasks on another
department's project sees that project read-only, apart from its comment thread.

A project has its own **Comments** card, like a task's: anyone who can see the project reads the thread and
posts to it, the departments that only have tasks on it included, and an archived project still takes comments.

Web addresses starting `http://` or `https://` in the descriptions and comments of tasks, projects and assets, in a
task's solution notes and in a recurring task's description, are links that open in a new tab. The text is shown as typed; markdown isn't
rendered.

## Directory sign-in (LDAP / Active Directory)

Each user signs in with either a **local password** or their **company directory password** - a per-user setting under
**Admin > Users** (spec §6.13). Accounts are still created in Orbit first; a directory account alone grants nothing.

The directory sits behind the corporate firewall, so Orbit never talks to it. Instead an **Orbit Agent** - a small
service you run inside your network - connects *out* to Orbit over HTTPS and checks passwords on Orbit's behalf. No
inbound firewall ports. The agent has practically no settings; you register it like a GitHub Actions runner:

1. **Admin > Agents > New agent** gives you a one-time command:
   `Orbit.Agent configure --url https://<orbit> --token orbitreg_...`
2. Run it on the agent's machine, then `Orbit.Agent run` (or install it as a service). It shows as **Online**.
3. **Admin > Directory**: server, service account, search base, filter. **Test connection** runs through the agent
   against whatever is in the form, before you save or enable anything.
4. Set users' **Sign-in method** to *Directory (LDAP)*, or bring many people in at once with **Import from directory**.

Directory settings live in Orbit (the bind password encrypted) and are sent with each request, so nothing is ever
configured on the agent. A directory or agent outage shows "temporarily unavailable" and never locks anyone out. At
least one System Admin must keep a local password - enforced - so Orbit stays administrable when the directory is
down. Publishing and installing the agent: `deploy/README.md` section 7.

**Set the lockout against your AD policy before going live.** Each wrong password typed into Orbit is a real failed
bind in AD and counts towards AD's own lockout, so Orbit locks first: 3 attempts / 30 minutes by default
(`Security:Lockout:*`), which must stay *below* AD's threshold or Orbit becomes a way to lock people's Windows accounts
from the internet. Failed sign-ins are also limited per client address (`Security:LoginThrottle:*`), which needs your
reverse proxy to send `X-Forwarded-For`. A System Admin can **Unlock** a user from their page. Directory sign-in is
password-only - it bypasses any MFA on AD - and Orbit's own 2FA is opt-in. Details: `deploy/README.md` section 8,
spec §8.3.

```
dotnet run --project Orbit.Agent -- help
```

### Import from directory (take-on)

**Admin > Users > Import from directory** creates Orbit accounts for people already in AD, so a take-on of a hundred
staff isn't a hundred trips through *Create user* (spec §6.13.1). It needs directory sign-in enabled and an agent of
**version 1.1 or later** - older agents keep handling sign-ins but can't list, and the page says so. Reading managers
(below) needs **version 1.4 or later**; with an older agent everything else on the page still works.

1. **Load directory users.** The filter defaults to your sign-in filter with `*` for `{0}` (so it lists the people who
   could sign in); narrow it with `memberOf`, or narrow the search base to one OU. Up to 5,000 people per listing.
2. Each person's AD `department` (or another attribute you name) is matched to an Orbit department by name, ignoring
   case and spacing. **Departments that couldn't be linked** are listed with a head count: pick an Orbit department
   for each, or leave those people without one. Nothing is remembered and no department is created.
3. Tick people (filter the list, select all shown), choose **one role** for them, **Import ticked**. People already in
   Orbit, disabled in AD, without an email or sharing one with someone else can't be ticked, and say why.

Imported users sign in with their directory email and password. If the role needs a department and a ticked person
has none, nothing is imported until you choose one. Each account is audited as imported from the directory. After an
import the list is shown again under the result, with your department choices and role kept for the next people.

**Managers.** The listing also reads AD's `manager` attribute, and matches it to an Orbit user through the list: the
manager's own entry has to be in it (widen the filter or the search base if a manager shows as *Not in this list*) and
its email has to be an active Orbit user's.

- People you import are created with their manager - a manager ticked in the same import is created first.
- People **already in Orbit** whose manager differs from AD's are listed under **Managers that differ from the
  directory**. Tick the ones to change and **Update ticked managers**; nothing is ticked for you.
- A manager AD leaves blank, or names but Orbit can't match, never removes one set in Orbit.
- **Import ticked** and **Update ticked managers** are two buttons of one list: either keeps what you ticked and chose
  for the other.

Nothing happens by itself: Orbit follows AD only when you load the directory and act here.

## Claude / MCP

- Endpoint: `https://<host>/mcp` (Streamable HTTP, stateless)
- Auth: `Authorization: Bearer <api key>` - keys are issued under **Admin > API Keys** with a role and
  department, and are shown once.
- Tools: `create_task`, `get_task`, `list_tasks`, `update_task`, `add_comment`, `list_comments`, `log_time`, `get_attachment`,
  `add_dependency`, `remove_dependency`, `create_project`, `get_project`, `get_project_status`,
  `list_projects`, `update_project`, `list_activity`, `list_users`, `list_departments`, `get_critical_path`, `run_critical_path_analysis`,
  `list_assets`, `get_asset`, `create_asset`, `update_asset`, `record_asset_check`, `create_assets`, `update_assets`,
  `record_asset_checks`, `list_asset_types`, `list_asset_locations`, `get_asset_type`, `create_asset_type`, `update_asset_type`,
  `get_asset_location`, `create_asset_location`, `update_asset_location`.
- Comments: `add_comment` / `list_comments` take exactly one of `taskId`, `projectId` or `assetId`; `get_task`
  includes the thread, `get_project` and `get_asset` give a `commentCount`.
- Assets (spec §6.19): any `assetId` argument takes the GUID or, when the asset has one, its ERP asset number;
  `create_asset` takes an optional `idempotencyKey` so a retry can't register an asset twice; `create_asset` / `update_asset` take
  the type and location by id or name and property values by name. Types and locations are created and changed with `create_/update_asset_type` and
  `create_/update_asset_location` (Configure assets permission); a type's properties can be added and changed over MCP,
  all or nothing per call, but deleting one (which deletes its values) is web-UI only.
- Batches: `create_assets`, `update_assets` and `record_asset_checks` take up to 100 items per call, each with the
  single tool's arguments, so loading a spreadsheet of assets or a stock-take is one call instead of hundreds. Each item
  is saved or refused on its own, and the reply lists every item by index with `ok` and the asset's summary or the error,
  so only the refused items need sending again. Give each `create_assets` item its own `idempotencyKey` so the whole call
  can be retried safely; checks have no key, so resend only the checks that weren't recorded.
- A task can be about one asset: `create_task` / `update_task` take `assetId` (GUID or ERP asset number; `"none"`
  unlinks it on `update_task`), `list_tasks` filters on it, task results carry `assetId` and `asset`, and `get_asset`
  returns the asset's task history (`tasks`, with `tasksVisible` / `tasksNotVisible`). The key can link only an asset
  it can see that isn't disposed.
- A task has any number of assignees (spec §6.2.3): `create_task` / `update_task` take `assigneeIds`, an array of
  user ids from `list_users`. On `update_task` it is the complete new set - `[]` unassigns everyone, and leaving it out
  keeps the assignees as they are. Task results list `assignees` as `{ id, name, active }`; `list_tasks` filters on one
  `assigneeId` (the tasks that person is on) or on `unassigned`. **This replaced the single `assigneeId`** on
  `create_task` / `update_task` and the `assigneeId` / `assignee` fields in results. A caller that still passes
  `assigneeId` to those two tools gets no error: the argument is ignored and the task is saved without the assignment,
  so update any saved prompt, routine or script that names it.
- A task can be created on someone's behalf (spec §6.2.2): `create_task` / `update_task` take `requesteeId` (a user
  id from `list_users`; `"none"` clears it on `update_task`), `list_tasks` filters on it (`"none"` for the tasks
  created for nobody else, as `projectId` `"none"` lists the tasks on no project), and task results carry
  `requesteeId` and `requestee` beside the assignees. The key's **Create tasks for others** scope decides whom it may
  name; a key on the shipped grants (Own) can name nobody.
- Sprint planning (spec §6.3): `create_task`, `update_task` and `list_tasks` take `sprintId` as a sprint's id,
  `"backlog"` for the Backlog or `"none"` for Not Planned. `create_task` without one puts the task on the Backlog when
  it has a `projectId` and makes it Not Planned otherwise. Planning a task into a sprint needs the key's Plan tasks
  permission, on `create_task` as on `update_task`. **`update_task`'s `sprintId "none"` now means Not Planned**
  (it used to mean the backlog), so pass `"backlog"` to move a task to the Backlog. `list_tasks`'s `backlogOnly` lists
  the Backlog alone and is refused with any other `sprintId`. Task results, and the tasks `get_project` lists, carry
  `inBacklog` and `notPlanned` beside `sprintId`.
- Setting a task Done needs its solution notes (spec §6.2.4): `update_task` takes `solutionNotes`, how the task was
  resolved, and refuses `status: "Done"` without them unless the task already has some. They are optional for
  Cancelled and kept when omitted. An empty string clears them, which a Done task refuses. Task results carry
  `solutionNotes`, and `list_tasks search` matches them.
- Tasks can be subtasks (`parentTaskId`) and can depend on each other (`add_dependency`: FS, SS, FF or SF
  plus a lag in days, spec §6.15). Links gate status changes - the successor can't start / finish until the
  predecessor has - and a parent can't close while a subtask is open; `get_task` reports what a task is
  waiting on, and `get_project` returns the whole dependency list.
- Files attached to tasks and projects (spec §6.18) are listed by `get_task` / `get_project` and read with
  `get_attachment` - text as text, images as images, anything else as base64 - up to `Attachments:MaxMcpFileSizeMb`
  (default 5 MB); uploading is web-UI only.
- `log_time` logs time on a task (spec §6.10) for a named person (`userId` from `list_users`, never the Claude user):
  a duration in minutes (1-1440), a date (default today) and a note. The key's role needs **Log time** at Department
  scope for the task's department, or All; an `idempotencyKey` makes a retry return the entry already logged. It
  returns the entry and the task's total logged time against its estimate. Editing and deleting entries is web-UI only.

Every API write is stamped `Source = Api`, attributed to the `Claude` user and written to the audit log.
`create_task` accepts an `idempotencyKey` so retries do not create duplicates.
- `get_critical_path` returns the project's stored critical path analysis (spec §6.17) - planned completion against the target, project buffer status, the critical paths and every task's float - with `isStale` when the schedule has changed since; `run_critical_path_analysis` runs a fresh one. Claude should read these rather than work criticality out from raw tasks.

## Critical path analysis

A deliberate action, never automatic (spec §6.17): **Run critical path analysis** on a project page or its Gantt validates the plan, finds the critical and near-critical tasks and their float in *working days*, and compares the planned completion with the project's target date and its **required project buffer** (set on the project form). The Gantt then shows the critical path, the planned completion, the target and the buffer, and says when the schedule has changed since the analysis. The working week and public holidays live under **Admin > Working Calendar**; the thresholds (near-critical days, Amber/Red buffer percentages, hours per working day) are `CriticalPath:*` settings.

## Assets

The asset register (spec §6.19) - laptops, vehicles, tools, equipment - sits beside tasks and projects. Each
asset is managed by one department, which defines its own **asset types** (each with its own properties and check
interval) and **locations** under **Assets > Asset types / Locations**. An asset is named by its name and may carry
its number in the ERP asset register (optional - not every asset is on the ERP system - and unique ignoring case
when given); it can be held by any number of people in any department, and carries purchase
and warranty details, periodic **checks** (OK / issue found / not found - a check never changes the asset's
status), comments and files. Overdue checks, last checks that weren't OK, expiring warranties and assets still
held by deactivated users are flagged and filterable; disposing of an asset removes its holders.
Holders and the location can be changed straight from the asset's page, without opening the Edit form.
The ERP asset number and the serial number, when given, can't be reused: a serial number already on an asset that
isn't disposed is refused, ignoring case, so an item can be re-registered once its predecessor has been disposed of.
**Quick check** on the Assets list is for an audit walk with a barcode scanner: scan one serial number (or ERP asset
number) after another, and each records today's OK check on the asset without leaving the scan box.
**Copy** on an asset's page opens the Register form filled from that asset, for a batch of identical items: the ERP
asset number, serial number and holders are left blank, and a copy of a disposed asset starts Active.

**Tasks about an asset.** A task (or a recurring task) can name the asset it is about in its optional **Asset**
field, beside Project. The field is a type-ahead rather than a dropdown, so it copes with any size of register: type
part of a name, ERP number, serial number, make, model, holder or location and pick from the top 20 matches, or scan
the asset's label - an exact serial or ERP number followed by Enter picks it at once. It offers the assets you can
see (**View assets**), never disposed ones. The asset's page then has a **Tasks** card - its task history, open tasks
first - and the Tasks list can be filtered by asset. An asset with linked tasks can't be deleted; dispose of it
instead.

## Requests

**Requests** (spec §6.20, navbar link on **Log requests**) is where anyone asks a department for something. Pick a
tile (*Report a problem*, *Products*...), then a flow. A **flow** is a sequence of **steps** the department built:

- **Form** - questions, one at a time: text, number, date, a choice, how urgent it is (Low to Critical, each with
  what it means, which the builder can word for the question), files, an asset type, or an asset, project or person picked from a list the builder scoped (the
  department's, your own department's, the whole company's, or the assets you hold). An asset question that offers
  ten or fewer shows them all as buttons, each with its type and location, so you don't need to know what yours is
  called; with more, you search by name, number or serial. A panel beside the questions lists your answers so far,
  each with *Change*, and what happens next once the request is logged.
- **Approval** - ordered stages of approvers (a person, everyone with a role in a department or in the requester's
  own, the requester's manager, or the manager of the requester's department), any one or all of them; a decline
  ends it, and each decision may carry a comment. The two managers are whoever is set on the requester's user and
  on their department when the stage opens; with none set there is nobody to ask, and the step fails saying so
  until one is set and the step retried.
- **Task** - creates an Orbit task in a department, with its type, priority (fixed, or from an urgency answer), title
  and description filled from earlier answers, due date (none, the day the task is created, or a date answer),
  assignees set in advance or none, and the forms' files copied to it; done when the task is.
- **Action** - runs a script from the action library with the request's values.
- **Web page** - opens a page in a new tab; done when you open it.

Each step waits for the steps the builder chose (an approval's accept or decline can send the request down different
steps) and may use their values as tokens - `{{details.description}}` - in a task's title, a page's address or an
action's inputs. A task step's values include its task's number, assignees, who completed it and when, and its
solution notes (`{{fix.solution}}` for a step keyed `fix`). Logging a request fills in the first form and creates a numbered request (`R-26-00007`) filed with the
department; its page shows the steps as a timeline, what each is waiting for, and what you can do: fill in a form,
open a page, approve or decline. The request is complete when every step is. **Needs your action** on the Requests
page lists the forms, pages and approvals waiting for you (the Dashboard's **My waiting approvals** card repeats the
approvals); **Your requests** what you logged or were addressed in (at Department scope, your whole department's);
**Department requests** (needs **Manage requests**) everything filed with your department, where a manager can also
cancel a request or retry and skip a step that failed. The tasks a flow creates carry the source *Request* and link
back to their request; the Tasks list and `list_tasks` filter on the source.

Each department builds its own flows (**Admin > Request flows**, needs **Configure request flows**): categories with an
icon and colour, flows, and each flow's steps with their fields, stages, dependencies and settings, with a *Not set
up* badge until a flow can be offered. Each flow has an **On / Off** switch: a new flow starts off, so it isn't offered
until someone switches it on, and switching a flow off hides it from the Requests page for a while (archiving is for
good). Either way, requests already in progress carry on. A flow with requests in progress keeps its structure until
they finish, and nothing a request ever used can be deleted - archive it instead.

**Actions** (**Admin > Actions**, needs **Create actions**, which no shipped role has) are C# scripts (Roslyn) with
parameters that a flow's Action step binds to values. A script sees the request (`Request.Number`, the requester),
every value (`Values["step.field"]`), its inputs (`Inputs["key"]`), named database connections
(`Connections.Open("erp")` - Npgsql or SqlClient, from `Actions:Connections:*` on the server plus `orbit` for
Orbit's own database, or from the agent's `actions.json`), an `HttpClient`, `Log(...)` and a cancellation token.
It is compiled when saved. An action runs either on the Orbit server or on an **Orbit Agent** inside the network
(agent 1.2 or later), so a script can update an internal database without that database being reachable from Orbit.
Scripts run unsandboxed as the server or the agent's service account - that is what the permission guards - and the
audit log records a script's hash, never its text. A failed action (an exception, a compile error, the 120-second
limit) leaves the step for a manager to retry or skip.

## Nagios monitoring

Orbit watches **Nagios Core** instances and raises a task for each host or service that stays down longer than the
instance allows (spec §6.21). The instances are inside your network, so an **Orbit Agent** (1.3 or later) reads them
for Orbit; nothing is installed on the Nagios server and Orbit only ever *reads* it.

Under **Admin > Nagios** (needs **Manage Nagios monitoring**, which no shipped role has) an instance has:

- **Where it is and how to sign in**: the address you open Nagios with, as reachable from the agent's machine
  (`http://nagios.example/nagios/`), a username and password (stored encrypted, never shown again), and the one agent
  that can reach it. Give the Nagios user sight of every host and service and no command rights.
- **What raises a task**: the states (host *Down*, *Unreachable*; service *Critical*, *Warning*, *Unknown* - Down and
  Critical are ticked on a new instance), how many minutes a host and a service must have been in one, whether
  scheduled downtime and acknowledged problems are skipped (both on by default), how often to check, and the most
  new tasks one check may raise.
- **Where the tasks go**: a department, a priority, a due date (none, the day the task is raised or the day after, in
  UTC days) and the people each task is assigned to.

**Test connection** reads Nagios through the agent with what is on the form, saved or not, and lists every problem
Nagios reports with what a check would do about it. Use it before switching an instance on: problems already past
their threshold are raised at the first check.

**One down event raises one task.** Each host or service has at most one open *incident* (a unique index), and an
incident raises a task at most once, however many checks follow and whether the task is still open or not:

- Only a state Nagios has finished rechecking counts (a *hard* state), measured on Nagios' own clock.
- A service is never raised while its host is down - the host is - and gets a full threshold again once the host
  is back, so a host outage doesn't end in a burst of service tasks. The same after a downtime or an acknowledgement.
- If it goes down again while the earlier task is **still open**, that task gets a note instead of a second task.
- When Nagios reports it well again Orbit **adds a note and leaves the task open** for someone to close. A host or
  service Nagios no longer lists gets a note saying so.
- A check that can't be trusted - the agent offline, a wrong password, Nagios not updating its status - changes
  nothing and shows why on the instance.

The raised tasks carry the source *Nagios* (the Tasks list and `list_tasks` filter on it), are created
by *System*, and show the problem as Nagios last reported it, with a link to Nagios, to whoever can see the task.
That includes what the check says *now*: if its text changes while the problem lasts (another order joins the list),
nothing new is raised and no note is added, but the task page shows the latest text and when it was read. The task's
description keeps what Nagios said when the task was raised.

## Messages

Every email Orbit sends about its work is a **message** you can change (spec §6.7). Under **Admin > Messages** (needs
**Manage messages**, which no shipped role has) each message is sent on one event, may wait for one condition, goes to
one or more people relative to the event, and has a subject and body written as plain text with `{{values}}`:

| Event | Conditions | Can go to |
|---|---|---|
| Task created (form, MCP, recurring, Nagios, request flow) | always, has assignees, nobody assigned | assignees, requestee, creator, the department's members |
| Task assigned (people added to an existing task) | always | the people just assigned, assignees, requestee, creator |
| Requestee named | always | assignees, requestee, creator |
| Task closed (Done or Cancelled) | always, Done, Cancelled | assignees, requestee, creator, the department's members |
| Task commented on | always, by an assignee, by the requestee, by someone else | assignees, requestee, creator, the department's members |
| Task due soon (the daily due-date job) | always, has assignees, nobody assigned | assignees, requestee, creator, the department's members |
| Project created | always | the project's owner, the department's members |
| Project status changed (edit form, Archive, MCP) | always, put on hold, completed, archived, made active again | the project's owner, the department's members |
| Project owner changed | always | the project's owner (the new one), the department's members |
| Project commented on | always, by the owner, by someone else | the project's owner, the department's members |
| Request step waiting (a form, page or approval) | always | whoever it waits for, the requester |
| Approval decided | always, approved, declined | the requester |
| Action ran | always, succeeded, failed | the requester |
| Request finished | always, completed, declined, cancelled | the requester |

- **Nobody is emailed about what they did themselves**, and only active people with an address are emailed.
- **The department's members** are the active people of the task's or project's department who can see its tasks or
  projects.
- **Also to these addresses**: a message can list up to 20 more addresses, separated by `;` (`helpdesk@example.com;
  IT Support <it@example.com>`), for anyone the roles don't cover - a shared mailbox, a supplier. Each gets its own
  email whenever the message is sent, whoever acted, and a message may go only to listed addresses.
- **One email per address**: when several messages would reach someone for the same change, they get the most personal
  one (whoever a step waits for, then the people just assigned, the assignees, the requestee, the requester, the
  creator, the project's owner, the department's members, and last a listed address).
- A body is plain text: a blank line starts a paragraph and web addresses become links. **Preview** fills a message in
  with sample values. A value it can't use is refused when you save.
- Every task event offers the task's solution notes as `{{task.solution}}` (*none* when it has none), beside its
  title, description and the rest.

Orbit ships with eighteen messages, all on: the emails it always sent (assignment, created for you, named as
requestee, due soon, a request step waiting, a request finished) and the department on an unassigned task, the
requestee on a closed task, the requestee on an assignee's comment and the assignees on the requestee's, the
requester on an approval given or declined and on an action that ran, a project's owner when someone else creates it
for them, makes them its owner or comments on it, and the owner and the department when a project's status changes.
The requestee's closed-task email ends with the task's solution notes. Switch any off, change its words, or add more.

Emails are written to an **outbox** in the same save as the change, so nobody hears of a change that was rolled back,
and a job (`Jobs:EmailDispatch`, every 15 seconds) sends them, retrying one that fails. **Emails sent** lists the
latest, with the reason one failed. Orbit sends through **Brevo**, **Mailjet** or **Resend** once one is configured (see
[Sending email through Brevo](#sending-email-through-brevo), [through Mailjet](#sending-email-through-mailjet) and
[through Resend](#sending-email-through-resend)); until then it
only writes each email to the log, and the outbox shows them all the same. **Send test email** sends a short email to your own address straight away and shows why if it fails.

## Availability

Orbit knows when each person is available (spec §6.22), so the *Time utilisation* report and My Time can set the
time people logged against the time they had. A person's **work pattern** is the hours they are expected to work each
weekday (in quarter hours, `7.5` or `7,5`), in effect from a date until their next one, so a change from 1 March leaves
January's figures alone. Everyone starts on the organisation's working days times `CriticalPath:HoursPerWorkingDay`.
**Unavailable time** is a date range, all day or so many hours a day, with a reason (*Leave*, *Sick*, *Training*,
*Other*) and a note. Public holidays from **Admin > Working Calendar** come off everyone's day, and nobody counts as
available before their account existed or while it was deactivated.

The **Availability** page (**Admin > Availability**, under *Working Calendar*) shows the people you manage as a grid, a day per column for a week or a month: the hours
each is available, a reduced day shaded with its reason, a holiday greyed. Click a name for the person's page - their
pattern and its history, and their unavailable time - or a day to record unavailable time on it. **Manage
availability** decides who does what: at *Own* you record your own unavailable time, at *Department* you also set the
patterns of your department's people, at *All* anyone's. A reason and note are seen only by the person and whoever
manages them: reports and the activity log carry hours only. At *Own* there's no menu item: the *Availability* button
on My Time opens your own page. **Admin > Users** shows each person's weekly hours.

## Reports

**Reports** (spec §12, needs **View reports**; at Department scope it is fixed to your own department) takes a date
range and optional project and department filters (*Time utilisation* has no project filter), shows each report on screen and exports it to PDF:
*Closed count by person*, *Created count by person*, *Mean time to respond*, *Mean time to resolve*, and two time
reports:

- **Time utilisation** - of the time each person was available, how much they logged: the people of the department
  (by their home department) and all their time, on any department's task. Tiles for available, logged, utilisation,
  unlogged, tasks and estimate variance; logged against available per day (per week past two months, per month past
  a year), utilisation by person and where the time went by project, task type and source; every person's row,
  lowest utilisation first, flagged *Under 80%* below the target (`Reports:UtilisationTargetPercent`); a timesheet
  grid of logged against available per person per day; then every task worked on, most time first, with its
  estimate against all time logged on it to date. A **Sprint** dropdown beside the dates fills them with a sprint's,
  and a **Person** filter narrows it to one person. A task you can't open shows only its number and department. It
  replaced *Time spent*, which replaced *Time by person*; old links to either open this one.
- **Estimate accuracy** - tasks completed in the period, grouped by assignee: estimated against actual time, the
  variance, and how many ran over. Expand a row to see its tasks, largest overrun first.

A task with several assignees (spec §6.2.3) is under each of them in the reports grouped by assignee - closed count,
the two mean times, estimate accuracy and the project report's people - and counts once in the total, so the rows can
add up to more than it.

And one about projects:

- **Project status** - every project that was open at some point in the period or had work on it (tasks created or
  completed, time logged), closed ones included. Each row gives the status at the end of the period and any changes
  during it (read from the audit trail), progress, open, overdue and blocked tasks, tasks created and done in the
  period, time logged in the period and to date, estimated against actual time, and the target date with the project
  buffer from the latest critical path analysis. Expand a project for estimated and logged time by person and the tasks
  that are open or were worked on. A department filter picks the projects the department owns, with the whole
  project's figures. Owner and Assignee filters pick the projects a person owns, or has a task on that isn't
  cancelled. The figures still cover the whole project. The PDF is landscape. The report's project filter also lists
  archived projects.

And one about assets:

- **Asset status** - every asset in the register during the period (registered before its end and not disposed of
  before its start), disposed ones included, by type and by location: expand a type for its locations, or a location
  for its types. Each row gives the assets in each status at the end of the period (read from the audit trail; a
  disposal counts from its disposal date), those registered in the period, the value at cost held and disposed of, how
  many were checked in the period with checks overdue and last checks not OK at its end, and the linked tasks open now,
  created and done in the period with the time logged on them. Below, the assets with linked tasks, each expanding to
  its tasks. A department filter picks the assets the department manages; there is no project filter. The PDF is
  landscape.

And one about sprints, for the sprint review at sprint planning:

- **Sprint status** - one sprint, picked in place of a date range (the active sprint by default, or open it from the
  sprint page's **Report** button). It shows the tasks planned into the sprint by outcome: done, left open or
  cancelled. Beside them is the unplanned work, each task shown on its own project. *Not Planned* tasks were created,
  completed or logged against between the sprint's start and end dates. Backlog tasks worked on anyway - completed or
  logged against in those dates, though never planned into the sprint - are marked *From the Backlog*. Tasks of
  another sprint are marked with that sprint: a later sprint's worked on ahead, or an earlier one's finished task
  reopened or logged against. So every task worked on in the sprint shows somewhere.
  - Once the next sprint has started, the open tasks it handed on still show, marked with where they went. Tasks that
    came in from the sprint before are marked too.
  - A task that was already done when the sprint started is marked *Done before the sprint*: a planned one stayed in
    the sprint, and an unplanned one only had time logged in it.
  - Outcomes are each task's status when the sprint ended, read from its history, so changing a task later doesn't
    change a completed sprint's figures. A task closed then and open now is marked *Reopened since*.
  - The summary has tiles and seven charts: planned work outcome across the top, then tasks and time by project, by
    person and per day side by side (tasks per day counts the tasks finished each day). The time charts are split
    between planned, Not Planned and (when there is any) Backlog and other-sprint work. The projects charts count every
    task on its own project, unplanned ones too, so each project's time bar shows how much of its time was planned and
    how much wasn't. Past twelve projects or people,
    a chart keeps the ones with the most time and groups the rest into one bar, and the tasks and time charts side by
    side show the same ones. The tiles give the estimate left on the left-open tasks and how
    much of the sprint's time went on unplanned work (Not Planned, Backlog and other-sprint work).
  - Below the summary come a by-person table and one row per project, then No project for the tasks on none - the
    rows the projects charts draw (past twelve projects, the charts put the ones with the least time together). A
    project's row covers what was planned for it and the unplanned tasks worked on anyway, with lines splitting the
    unplanned part out of its progress, its left-open tasks (which don't go on to the next sprint) and its time. A chip
    beside each project's name shows its status now (in the PDF, after its department). Expand a row for its people
    and tasks: the planned ones first, then, under *Worked on, not planned into the sprint*, the rest.
  - Project and Assignee filters pick tasks, and the Project filter lists the projects with a row. The PDF is
    landscape, with the same charts.

## Configuration

See `Orbit.Web/appsettings.json` for defaults and `deploy/orbit.env.example` for the production environment
variables (`Database:ApplyMigrations`, `DataProtection:KeyRingPath`, `Jobs:*`, `Security:*`, `Agents:*`, `CriticalPath:*`, `Reports:*`, `Assets:*`, `Attachments:*`, `Actions:*`, `Nagios:*`, `Email:*`, `Seed:Admin:*`, `App:BaseUrl`).
`Jobs:Nagios:*` schedules the look for Nagios instances that are due (every minute; each instance has its own
interval), `Nagios:QueryTimeoutSeconds` caps an agent's read of one instance and `Nagios:StaleAfterSeconds` is how
old Nagios' own status data may be before a check is discarded.
`Actions:TimeoutSeconds` caps a request action's script, and `Actions:Connections:<name>:Provider` / `ConnectionString`
name the databases a script on the server may open; an agent's connections go in its own `actions.json` (deploy/README.md).
`App:BaseUrl` is also the address put into an agent's `configure` command, so it must be the public `https` URL.
`Reports:UtilisationTargetPercent` (80) is the share of a person's available time below which Time utilisation and
My Time flag them as under target; a value outside 1 to 100 falls back to 80, with a warning at startup.
Emails (see [Messages](#messages)) are sent from the outbox by `Jobs:EmailDispatch:*` (every 15 seconds) through
Identity's `IEmailSender`: `Email:Provider` is `Log` (the default, which only logs them), `Brevo`, `Mailjet` or `Resend`.
`Email:MaxAttempts` (6) is how many tries a failing email gets, `Email:KeepDays` (30) how long sent and failed ones
stay in the outbox, and `Email:BatchSize` (50) how many one run sends. `App:BaseUrl` is the address the emails link to.

### Sending email through Brevo

Orbit sends its emails (the outbox's, and Identity's password-reset emails) through Brevo's transactional email API.

1. In Brevo, authenticate the domain you will send from (*Senders, Domains & Dedicated IPs > Domains*, adding the
   DKIM and DMARC records it gives you), or at least verify the single sender address.
2. Create an API key (*SMTP & API > API Keys*, a v3 key starting `xkeysib-`). It is shown once.
3. Under *Security > Authorised IPs*, add the Orbit server's public address. Otherwise Brevo refuses its calls with a
   401, and Admin > Messages > Emails sent shows that as the error.
4. Set the settings, as environment variables in `/etc/orbit/orbit.env` in production, or
   `dotnet user-secrets set Email:Brevo:ApiKey ...` (on `Orbit.Web`) in development. Never put the key in
   `appsettings.json`:
   ```
   Email__Provider=Brevo
   Email__FromAddress=orbit@your-domain
   Email__FromName=Orbit
   Email__Brevo__ApiKey=xkeysib-...
   ```
5. Restart Orbit. It refuses to start with Brevo chosen and the key or a valid From address missing, and says which.
6. Press **Send test email** on Admin > Messages.

A refused email stays in the outbox with Brevo's reason (e.g. *Brevo refused the email (401 unauthorized): Key not
found*) and is tried again after 1, 5, 15 and 60 minutes, then every 4 hours, so emails held up by a setting go once
it is fixed. Brevo's free plan sends 300 emails a day. `Email:Brevo:TimeoutSeconds` (30) caps one send, and
`Email:Brevo:BaseUrl` defaults to `https://api.brevo.com/v3/`.

### Sending email through Mailjet

Orbit can send the same emails through Mailjet's Send API (v3.1) instead.

1. In Mailjet, add the address you will send from, or its whole domain, under *Account settings > Senders & domains*,
   and validate it. For a domain, also add the SPF and DKIM records Mailjet gives you.
2. Get the API key and its secret key (*Account settings > REST API*).
3. Set the settings, as environment variables in `/etc/orbit/orbit.env` in production, or with
   `dotnet user-secrets set` (on `Orbit.Web`) in development. Never put the keys in `appsettings.json`:
   ```
   Email__Provider=Mailjet
   Email__FromAddress=orbit@your-domain
   Email__FromName=Orbit
   Email__Mailjet__ApiKey=...
   Email__Mailjet__SecretKey=...
   ```
   An account Mailjet hosts in the US also sets `Email__Mailjet__BaseUrl=https://api.us.mailjet.com/v3.1/`.
4. Restart Orbit. It refuses to start with Mailjet chosen and either key or a valid From address missing, and says which.
5. Press **Send test email** on Admin > Messages.

A refused email stays in the outbox with Mailjet's reason (e.g. *Mailjet refused the email (401): API key
authentication/authorization failure. …* for wrong keys, or a `send-0008` error for a From address Mailjet hasn't
validated) and is retried as above. Mailjet's free plan sends 200 emails a day and 6,000 a month.
`Email:Mailjet:TimeoutSeconds` (30) caps one send, and `Email:Mailjet:BaseUrl` defaults to
`https://api.mailjet.com/v3.1/`.

### Sending email through Resend

Orbit can send the same emails through Resend's email API instead.

1. In Resend, add the domain you will send from (*Domains*) and add the DNS records it gives you until it shows as
   verified. Choose the domain's region when you add it (Ireland, `eu-west-1`, is the nearest to South Africa); Orbit
   uses the same API address whichever you choose.
2. Create an API key (*API Keys*, starting `re_`) with **Sending access**, limited to that domain. It is shown once.
3. Set the settings, as environment variables in `/etc/orbit/orbit.env` in production, or with
   `dotnet user-secrets set` (on `Orbit.Web`) in development. Never put the key in `appsettings.json`:
   ```
   Email__Provider=Resend
   Email__FromAddress=orbit@your-domain
   Email__FromName=Orbit
   Email__Resend__ApiKey=re_...
   ```
4. Restart Orbit. It refuses to start with Resend chosen and the key or a valid From address missing, and says which.
5. Press **Send test email** on Admin > Messages.

To try Resend before the domain is verified, set `Email__FromAddress=onboarding@resend.dev`. Resend then sends only
to the address of the Resend account's owner, so the test email works only for an Orbit admin with that address.

A refused email stays in the outbox with Resend's reason (e.g. *Resend refused the email (401 validation_error): API
key is invalid* for a wrong key, or a 403 `validation_error` for a domain Resend hasn't verified) and is retried as
above. Resend writes each email's plain-text part from its HTML. Resend's free plan sends 100 emails a day and 3,000 a
month, and any plan takes at most 10 requests a second; an email held back by either is retried like any other.
`Email:Resend:TimeoutSeconds` (30) caps one send, and `Email:Resend:BaseUrl` defaults to `https://api.resend.com/`.
