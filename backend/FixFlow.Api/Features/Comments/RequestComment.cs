using FixFlow.Api.Features.Attachments;
using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Comments;

/// <summary>
/// One message in a request's conversation (Phase 10). Internal ones (D12) are for Technicians and Supervisors only.
/// Never edited; the author can delete it, which keeps the row (DeletedAt) so the conversation keeps its shape, and
/// removes its files. Text, files, or both (D32): Body is empty for a files-only message.
/// </summary>
public class RequestComment : ITenantOwned
{
    public const int BodyMaxLength = 2000;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public MaintenanceRequest? Request { get; set; }
    public Guid AuthorId { get; set; }
    public ApplicationUser? Author { get; set; }
    public required string Body { get; set; }
    public bool IsInternal { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public List<RequestAttachment> Attachments { get; set; } = [];
}

public class RequestCommentConfiguration : IEntityTypeConfiguration<RequestComment>
{
    public void Configure(EntityTypeBuilder<RequestComment> b)
    {
        b.Property(c => c.Body).HasMaxLength(RequestComment.BodyMaxLength);
        b.HasOne(c => c.Request).WithMany().HasForeignKey(c => c.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(c => new { c.RequestId, c.CreatedAt });
    }
}

/// <summary>
/// Body is null once deleted, "" for a files-only message. Attachments is empty once deleted.
/// CanDelete: the caller wrote it and it is not deleted yet.
/// </summary>
public record CommentItem(
    Guid Id, RequestPerson Author, string? Body, bool IsInternal, DateTimeOffset CreatedAt, bool Deleted, bool CanDelete,
    IReadOnlyList<AttachmentItem> Attachments);

/// <summary>Sent as multipart/form-data with any number of "files". Internal: Technician or Supervisor only (D12).</summary>
public record CreateCommentRequest(string? Body, bool Internal);
