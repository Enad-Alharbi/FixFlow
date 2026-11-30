using FixFlow.Api.Features.Categories;
using FixFlow.Api.Features.Locations;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Requests;

/// <summary>The MVP statuses (requirements §3). The allowed moves between them live in RequestService.Moves.</summary>
public enum RequestStatus { Submitted, Assigned, InProgress, Resolved, Closed, Rejected, Cancelled }

/// <summary>D8: the requester suggests one, the Supervisor sets the final one.</summary>
public enum RequestPriority { Low, Medium, High, Critical }

/// <summary>A reported problem: the centre of FixFlow. Tenant-owned (ADR 0002).</summary>
public class MaintenanceRequest : ITenantOwned
{
    public const int TitleMaxLength = 200;
    public const int TitleMinLength = 3;
    public const int DescriptionMaxLength = 4000;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    /// <summary>1, 2, 3, … per tenant; shown as REQ-000123.</summary>
    public int Number { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    /// <summary>Title and description normalized for Arabic-friendly search (ADR 0003). Set only by <see cref="SetText"/>.</summary>
    public string SearchText { get; private set; } = "";
    public RequestStatus Status { get; set; } = RequestStatus.Submitted;
    public RequestPriority SuggestedPriority { get; set; }
    /// <summary>null until a Supervisor sets it; until then the suggestion stands in.</summary>
    public RequestPriority? Priority { get; set; }

    public Guid RequesterId { get; set; }
    public ApplicationUser? Requester { get; set; }
    public Guid CategoryId { get; set; }
    public Category? Category { get; set; }
    /// <summary>Optional (D26): a tenant may not have built its location tree yet.</summary>
    public Guid? LocationId { get; set; }
    public Location? Location { get; set; }
    /// <summary>Every assignment, past and current (the current one has no EndedAt).</summary>
    public List<RequestAssignment> Assignments { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>Set by Resolve, cleared by Not fixed.</summary>
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>D11: 1–5, given once by the requester after Closed. null = not rated.</summary>
    public int? Rating { get; set; }
    public string? RatingComment { get; set; }
    public DateTimeOffset? RatedAt { get; set; }
    public const int RatingCommentMaxLength = 1000;

    public byte[] RowVersion { get; set; } = [];

    public bool IsTerminal => Status is RequestStatus.Closed or RequestStatus.Rejected or RequestStatus.Cancelled;

    public void SetText(string title, string description)
    {
        Title = title;
        Description = description;
        SearchText = Infrastructure.Data.SearchText.Normalize($"{title}\n{description}");
    }
}

public class MaintenanceRequestConfiguration : IEntityTypeConfiguration<MaintenanceRequest>
{
    public void Configure(EntityTypeBuilder<MaintenanceRequest> b)
    {
        b.ToTable("MaintenanceRequests");
        b.Property(r => r.Title).HasMaxLength(MaintenanceRequest.TitleMaxLength);
        b.Property(r => r.Description).HasMaxLength(MaintenanceRequest.DescriptionMaxLength);
        b.Property(r => r.SearchText); // nvarchar(max): title + description
        b.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.SuggestedPriority).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.Priority).HasConversion<string>().HasMaxLength(20);
        b.Property(r => r.RatingComment).HasMaxLength(MaintenanceRequest.RatingCommentMaxLength);
        b.Property(r => r.RowVersion).IsRowVersion();

        // The number is unique per tenant; the service allocates it under a lock, this index is the backstop.
        b.HasIndex(r => new { r.TenantId, r.Number }).IsUnique();
        b.HasIndex(r => new { r.TenantId, r.RequesterId });
        b.HasIndex(r => new { r.TenantId, r.Status });

        // Restrict everywhere: requests are history. Deleting a category, place or user never takes requests with it.
        b.HasOne(r => r.Requester).WithMany().HasForeignKey(r => r.RequesterId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(r => r.Location).WithMany().HasForeignKey(r => r.LocationId).OnDelete(DeleteBehavior.Restrict);
    }
}
