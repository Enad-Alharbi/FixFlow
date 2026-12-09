using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Notifications;

/// <summary>What happened, from the recipient's point of view. The frontend turns it into a sentence (D33).</summary>
public enum NotificationType
{
    /// <summary>A new request was reported (to Supervisors).</summary>
    RequestCreated,
    /// <summary>The recipient is now the request's technician.</summary>
    AssignedToYou,
    /// <summary>A technician was assigned to the recipient's request.</summary>
    TechnicianAssigned,
    /// <summary>A workflow move; <see cref="Notification.Action"/> names it (start, resolve, notFixed, ...).</summary>
    StatusChanged,
    CommentAdded,
}

/// <summary>
/// One notification for one person (D33). Facts only, no text: the request's number and title are read live, so they
/// are never stale. Written in the same save as the event it reports.
/// </summary>
public class Notification : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RecipientId { get; set; }
    public ApplicationUser? Recipient { get; set; }
    public Guid RequestId { get; set; }
    public MaintenanceRequest? Request { get; set; }
    public Guid ActorId { get; set; }
    public ApplicationUser? Actor { get; set; }
    public NotificationType Type { get; set; }
    /// <summary>The move's name (RequestActions) for StatusChanged; null otherwise.</summary>
    public string? Action { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.Property(n => n.Type).HasConversion<string>().HasMaxLength(30);
        b.Property(n => n.Action).HasMaxLength(20);
        b.HasOne(n => n.Recipient).WithMany().HasForeignKey(n => n.RecipientId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(n => n.Request).WithMany().HasForeignKey(n => n.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(n => n.Actor).WithMany().HasForeignKey(n => n.ActorId).OnDelete(DeleteBehavior.Restrict);
        // Every read is "my notifications, newest first", often unread only.
        b.HasIndex(n => new { n.TenantId, n.RecipientId, n.ReadAt, n.CreatedAt });
    }
}

public record NotificationRequest(Guid Id, int Number, string Title);

public record NotificationItem(
    Guid Id, NotificationType Type, string? Action, NotificationRequest Request, RequestPerson Actor,
    DateTimeOffset CreatedAt, bool Read);

public record NotificationQuery(bool UnreadOnly = false, int Page = 1, int PageSize = 20);

public record UnreadCount(int Count);
