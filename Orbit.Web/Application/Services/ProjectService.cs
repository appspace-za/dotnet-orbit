using Microsoft.EntityFrameworkCore;
using Orbit.Application.Models;
using Orbit.Data;
using Orbit.Data.Entities;

namespace Orbit.Application.Services;

public sealed class ProjectService(NumberingService numbering, ApplicationDbContext db, IActorProvider actors, AuditService audit, NotificationService notifications)
{
    /// <summary>
    /// Projects the caller may see (projects.view, §6.5): every project at All; at Department the caller's own department's
    /// projects plus any project from another department that has tasks filed in the caller's department (§6.2.1); at Own the ones they own.
    /// </summary>
    public async Task<IReadOnlyList<ProjectListItem>> ListAsync(ProjectFilter f, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var q = Scoping.Projects(db.Projects.AsNoTracking().Include(p => p.Department).Include(p => p.Owner), actor);

        if (f.DepartmentId is Guid dept)
            q = q.Where(p => p.DepartmentId == dept);

        if (f.OwnerId is Guid owner)
            q = q.Where(p => p.OwnerId == owner);

        if (f.Status is ProjectStatus status)
            q = q.Where(p => p.Status == status);
        else if (!f.IncludeArchived)
            q = q.Where(p => p.Status != ProjectStatus.Archived);

        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var pattern = SqlLike.Contains(f.Search.Trim());
            q = q.Where(p => EF.Functions.ILike(p.Name, pattern, SqlLike.EscapeCharacter) || EF.Functions.ILike(p.Number, pattern, SqlLike.EscapeCharacter));
        }

        var rows = await q.OrderBy(p => p.Name).Select(p => new
        {
            Project = p,
            Total = p.Tasks.Count(),
            Open = p.Tasks.Count(t => t.Status != TaskItemStatus.Done && t.Status != TaskItemStatus.Cancelled),
            Done = p.Tasks.Count(t => t.Status == TaskItemStatus.Done)
        }).ToListAsync(ct);

