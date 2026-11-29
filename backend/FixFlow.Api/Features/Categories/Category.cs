using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FixFlow.Api.Features.Categories;

/// <summary>
/// A kind of maintenance work (Air conditioning, Plumbing, …), managed by the tenant's Supervisors (CLAUDE.md §17).
/// Tenant-owned: the global filter and the stamping interceptor apply without anything here (ADR 0002).
/// </summary>
public class Category : ITenantOwned
{
    public const int NameMaxLength = 100;

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    /// <summary>Inactive categories stay on old requests but can't be chosen for new ones (D25).</summary>
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

public class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.Property(c => c.Name).HasMaxLength(Category.NameMaxLength);
        // Unique per tenant, led by TenantId (CLAUDE.md §9.3.5). The collation makes it case- and accent-insensitive.
        b.HasIndex(c => new { c.TenantId, c.Name }).IsUnique();
    }
}

/// <summary>The starter set a new tenant is offered (CLAUDE.md §17), in the tenant's default language.</summary>
public static class DefaultCategories
{
    private static readonly string[] English =
        ["Air conditioning", "Electrical", "Plumbing", "IT", "Furniture", "Cleaning", "Security", "Other"];

    private static readonly string[] Arabic =
        ["تكييف", "كهرباء", "سباكة", "تقنية المعلومات", "أثاث", "نظافة", "أمن وسلامة", "أخرى"];

    public static IEnumerable<string> For(string language) => language == "ar" ? Arabic : English;
}
