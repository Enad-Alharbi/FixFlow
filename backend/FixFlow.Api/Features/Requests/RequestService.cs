using System.Linq.Expressions;
using System.Text.RegularExpressions;
using FixFlow.Api.Features.Notifications;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;
using FixFlow.Api.Infrastructure.Http;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Features.Requests;

public interface IRequestService
{
    /// <summary>
    /// Newest first. A Requester sees their own, a Technician what they hold or held (D9), a Supervisor all of the
    /// tenant's (requirements §4).
    /// </summary>
    Task<PagedResult<RequestListItem>> ListAsync(RequestActor actor, RequestQuery query, CancellationToken cancellationToken);
    /// <summary>404 when the caller may not see it, whether or not it exists.</summary>
    Task<Result<RequestDetails>> GetAsync(RequestActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<RequestDetails>> CreateAsync(RequestActor actor, CreateRequestRequest request, CancellationToken cancellationToken);
    Task<Result<RequestDetails>> UpdateAsync(RequestActor actor, Guid id, UpdateRequestRequest request, CancellationToken cancellationToken);
    /// <summary>
    /// A status move from <see cref="RequestService.Moves"/>, allowed only when it is in the caller's actions now
    /// (otherwise 409 request.invalid_transition). Writes a history row in the same save.
    /// </summary>
    Task<Result<RequestDetails>> TransitionAsync(RequestActor actor, Guid id, TransitionRequest request, CancellationToken cancellationToken);
    /// <summary>D11: the owner, once, after Closed; otherwise 409 request.not_ratable.</summary>
    Task<Result<RequestDetails>> RateAsync(RequestActor actor, Guid id, RateRequest request, CancellationToken cancellationToken);
    /// <summary>Assign or reassign to an eligible technician (Supervisor). The request becomes Assigned.</summary>
    Task<Result<RequestDetails>> AssignAsync(RequestActor actor, Guid id, AssignRequest request, CancellationToken cancellationToken);
    /// <summary>The tenant's eligible technicians with their open workload, by name.</summary>
    Task<IReadOnlyList<TechnicianItem>> ListTechniciansAsync(CancellationToken cancellationToken);
}

public partial class RequestService(
    FixFlowDbContext db, ITenantContext tenant, TimeProvider time, NotificationWriter notifications) : IRequestService
{
    // "REQ-000123", "req123", "123": the request number. Anything else is searched as text.
    [GeneratedRegex(@"^(?:req-?)?0*(\d{1,9})$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberFormat();

    public async Task<PagedResult<RequestListItem>> ListAsync(RequestActor actor, RequestQuery query, CancellationToken cancellationToken)
    {
        var requests = Visible(actor).AsNoTracking();
        if (query.Status is { Length: > 0 } statuses) requests = requests.Where(r => statuses.Contains(r.Status));
        if (query.TechnicianId is { } technicianId)
            requests = requests.Where(r => r.Assignments.Any(a => a.EndedAt == null && a.TechnicianId == technicianId));
        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            int? number = NumberFormat().Match(search) is { Success: true } m ? int.Parse(m.Groups[1].Value) : null;
            var text = SearchText.Normalize(search);
            requests = requests.Where(r => (number != null && r.Number == number) || r.SearchText.Contains(text));
        }

        var (page, pageSize) = PagedResult<RequestListItem>.Clamp(query.Page, query.PageSize);
        var total = await requests.CountAsync(cancellationToken);
        var rows = await requests.OrderByDescending(r => r.Number) // numbers only grow, so this is "newest first"
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(ToRawRow).ToListAsync(cancellationToken);
        return new PagedResult<RequestListItem>(rows.Select(FromRaw).Select(r => new RequestListItem(
            r.Id, r.Number, r.Title, r.Status, r.SuggestedPriority, r.Priority, r.CategoryName, r.LocationPath,
            r.Requester, r.Technician, r.CreatedAt, r.UpdatedAt)).ToList(), page, pageSize, total);
    }

    public async Task<Result<RequestDetails>> GetAsync(RequestActor actor, Guid id, CancellationToken cancellationToken)
    {
        var row = await Visible(actor).AsNoTracking().Where(r => r.Id == id).Select(ToRawRow).SingleOrDefaultAsync(cancellationToken);
        if (row is null) return ServiceError.NotFound();

        var history = await db.RequestAssignments.AsNoTracking()
            .Where(a => a.RequestId == id)
            .OrderByDescending(a => a.AssignedAt)
            .Select(a => new
            {
                a.TechnicianId, TechnicianName = a.Technician!.DisplayName,
                TechnicianDeleted = a.Technician.IsDeleted, TechnicianErased = a.Technician.ErasedAt != null,
                a.AssignedById, AssignedByName = a.AssignedBy!.DisplayName,
                AssignedByDeleted = a.AssignedBy.IsDeleted, AssignedByErased = a.AssignedBy.ErasedAt != null,
                a.AssignedAt, a.EndedAt,
            })
            .ToListAsync(cancellationToken);
        var changes = await db.RequestStatusHistory.AsNoTracking()
            .Where(h => h.RequestId == id)
            .OrderByDescending(h => h.ChangedAt)
            .Select(h => new
            {
                h.FromStatus, h.ToStatus, h.ChangedById, Name = h.ChangedBy!.DisplayName,
                Deleted = h.ChangedBy.IsDeleted, Erased = h.ChangedBy.ErasedAt != null, h.ChangedAt, h.Note,
            })
            .ToListAsync(cancellationToken);
        return ToDetails(actor, FromRaw(row),
            history.Select(a => new AssignmentItem(
                Person(a.TechnicianId, a.TechnicianName, a.TechnicianDeleted, a.TechnicianErased),
                Person(a.AssignedById, a.AssignedByName, a.AssignedByDeleted, a.AssignedByErased),
                a.AssignedAt, a.EndedAt)).ToList(),
            changes.Select(h => new StatusChangeItem(
                h.FromStatus, h.ToStatus, Person(h.ChangedById, h.Name, h.Deleted, h.Erased), h.ChangedAt, h.Note)).ToList());
    }

    public async Task<Result<RequestDetails>> CreateAsync(RequestActor actor, CreateRequestRequest request, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var (title, description) = ValidateText(request.Title, request.Description, errors);
        if (request.SuggestedPriority is not { } priority || !Enum.IsDefined(priority))
            errors.Add("suggestedPriority", "request.priority_invalid");
        if (request.CategoryId is not { } categoryId || !await CategoryUsableAsync(categoryId, cancellationToken))
            errors.Add("categoryId", "request.category_invalid");
        if (request.LocationId is { } locationId && !await LocationUsableAsync(locationId, cancellationToken))
            errors.Add("locationId", "request.location_invalid");
        if (errors.Any) return errors.ToError();

        var tenantId = tenant.TenantId;
        var now = time.GetUtcNow();
        var strategy = db.Database.CreateExecutionStrategy();
        var id = await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear(); // a retry starts from the database
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // The tenant's row lock makes two requests created at the same instant take turns, so they never pick the
            // same next number. A lock, not a counter column: updating Tenants would bump its rowversion and make the
            // admin's open edit form fail with a conflict.
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM Tenants WITH (UPDLOCK, HOLDLOCK) WHERE Id = {tenantId}", cancellationToken);
            var number = (await db.MaintenanceRequests.MaxAsync(r => (int?)r.Number, cancellationToken) ?? 0) + 1;

            var created = new MaintenanceRequest
            {
                Title = "", Description = "", Number = number, RequesterId = actor.UserId,
                CategoryId = request.CategoryId!.Value, LocationId = request.LocationId,
                SuggestedPriority = request.SuggestedPriority!.Value,
                // A Supervisor reporting a problem is the one who decides its priority anyway.
                Priority = actor.Role == UserRole.Supervisor ? request.SuggestedPriority : null,
                CreatedAt = now, UpdatedAt = now,
            };
            created.SetText(title, description);
            db.MaintenanceRequests.Add(created); // gives created.Id its value
            await notifications.AddAsync(NotificationType.RequestCreated, created.Id, actor.UserId, [], supervisors: true,
                cancellationToken: cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return created.Id;
        });
        return await GetAsync(actor, id, cancellationToken);
    }

    public async Task<Result<RequestDetails>> UpdateAsync(
        RequestActor actor, Guid id, UpdateRequestRequest request, CancellationToken cancellationToken)
    {
        var entity = await Load(actor).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (entity is null) return ServiceError.NotFound();

        var actions = ActionsFor(actor, StateOf(entity));
        var canEdit = actions.Contains(RequestActions.Edit);
        var canTriage = actions.Contains(RequestActions.Triage);
        if (!canEdit && !canTriage) return ServiceError.Conflict("request.not_editable");

        // Version first: a stale form carries old values for fields someone else changed, which would otherwise look
        // like a field this caller may not edit.
        var rowVersion = DecodeRowVersion(request.RowVersion);
        if (rowVersion is null) return new FieldErrors().Add("rowVersion", "validation.required").ToError();
        if (!rowVersion.AsSpan().SequenceEqual(entity.RowVersion)) return ServiceError.Concurrency();

        var title = request.Title?.Trim() ?? "";
        var description = request.Description?.Trim() ?? "";
        var detailsChanged = title != entity.Title || description != entity.Description
            || request.SuggestedPriority != entity.SuggestedPriority;
        if ((detailsChanged && !canEdit) || (request.Priority != entity.Priority && !canTriage))
            return new ServiceError(StatusCodes.Status403Forbidden, "request.field_not_editable");

        var errors = new FieldErrors();
        if (canEdit)
        {
            ValidateText(request.Title, request.Description, errors);
            if (request.SuggestedPriority is not { } suggested || !Enum.IsDefined(suggested))
                errors.Add("suggestedPriority", "request.priority_invalid");
        }
        if (request.Priority is { } final && !Enum.IsDefined(final)) errors.Add("priority", "request.priority_invalid");
        // Only a changed category or place must be usable: one that was deactivated later stays on the request (D25).
        if (request.CategoryId != entity.CategoryId
            && (request.CategoryId is not { } categoryId || !await CategoryUsableAsync(categoryId, cancellationToken)))
            errors.Add("categoryId", "request.category_invalid");
        if (request.LocationId != entity.LocationId
            && request.LocationId is { } locationId && !await LocationUsableAsync(locationId, cancellationToken))
            errors.Add("locationId", "request.location_invalid");
        if (errors.Any) return errors.ToError();

        if (canEdit)
        {
            entity.SetText(title, description);
            entity.SuggestedPriority = request.SuggestedPriority!.Value;
        }
        entity.Priority = request.Priority;
        entity.CategoryId = request.CategoryId!.Value;
        entity.LocationId = request.LocationId;
        return await SaveAsync(actor, entity, rowVersion, cancellationToken);
    }

    public async Task<Result<RequestDetails>> TransitionAsync(
        RequestActor actor, Guid id, TransitionRequest request, CancellationToken cancellationToken)
    {
        var entity = await Load(actor).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (entity is null) return ServiceError.NotFound();
        var name = request.Action ?? "";
        var move = Moves.FirstOrDefault(m => m.Name == name).Move;
        if (move is null || !ActionsFor(actor, StateOf(entity)).Contains(name))
            return ServiceError.Conflict("request.invalid_transition");

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (move.NeedsNote && note is null) return new FieldErrors().Add("note", "request.note_required").ToError();
        if (note?.Length > RequestStatusChange.NoteMaxLength) return new FieldErrors().Add("note", "request.note_too_long").ToError();

        var now = time.GetUtcNow();
        Record(entity, move.To, actor, now, note);
        if (move.To == RequestStatus.Resolved) entity.ResolvedAt = now;
        if (name == RequestActions.NotFixed) entity.ResolvedAt = null;
        if (move.To == RequestStatus.Closed) entity.ClosedAt = now;
        // Supervisors hear about the moves that may need them: the fix failed, or the request was withdrawn (D33).
        await notifications.AddAsync(NotificationType.StatusChanged, entity.Id, actor.UserId,
            [entity.RequesterId, StateOf(entity).TechnicianId],
            supervisors: name is RequestActions.NotFixed or RequestActions.Cancel, action: name, cancellationToken);
        // No version from the client: the move table is the guard (a stale page's move is simply no longer allowed),
        // and the version loaded above still turns two moves at the same instant into one success and one 409.
        return await SaveAsync(actor, entity, rowVersion: null, cancellationToken);
    }

    public async Task<Result<RequestDetails>> RateAsync(RequestActor actor, Guid id, RateRequest request, CancellationToken cancellationToken)
    {
        var entity = await Load(actor).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (entity is null) return ServiceError.NotFound();
        if (!ActionsFor(actor, StateOf(entity)).Contains(RequestActions.Rate)) return ServiceError.Conflict("request.not_ratable");

        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        var errors = new FieldErrors();
        if (request.Stars is not (>= 1 and <= 5)) errors.Add("stars", "request.rating_invalid");
        if (comment?.Length > MaintenanceRequest.RatingCommentMaxLength) errors.Add("comment", "request.note_too_long");
        if (errors.Any) return errors.ToError();

        entity.Rating = request.Stars;
        entity.RatingComment = comment;
        entity.RatedAt = time.GetUtcNow();
        return await SaveAsync(actor, entity, rowVersion: null, cancellationToken);
    }

    public async Task<Result<RequestDetails>> AssignAsync(
        RequestActor actor, Guid id, AssignRequest request, CancellationToken cancellationToken)
    {
        var rowVersion = DecodeRowVersion(request.RowVersion);
        var strategy = db.Database.CreateExecutionStrategy();
        var result = await strategy.ExecuteAsync<Result<bool>>(async () =>
        {
            db.ChangeTracker.Clear(); // a retry starts from the database
            var entity = await Load(actor).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
            if (entity is null) return ServiceError.NotFound();
            if (!ActionsFor(actor, StateOf(entity)).Contains(RequestActions.Assign))
                return ServiceError.Conflict("request.invalid_transition");
            if (rowVersion is null) return new FieldErrors().Add("rowVersion", "validation.required").ToError();
            if (!rowVersion.AsSpan().SequenceEqual(entity.RowVersion)) return ServiceError.Concurrency();
            if (request.TechnicianId is not { } technicianId || !await TechnicianEligibleAsync(technicianId, cancellationToken))
                return new FieldErrors().Add("technicianId", "request.technician_invalid").ToError();

            var current = entity.Assignments.SingleOrDefault();
            if (current?.TechnicianId == technicianId) return ServiceError.Conflict("request.already_assigned");

            var now = time.GetUtcNow();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // Two saves in one transaction: the current row must be ended before the new one is inserted, or the
            // "one current assignment" index refuses the insert. The first save also checks the request's version,
            // so of two Supervisors assigning at once, the second gets a conflict.
            // Reassigning an Assigned request is not a status move; the assignment history records it.
            if (entity.Status != RequestStatus.Assigned) Record(entity, RequestStatus.Assigned, actor, now, note: null);
            entity.UpdatedAt = now;
            db.Entry(entity).Property(r => r.RowVersion).OriginalValue = rowVersion;
            if (current is not null) current.EndedAt = now;
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                db.RequestAssignments.Add(new RequestAssignment
                {
                    RequestId = entity.Id, TechnicianId = technicianId, AssignedById = actor.UserId, AssignedAt = now,
                });
                await notifications.AddAsync(NotificationType.AssignedToYou, entity.Id, actor.UserId, [technicianId],
                    cancellationToken: cancellationToken);
                await notifications.AddAsync(NotificationType.TechnicianAssigned, entity.Id, actor.UserId, [entity.RequesterId],
                    cancellationToken: cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ServiceError.Concurrency();
            }
            catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e))
            {
                return ServiceError.Concurrency(); // another assignment won the race
            }
            return true;
        });
        return result.IsSuccess ? await GetAsync(actor, id, cancellationToken) : result.Error!;
    }

    public async Task<IReadOnlyList<TechnicianItem>> ListTechniciansAsync(CancellationToken cancellationToken) =>
        await EligibleTechnicians()
            .OrderBy(u => u.DisplayName)
            .Select(u => new TechnicianItem(u.Id, u.DisplayName, db.RequestAssignments.Count(a =>
                a.TechnicianId == u.Id && a.EndedAt == null
                && (a.Request!.Status == RequestStatus.Assigned || a.Request.Status == RequestStatus.InProgress))))
            .ToListAsync(cancellationToken);

    // ---- Rules ----

    /// <summary>
    /// Active, not deleted or erased, Technician role, in THIS tenant. Users have no tenant filter (sign-in needs them
    /// before a tenant is known, ADR 0002), so the tenant predicate is explicit here.
    /// </summary>
    private IQueryable<ApplicationUser> EligibleTechnicians()
    {
        var tenantId = tenant.TenantId;
        return db.Users.Where(u => u.TenantId == tenantId && u.Role == UserRole.Technician
            && u.IsActive && !u.IsDeleted && u.ErasedAt == null);
    }

    private Task<bool> TechnicianEligibleAsync(Guid id, CancellationToken cancellationToken) =>
        EligibleTechnicians().AnyAsync(u => u.Id == id, cancellationToken);

    private IQueryable<MaintenanceRequest> Visible(RequestActor actor) => actor.Role switch
    {
        UserRole.Supervisor => db.MaintenanceRequests,
        UserRole.Requester => db.MaintenanceRequests.Where(r => r.RequesterId == actor.UserId),
        // D9: what they hold now, and read access to what they held before.
        UserRole.Technician => db.MaintenanceRequests.Where(r => r.Assignments.Any(a => a.TechnicianId == actor.UserId)),
        _ => db.MaintenanceRequests.Where(r => false),
    };

    /// <summary>A visible request with its current assignment loaded (the technician's moves depend on it).</summary>
    private IQueryable<MaintenanceRequest> Load(RequestActor actor) =>
        Visible(actor).Include(r => r.Assignments.Where(a => a.EndedAt == null));

    /// <summary>What the rules look at.</summary>
    private record State(Guid RequesterId, Guid? TechnicianId, RequestStatus Status, bool Rated);

    private static State StateOf(MaintenanceRequest r) =>
        new(r.RequesterId, r.Assignments.SingleOrDefault(a => a.EndedAt == null)?.TechnicianId, r.Status, r.Rating != null);

    internal enum Party { Owner, Supervisor, CurrentTechnician }

    internal record Move(RequestStatus From, RequestStatus To, Party By, bool NeedsNote);

    /// <summary>
    /// Requirements §3: every status move, from where, to where, by whom. Assign is the one move kept apart, because it
    /// starts from three statuses and needs a technician (<see cref="AssignAsync"/>).
    /// </summary>
    internal static readonly (string Name, Move Move)[] Moves =
    [
        (RequestActions.Cancel, new(RequestStatus.Submitted, RequestStatus.Cancelled, Party.Owner, NeedsNote: false)),
        (RequestActions.Reject, new(RequestStatus.Submitted, RequestStatus.Rejected, Party.Supervisor, NeedsNote: true)),
        (RequestActions.Start, new(RequestStatus.Assigned, RequestStatus.InProgress, Party.CurrentTechnician, NeedsNote: false)),
        (RequestActions.Resolve, new(RequestStatus.InProgress, RequestStatus.Resolved, Party.CurrentTechnician, NeedsNote: true)),
        (RequestActions.Confirm, new(RequestStatus.Resolved, RequestStatus.Closed, Party.Owner, NeedsNote: false)),
        (RequestActions.Close, new(RequestStatus.Resolved, RequestStatus.Closed, Party.Supervisor, NeedsNote: false)),
        (RequestActions.NotFixed, new(RequestStatus.Resolved, RequestStatus.InProgress, Party.Owner, NeedsNote: true)),
    ];

    /// <summary>The single place that says who may do what to a request right now.</summary>
    private static string[] ActionsFor(RequestActor actor, State s)
    {
        var owner = s.RequesterId == actor.UserId;
        var supervisor = actor.Role == UserRole.Supervisor;
        var actions = new List<string>();
        if (owner && s.Status == RequestStatus.Submitted) actions.Add(RequestActions.Edit);
        if (supervisor && s.Status is not (RequestStatus.Closed or RequestStatus.Rejected or RequestStatus.Cancelled))
            actions.Add(RequestActions.Triage);
        if (supervisor && s.Status is RequestStatus.Submitted or RequestStatus.Assigned or RequestStatus.InProgress)
            actions.Add(RequestActions.Assign);
        foreach (var (name, move) in Moves)
        {
            var allowed = move.By switch
            {
                Party.Owner => owner,
                // On their own request a Supervisor acts as the owner: Cancel rather than Reject, Confirm rather than Close.
                Party.Supervisor => supervisor && !owner,
                Party.CurrentTechnician => s.TechnicianId == actor.UserId,
                _ => false,
            };
            if (allowed && move.From == s.Status) actions.Add(name);
        }
        if (owner && s.Status == RequestStatus.Closed && !s.Rated) actions.Add(RequestActions.Rate);
        // A technician who held it before reads along (D9) but no longer writes; a finished request's conversation is closed.
        if ((owner || supervisor || s.TechnicianId == actor.UserId)
            && s.Status is not (RequestStatus.Closed or RequestStatus.Rejected or RequestStatus.Cancelled))
            actions.Add(RequestActions.Comment);
        return [.. actions];
    }

    /// <summary>Moves the request and adds the history row; the caller saves both together.</summary>
    private void Record(MaintenanceRequest entity, RequestStatus to, RequestActor actor, DateTimeOffset now, string? note)
    {
        db.RequestStatusHistory.Add(new RequestStatusChange
        {
            RequestId = entity.Id, FromStatus = entity.Status, ToStatus = to, ChangedById = actor.UserId, ChangedAt = now, Note = note,
        });
        entity.Status = to;
    }

    private static (string Title, string Description) ValidateText(string? title, string? description, FieldErrors errors)
    {
        var t = title?.Trim() ?? "";
        var d = description?.Trim() ?? "";
        if (t.Length is < MaintenanceRequest.TitleMinLength or > MaintenanceRequest.TitleMaxLength)
            errors.Add("title", "request.title_invalid");
        if (d.Length is 0 or > MaintenanceRequest.DescriptionMaxLength) errors.Add("description", "request.description_invalid");
        return (t, d);
    }

    // Both go through the tenant filter: another tenant's id is simply "not usable", like an id that doesn't exist.
    private Task<bool> CategoryUsableAsync(Guid id, CancellationToken cancellationToken) =>
        db.Categories.AnyAsync(c => c.Id == id && c.IsActive, cancellationToken);

    /// <summary>Active, and so is every place above it (D25: an inactive building hides its floors and rooms).</summary>
    private Task<bool> LocationUsableAsync(Guid id, CancellationToken cancellationToken) =>
        db.Locations.AnyAsync(l => l.Id == id && l.IsActive
            && (l.Parent == null || (l.Parent.IsActive && (l.Parent.Parent == null || l.Parent.Parent.IsActive))),
            cancellationToken);

    private async Task<Result<RequestDetails>> SaveAsync(
        RequestActor actor, MaintenanceRequest entity, byte[]? rowVersion, CancellationToken cancellationToken)
    {
        entity.UpdatedAt = time.GetUtcNow();
        // Optimistic concurrency: the UPDATE only matches if the row still has the version the user read.
        if (rowVersion is not null) db.Entry(entity).Property(r => r.RowVersion).OriginalValue = rowVersion;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceError.Concurrency();
        }
        catch (DbUpdateException e) when (DbErrors.IsForeignKeyViolation(e))
        {
            return ServiceError.Concurrency(); // the category or place was deleted between the check and the save
        }
        return await GetAsync(actor, entity.Id, cancellationToken);
    }

    // ---- Shape ----

    private record Row(
        Guid Id, int Number, string Title, string Description, RequestStatus Status,
        RequestPriority SuggestedPriority, RequestPriority? Priority, Guid CategoryId, string CategoryName,
        Guid? LocationId, string[] LocationPath, RequestPerson Requester, RequestPerson? Technician,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ResolvedAt, DateTimeOffset? ClosedAt,
        int? Rating, string? RatingComment, DateTimeOffset? RatedAt, byte[] RowVersion);

    private record RawRow(
        Guid Id, int Number, string Title, string Description, RequestStatus Status,
        RequestPriority SuggestedPriority, RequestPriority? Priority, Guid CategoryId, string CategoryName,
        Guid? LocationId, string? Room, string? Floor, string? Building,
        Guid RequesterId, string RequesterName, bool RequesterDeleted, bool RequesterErased,
        Guid? TechnicianId, string? TechnicianName, bool? TechnicianDeleted, bool? TechnicianErased,
        DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? ResolvedAt, DateTimeOffset? ClosedAt,
        int? Rating, string? RatingComment, DateTimeOffset? RatedAt, byte[] RowVersion);

    // One SQL query with joins up the (at most 3-level) location tree and small subqueries for the current technician;
    // the path and the people are assembled in memory.
    private static readonly Expression<Func<MaintenanceRequest, RawRow>> ToRawRow = r => new RawRow(
        r.Id, r.Number, r.Title, r.Description, r.Status, r.SuggestedPriority, r.Priority, r.CategoryId, r.Category!.Name,
        r.LocationId, r.Location!.Name, r.Location.Parent!.Name, r.Location.Parent.Parent!.Name,
        r.RequesterId, r.Requester!.DisplayName, r.Requester.IsDeleted, r.Requester.ErasedAt != null,
        r.Assignments.Where(a => a.EndedAt == null).Select(a => (Guid?)a.TechnicianId).FirstOrDefault(),
        r.Assignments.Where(a => a.EndedAt == null).Select(a => a.Technician!.DisplayName).FirstOrDefault(),
        r.Assignments.Where(a => a.EndedAt == null).Select(a => (bool?)a.Technician!.IsDeleted).FirstOrDefault(),
        r.Assignments.Where(a => a.EndedAt == null).Select(a => (bool?)(a.Technician!.ErasedAt != null)).FirstOrDefault(),
        r.CreatedAt, r.UpdatedAt, r.ResolvedAt, r.ClosedAt, r.Rating, r.RatingComment, r.RatedAt, r.RowVersion);

    private static Row FromRaw(RawRow r) => new(
        r.Id, r.Number, r.Title, r.Description, r.Status, r.SuggestedPriority, r.Priority, r.CategoryId, r.CategoryName,
        r.LocationId, new[] { r.Building, r.Floor, r.Room }.OfType<string>().ToArray(),
        Person(r.RequesterId, r.RequesterName, r.RequesterDeleted, r.RequesterErased),
        r.TechnicianId is { } technicianId
            ? Person(technicianId, r.TechnicianName!, r.TechnicianDeleted == true, r.TechnicianErased == true)
            : null,
        r.CreatedAt, r.UpdatedAt, r.ResolvedAt, r.ClosedAt, r.Rating, r.RatingComment, r.RatedAt, r.RowVersion);

    /// <summary>An erased user keeps no name; a soft-deleted or erased one is marked removed (CLAUDE.md §7.4).</summary>
    internal static RequestPerson Person(Guid id, string name, bool deleted, bool erased) =>
        new(id, erased ? null : name, deleted || erased);

    private static RequestDetails ToDetails(
        RequestActor actor, Row r, IReadOnlyList<AssignmentItem> assignments, IReadOnlyList<StatusChangeItem> history) => new(
        r.Id, r.Number, r.Title, r.Description, r.Status, r.SuggestedPriority, r.Priority,
        r.CategoryId, r.CategoryName, r.LocationId, r.LocationPath, r.Requester, r.Technician, r.CreatedAt, r.UpdatedAt,
        r.ResolvedAt, r.ClosedAt,
        r.Rating is { } stars ? new RatingItem(stars, r.RatingComment, r.RatedAt!.Value) : null,
        Convert.ToBase64String(r.RowVersion),
        ActionsFor(actor, new State(r.Requester.Id, r.Technician?.Id, r.Status, r.Rating != null)),
        assignments, history);

    private static byte[]? DecodeRowVersion(string? value)
    {
        var buffer = new byte[8];
        return value is not null && Convert.TryFromBase64String(value, buffer, out var written) && written == 8 ? buffer : null;
    }
}
