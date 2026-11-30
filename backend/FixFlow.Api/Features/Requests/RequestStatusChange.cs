using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Requests;

/// <summary>
/// One move of a request from one status to another (requirements §3): who, when, and the reason or resolution note
/// when the move needs one. Written in the same save as the move itself, never edited.
/// </summary>
public class RequestStatusChange : ITenantOwned
{
    public const int NoteMaxLength = 1000;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public MaintenanceRequest? Request { get; set; }
    public RequestStatus FromStatus { get; set; }
    public RequestStatus ToStatus { get; set; }
    public Guid ChangedById { get; set; }
    public ApplicationUser? ChangedBy { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public string? Note { get; set; }
}

public class RequestStatusChangeConfiguration : IEntityTypeConfiguration<RequestStatusChange>
{
    public void Configure(EntityTypeBuilder<RequestStatusChange> b)
    {
        b.ToTable("RequestStatusHistory");
        b.Property(h => h.FromStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(h => h.ToStatus).HasConversion<string>().HasMaxLength(20);
        b.Property(h => h.Note).HasMaxLength(RequestStatusChange.NoteMaxLength);
        b.HasOne(h => h.Request).WithMany().HasForeignKey(h => h.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(h => h.ChangedBy).WithMany().HasForeignKey(h => h.ChangedById).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(h => h.RequestId);
    }
}
