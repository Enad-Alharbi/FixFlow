using FixFlow.Api.Features.Comments;
using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Attachments;

/// <summary>
/// A file on a request (Phase 10, D31): photos of the problem, evidence of the work, a PDF. Always sent as part of a
/// conversation message (D32), so it follows that message's visibility (internal) and is removed with it.
/// Only the metadata is in the database; the bytes are in <see cref="Infrastructure.Storage.IFileStorage"/> under a
/// name made from ids.
/// </summary>
public class RequestAttachment : ITenantOwned
{
    public const int FileNameMaxLength = 255;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public MaintenanceRequest? Request { get; set; }
    public Guid CommentId { get; set; }
    public RequestComment? Comment { get; set; }
    public Guid UploadedById { get; set; }
    public ApplicationUser? UploadedBy { get; set; }
    /// <summary>For display and the download name only; never used to build a path.</summary>
    public required string FileName { get; set; }
    /// <summary>Detected from the file's first bytes, not taken from the client.</summary>
    public required string ContentType { get; set; }
    public long Size { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Tenant first, so one tenant's files can be exported or deleted as a folder (CLAUDE.md §9.3).</summary>
    public string StoragePath => $"tenants/{TenantId}/requests/{RequestId}/{Id}";
}

public class RequestAttachmentConfiguration : IEntityTypeConfiguration<RequestAttachment>
{
    public void Configure(EntityTypeBuilder<RequestAttachment> b)
    {
        b.Ignore(a => a.StoragePath);
        b.Property(a => a.FileName).HasMaxLength(RequestAttachment.FileNameMaxLength);
        b.Property(a => a.ContentType).HasMaxLength(50);
        b.HasOne(a => a.Request).WithMany().HasForeignKey(a => a.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.Comment).WithMany(c => c.Attachments).HasForeignKey(a => a.CommentId)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.UploadedBy).WithMany().HasForeignKey(a => a.UploadedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(a => new { a.RequestId, a.CreatedAt });
    }
}

/// <summary>A file in a message; the message carries who sent it and when.</summary>
public record AttachmentItem(Guid Id, string FileName, string ContentType, long Size);

/// <summary>A file as it arrives in a form, before it is checked.</summary>
public record IncomingFile(Stream Content, string? FileName, long Length);

/// <summary>An open file to stream back to the caller.</summary>
public record AttachmentFile(Stream Content, string ContentType, string FileName);
