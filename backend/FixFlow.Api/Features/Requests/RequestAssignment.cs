using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Requests;

/// <summary>
/// One period of a technician holding a request (Phase 8). Reassigning ends the current row and opens a new one, so
/// the history says who worked on it and when; D9 lets a technician keep read access to requests they held before.
/// </summary>
public class RequestAssignment : ITenantOwned
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public MaintenanceRequest? Request { get; set; }
    public Guid TechnicianId { get; set; }
    public ApplicationUser? Technician { get; set; }
    public Guid AssignedById { get; set; }
    public ApplicationUser? AssignedBy { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
    /// <summary>null = the current assignment.</summary>
    public DateTimeOffset? EndedAt { get; set; }
}

public class RequestAssignmentConfiguration : IEntityTypeConfiguration<RequestAssignment>
{
    public void Configure(EntityTypeBuilder<RequestAssignment> b)
    {
        b.HasOne(a => a.Request).WithMany(r => r.Assignments).HasForeignKey(a => a.RequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.Technician).WithMany().HasForeignKey(a => a.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(a => a.AssignedBy).WithMany().HasForeignKey(a => a.AssignedById).OnDelete(DeleteBehavior.Restrict);

        // At most one current assignment per request, enforced by the database too (the service checks first).
        // Named: EF otherwise treats it and the plain RequestId index below as one index.
        b.HasIndex(a => a.RequestId, "IX_RequestAssignments_Current").IsUnique().HasFilter("[EndedAt] IS NULL");
        // The history of one request (the filtered index above only holds current rows).
        b.HasIndex(a => a.RequestId);
        // A technician's queue and workload: their current rows.
        b.HasIndex(a => new { a.TenantId, a.TechnicianId, a.EndedAt });
    }
}
