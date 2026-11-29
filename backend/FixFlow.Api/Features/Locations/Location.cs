using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Locations;

/// <summary>
/// One place in the tenant's location tree: a building, a floor in it, a room on that floor (D10: at most 3 levels;
/// a request may point at any level). Tenant-owned like Category.
/// </summary>
public class Location : ITenantOwned
{
    public const int NameMaxLength = 100;
    public const int MaxDepth = 3;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    /// <summary>null = a top-level place (a building).</summary>
    public Guid? ParentId { get; set; }
    public Location? Parent { get; set; }
    public required string Name { get; set; }
    /// <summary>An inactive place, and everything under it, can't be chosen for new requests (D25).</summary>
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

public class LocationConfiguration : IEntityTypeConfiguration<Location>
{
    public void Configure(EntityTypeBuilder<Location> b)
    {
        b.Property(l => l.Name).HasMaxLength(Location.NameMaxLength);
        // Names are unique among siblings ("Floor 1" exists in every building). HasFilter(null) removes EF's default
        // "ParentId IS NOT NULL" filter: SQL Server treats NULLs as equal in a unique index, so top-level names are
        // unique per tenant too.
        b.HasIndex(l => new { l.TenantId, l.ParentId, l.Name }).IsUnique().HasFilter(null);
        // Restrict: a place with children can't be deleted (the service answers 409 first).
        b.HasOne(l => l.Parent).WithMany().HasForeignKey(l => l.ParentId).OnDelete(DeleteBehavior.Restrict);
    }
}
