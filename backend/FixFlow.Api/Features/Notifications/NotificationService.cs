using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;
using FixFlow.Api.Infrastructure.Http;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Features.Notifications;

/// <summary>The caller's own notifications only (D33): anyone else's id is simply "not found".</summary>
public interface INotificationService
{
    /// <summary>Newest first.</summary>
    Task<PagedResult<NotificationItem>> ListAsync(Guid userId, NotificationQuery query, CancellationToken cancellationToken);
    Task<UnreadCount> UnreadCountAsync(Guid userId, CancellationToken cancellationToken);
    /// <summary>Already read is fine; not the caller's is 404.</summary>
    Task<Result<bool>> MarkReadAsync(Guid userId, Guid id, CancellationToken cancellationToken);
    Task MarkAllReadAsync(Guid userId, CancellationToken cancellationToken);
}

// Two layers: the tenant filter (global) and RecipientId == the token's user (here).
public class NotificationService(FixFlowDbContext db, TimeProvider time) : INotificationService
{
    public async Task<PagedResult<NotificationItem>> ListAsync(Guid userId, NotificationQuery query, CancellationToken cancellationToken)
    {
        var (page, pageSize) = PagedResult<NotificationItem>.Clamp(query.Page, query.PageSize);
        var mine = Mine(userId);
        if (query.UnreadOnly) mine = mine.Where(n => n.ReadAt == null);
        var total = await mine.CountAsync(cancellationToken);
        var rows = await mine.OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(n => new
            {
                n.Id, n.Type, n.Action, n.CreatedAt, n.ReadAt,
                Request = new NotificationRequest(n.RequestId, n.Request!.Number, n.Request.Title),
                n.ActorId, ActorName = n.Actor!.DisplayName, n.Actor.IsDeleted, Erased = n.Actor.ErasedAt != null,
            })
            .ToListAsync(cancellationToken);
        return new PagedResult<NotificationItem>(
            [.. rows.Select(r => new NotificationItem(r.Id, r.Type, r.Action, r.Request,
                RequestService.Person(r.ActorId, r.ActorName, r.IsDeleted, r.Erased), r.CreatedAt, r.ReadAt != null))],
            page, pageSize, total);
    }

    public async Task<UnreadCount> UnreadCountAsync(Guid userId, CancellationToken cancellationToken) =>
        new(await Mine(userId).CountAsync(n => n.ReadAt == null, cancellationToken));

    public async Task<Result<bool>> MarkReadAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        // Keeps the first read time when it is marked again.
        var found = await Mine(userId).Where(n => n.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, n => n.ReadAt ?? now), cancellationToken);
        return found == 0 ? ServiceError.NotFound() : true;
    }

    public async Task MarkAllReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        await Mine(userId).Where(n => n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), cancellationToken);
    }

    private IQueryable<Notification> Mine(Guid userId) => db.Notifications.Where(n => n.RecipientId == userId);
}

/// <summary>
/// Adds notification rows to the context without saving: the caller's SaveChanges stores them together with the event,
/// so there is never one without the other (D33).
/// </summary>
public class NotificationWriter(FixFlowDbContext db, ITenantContext tenant, TimeProvider time)
{
    /// <param name="recipients">Null entries are ignored (e.g. no technician yet).</param>
    /// <param name="supervisors">Also every active Supervisor of the tenant.</param>
    public async Task AddAsync(
        NotificationType type, Guid requestId, Guid actorId, IEnumerable<Guid?> recipients, bool supervisors = false,
        string? action = null, CancellationToken cancellationToken = default)
    {
        var ids = recipients.OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0 && !supervisors) return;
        var tenantId = tenant.TenantId;
        // Users are not ITenantOwned (the Platform Admin has no tenant), so the tenant predicate is written out here.
        var to = await db.Users
            .Where(u => u.TenantId == tenantId && u.IsActive && !u.IsDeleted && u.Id != actorId
                && (ids.Contains(u.Id) || (supervisors && u.Role == UserRole.Supervisor)))
            .Select(u => u.Id).ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        db.Notifications.AddRange(to.Select(recipientId => new Notification
        {
            RecipientId = recipientId, RequestId = requestId, ActorId = actorId, Type = type, Action = action, CreatedAt = now,
        }));
    }
}