        return rows.Select(r => new ProjectListItem(r.Project, r.Total, r.Open, r.Done)).ToList();
    }

    /// <summary>
    /// Who the Projects list's Owner filter offers (§6.1), by name: everyone who owns a project the caller may see, archived and
    /// shared ones included, so it gives away no name the list's Owner column doesn't. Deactivated owners stay, as their projects do.
    /// </summary>
    public async Task<IReadOnlyList<ReportPerson>> ListOwnersAsync(CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var visible = Scoping.Projects(db.Projects, actor);
        return await db.Users.AsNoTracking().Where(u => visible.Any(p => p.OwnerId == u.Id))
            .OrderBy(u => u.DisplayName)
            .Select(u => new ReportPerson(u.Id, u.DisplayName, u.IsActive))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Open projects within the caller's projects.view scope, for pickers - without the read-only shared ones (§6.2.1),
    /// which a task can't be filed under anyway. <paramref name="includeProjectId"/> adds one specific project regardless,
    /// so an edit form can keep a task on the project it is already on (e.g. a cross-department task).
    /// <paramref name="includeArchived"/> lists archived projects too, for the Reports filter, which looks back in time.
    /// </summary>
    public async Task<IReadOnlyList<Project>> ListOpenForPickerAsync(
        Guid? departmentId = null, Guid? includeProjectId = null, bool includeArchived = false, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var q = Scoping.Projects(db.Projects.AsNoTracking().Include(p => p.Department)
            .Where(p => includeArchived || p.Status != ProjectStatus.Archived), actor, includeShared: false);
        if (departmentId is Guid d) q = q.Where(p => p.DepartmentId == d);
        var list = await q.OrderBy(p => p.Department.Name).ThenBy(p => p.Name).ToListAsync(ct);
        if (includeProjectId is Guid keep && list.All(p => p.Id != keep))
        {
            var current = await db.Projects.AsNoTracking().Include(p => p.Department).FirstOrDefaultAsync(p => p.Id == keep, ct);
            if (current is not null) list.Add(current);
        }
        return list;
    }

    /// <summary>The department a project belongs to, for defaulting a new task's department; null if the project doesn't exist.</summary>
    public async Task<Guid?> GetDepartmentIdAsync(Guid projectId, CancellationToken ct = default)
    {
        await actors.GetAsync(ct);
        return await db.Projects.AsNoTracking().Where(p => p.Id == projectId)
            .Select(p => (Guid?)p.DepartmentId).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Project detail with all of its tasks. Visible to whoever may view the project (§6.5) and, read-only, to any
    /// department that has tasks filed under it. Tasks from other departments are listed but the per-task
    /// rules (<see cref="AccessPolicy.CanViewTask"/> etc.) still decide what the caller can open or change.
    /// </summary>
    public async Task<Project> GetAsync(Guid id, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var project = await db.Projects.AsNoTracking()
            .Include(p => p.Department)
            .Include(p => p.Owner)
            .Include(p => p.Tasks).ThenInclude(t => t.Department)
            .Include(p => p.Tasks).ThenInclude(t => t.Sprint)
            .Include(p => p.Tasks).ThenInclude(t => t.ParentTask)
            .Include(p => p.Tasks).ThenInclude(t => t.Asset)
            .Include(p => p.RecurringTaskDefinitions).ThenInclude(r => r.Department)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("Project not found.");
        var shared = actor.DepartmentId is Guid d && project.Tasks.Any(t => t.DepartmentId == d);
        AccessPolicy.Require(AccessPolicy.CanViewProject(actor, project, shared), "This project belongs to another department.");
        return project;
    }

    public async Task<ProjectStatusSummary> GetStatusAsync(Guid id, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var project = await db.Projects.AsNoTracking().Include(p => p.Department).Include(p => p.Owner)
            .FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("Project not found.");
        AccessPolicy.Require(AccessPolicy.CanViewProject(actor, project, await IsSharedWithAsync(id, actor, ct)),
            "This project belongs to another department.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var minutes = await db.TimeEntries.Where(e => e.Task.ProjectId == id).SumAsync(e => (int?)e.DurationMinutes, ct) ?? 0;
        var estimated = await db.Tasks.Where(t => t.ProjectId == id && t.Status != TaskItemStatus.Cancelled)
            .SumAsync(t => t.EstimateMinutes, ct) ?? 0;
        // One grouped query gives the per-department breakdown; the project-wide counts are its sums.
        var byDepartment = (await db.Tasks.Where(t => t.ProjectId == id)
            .GroupBy(t => new { t.DepartmentId, t.Department.Name })
            .Select(g => new
            {
                g.Key.DepartmentId,
                g.Key.Name,
                Todo = g.Count(t => t.Status == TaskItemStatus.Todo),
                InProgress = g.Count(t => t.Status == TaskItemStatus.InProgress),
                Waiting = g.Count(t => t.Status == TaskItemStatus.Waiting),
                Blocked = g.Count(t => t.Status == TaskItemStatus.Blocked),
                Done = g.Count(t => t.Status == TaskItemStatus.Done),
                Cancelled = g.Count(t => t.Status == TaskItemStatus.Cancelled),
                Overdue = g.Count(t => t.DueDate != null && t.DueDate < today
                    && t.Status != TaskItemStatus.Done && t.Status != TaskItemStatus.Cancelled)
            })
            .OrderBy(d => d.Name)
            .ToListAsync(ct))
            .Select(d => new DepartmentTaskCount(d.DepartmentId, d.Name, d.Todo, d.InProgress, d.Waiting, d.Blocked, d.Done, d.Cancelled, d.Overdue))
            .ToList();

        return new ProjectStatusSummary(project.Id, project.Name, project.Status, project.Department.Name, project.DepartmentId,
            project.Owner.DisplayName, project.TargetDate, project.RequiredBufferWorkingDays, byDepartment.Sum(d => d.Total),
            byDepartment.Sum(d => d.Todo), byDepartment.Sum(d => d.InProgress), byDepartment.Sum(d => d.Waiting), byDepartment.Sum(d => d.Blocked),
            byDepartment.Sum(d => d.Done), byDepartment.Sum(d => d.Cancelled), byDepartment.Sum(d => d.Overdue), minutes, estimated,
            byDepartment);
    }

    public async Task<Project> CreateAsync(ProjectInput input, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var name = RequireName(input.Name);
        var departmentId = input.DepartmentId ?? actor.DepartmentId
            ?? throw new ValidationException("A department is required (your role isn't scoped to one, so choose it explicitly).");
        AccessPolicy.Require(AccessPolicy.CanCreateProjectIn(actor, departmentId), "You don't have permission to create projects in this department.");
        var dept = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId, ct)
            ?? throw new NotFoundException("Department not found.");
        if (dept.IsArchived) throw new ValidationException($"Department \"{dept.Name}\" is archived.");

        var ownerId = input.OwnerId ?? actor.UserId
            ?? throw new ValidationException("An owner is required.");
        await ValidateOwnerAsync(ownerId, departmentId, ct);

        var now = DateTime.UtcNow;
        var project = new Project
        {
            Number = await numbering.NextAsync(NumberingService.ProjectPrefix, now, ct),
            Name = name,
            Description = Clean(input.Description),
            DepartmentId = departmentId,
            Status = input.Status,
            OwnerId = ownerId,
            TargetDate = input.TargetDate,
            RequiredBufferWorkingDays = CleanBuffer(input.RequiredBufferWorkingDays),
            CreatedAt = now,
            UpdatedAt = now
        };
        db.Projects.Add(project);
        audit.Add(actor, AuditEntity.Project, project.Id, AuditAction.Created, departmentId, project.Name,
            new { project.Number, project.Name, project.Status, project.OwnerId, project.TargetDate, project.RequiredBufferWorkingDays });
        // Its emails (§6.7) are saved with it.
        await notifications.ProjectCreatedAsync(project, actor, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(project.Id, ct);
    }

    public async Task<Project> UpdateAsync(Guid id, ProjectInput input, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var project = await db.Projects.Include(p => p.Department).Include(p => p.Owner)
            .FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("Project not found.");
        AccessPolicy.Require(AccessPolicy.CanViewProject(actor, project), "This project belongs to another department.");
        AccessPolicy.Require(AccessPolicy.CanEditProject(actor, project), "You don't have permission to edit this project.");

        var name = RequireName(input.Name);
        var departmentId = input.DepartmentId ?? project.DepartmentId;
        if (departmentId != project.DepartmentId)
        {
            AccessPolicy.Require(AccessPolicy.CanMoveProject(actor), "Moving a project to another department needs the Edit projects permission for all departments.");
            var dept = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == departmentId, ct)
                ?? throw new NotFoundException("Department not found.");
            if (dept.IsArchived) throw new ValidationException($"Department \"{dept.Name}\" is archived.");
        }
        var ownerId = input.OwnerId ?? project.OwnerId;
        await ValidateOwnerAsync(ownerId, departmentId, ct);

        var buffer = CleanBuffer(input.RequiredBufferWorkingDays);
        var changes = new ChangeSet()
            .TrackText("name", project.Name, name)
            .TrackText("description", project.Description, input.Description)
            .Track("departmentId", project.DepartmentId, departmentId)
            .Track("status", project.Status, input.Status)
            .Track("ownerId", project.OwnerId, ownerId)
            .Track("targetDate", project.TargetDate, input.TargetDate)
            .Track("requiredBufferWorkingDays", project.RequiredBufferWorkingDays, buffer);
        if (!changes.HasChanges) return project;

        var previousOwnerId = project.OwnerId;
        var previousStatus = project.Status;
        project.Name = name;
        project.Description = Clean(input.Description);
        project.Status = input.Status;
        project.OwnerId = ownerId;
        project.TargetDate = input.TargetDate;
        project.RequiredBufferWorkingDays = buffer;
        project.UpdatedAt = DateTime.UtcNow;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (changes.Contains("departmentId"))
        {
            // Tasks and definitions that sat in the project's own department move with it. Cross-department ones
            // (§6.2.1) were filed in their department deliberately and keep it.
            var previous = project.DepartmentId;
            project.DepartmentId = departmentId;
            await db.Tasks.Where(t => t.ProjectId == id && t.DepartmentId == previous)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.DepartmentId, departmentId), ct);
            await db.RecurringTaskDefinitions.Where(r => r.ProjectId == id && r.DepartmentId == previous)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.DepartmentId, departmentId), ct);
        }

        audit.Add(actor, AuditEntity.Project, project.Id,
            input.Status == ProjectStatus.Archived && changes.Contains("status") ? AuditAction.Archived : AuditAction.Updated,
            departmentId, project.Name, changes.Changes);
        // The emails it raises (§6.7) are saved with it, at most one per person for the whole save: a new owner told of that
        // isn't also told of the status.
        var told = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (changes.Contains("ownerId")) await notifications.ProjectOwnerChangedAsync(project, previousOwnerId, actor, told, ct);
        if (changes.Contains("status")) await notifications.ProjectStatusChangedAsync(project, previousStatus, actor, told, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(project.Id, ct);
    }

    /// <summary>Soft archive: tasks are kept.</summary>
    public async Task ArchiveAsync(Guid id, CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("Project not found.");
        AccessPolicy.Require(AccessPolicy.CanViewProject(actor, project), "This project belongs to another department.");
        AccessPolicy.Require(AccessPolicy.CanEditProject(actor, project), "You don't have permission to archive this project.");
        if (project.Status == ProjectStatus.Archived) return;

        var previous = project.Status;
        project.Status = ProjectStatus.Archived;
        project.UpdatedAt = DateTime.UtcNow;
        audit.Add(actor, AuditEntity.Project, project.Id, AuditAction.Archived, project.DepartmentId, project.Name,
            new { status = new { from = previous, to = ProjectStatus.Archived } });
        await notifications.ProjectStatusChangedAsync(project, previous, actor, ct: ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>True when the caller's department has tasks filed under the project (§6.2.1 shared visibility).</summary>
    private async Task<bool> IsSharedWithAsync(Guid projectId, Actor actor, CancellationToken ct) =>
        actor.DepartmentId is Guid d && await db.Tasks.AnyAsync(t => t.ProjectId == projectId && t.DepartmentId == d, ct);

    private static string RequireName(string? name)
    {
        var n = name?.Trim();
        if (string.IsNullOrEmpty(n)) throw new ValidationException("Name is required.");
        if (n.Length > 200) throw new ValidationException("Name must be 200 characters or fewer.");
        return n;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>The required project buffer (§6.17) is whole working days: null or 0 clears it; at most a year of working days.</summary>
    private static int? CleanBuffer(int? days)
    {
        if (days is null or 0) return null;
        if (days < 0) throw new ValidationException("The required project buffer can't be negative.");
        if (days > 260) throw new ValidationException("The required project buffer must be at most 260 working days.");
        return days;
    }

    private async Task ValidateOwnerAsync(Guid ownerId, Guid departmentId, CancellationToken ct)
    {
        var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == ownerId, ct)
            ?? throw new NotFoundException("Owner not found.");
        if (!owner.IsActive) throw new ValidationException("The owner must be an active user.");
        if (owner.IsSystemAccount) return; // API-created projects default to the Claude agent as owner.
        if (owner.DepartmentId == departmentId) return;
        // Like an assignee (§6.5): someone whose role sees tasks everywhere may own a project in any department.
        if (!await RoleResolver.HasScopeAsync(db, ownerId, Permission.TasksView, PermissionScope.All, ct))
            throw new ValidationException("The owner must belong to the project's department.");
    }
}
