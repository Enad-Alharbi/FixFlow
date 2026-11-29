using FixFlow.Api.Infrastructure.Data;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Features.Categories;

public record CategoryItem(Guid Id, string Name, bool IsActive);

public record SaveCategoryRequest(string? Name);

/// <summary>
/// The current tenant's categories. Every query goes through the global tenant filter, so another tenant's
/// category id is simply "not found" (404).
/// </summary>
public interface ICategoryService
{
    /// <summary>Sorted by name. Inactive ones only when asked (the Supervisor's management screen).</summary>
    Task<IReadOnlyList<CategoryItem>> ListAsync(bool includeInactive, CancellationToken cancellationToken);
    Task<Result<CategoryItem>> CreateAsync(SaveCategoryRequest request, CancellationToken cancellationToken);
    Task<Result<CategoryItem>> RenameAsync(Guid id, SaveCategoryRequest request, CancellationToken cancellationToken);
    Task<Result<CategoryItem>> SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken);
    Task<Result<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

public class CategoryService(FixFlowDbContext db, TimeProvider time) : ICategoryService
{
    public async Task<IReadOnlyList<CategoryItem>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
        await db.Categories.AsNoTracking()
            .Where(c => includeInactive || c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new CategoryItem(c.Id, c.Name, c.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<Result<CategoryItem>> CreateAsync(SaveCategoryRequest request, CancellationToken cancellationToken)
    {
        var category = new Category { Name = "", CreatedAt = time.GetUtcNow() };
        return await SaveNameAsync(category, request.Name, isNew: true, cancellationToken);
    }

    public async Task<Result<CategoryItem>> RenameAsync(Guid id, SaveCategoryRequest request, CancellationToken cancellationToken) =>
        await db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is { } category
            ? await SaveNameAsync(category, request.Name, isNew: false, cancellationToken)
            : ServiceError.NotFound();

    public async Task<Result<CategoryItem>> SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken)
    {
        var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (category is null) return ServiceError.NotFound();
        category.IsActive = active;
        await db.SaveChangesAsync(cancellationToken);
        return ToItem(category);
    }

    /// <summary>
    /// Deleting is for mistakes; a category that is no longer used is deactivated instead, so old requests keep it
    /// (D25). Requests arrive in Phase 7, which adds the 409 category.in_use check here.
    /// </summary>
    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (category is null) return ServiceError.NotFound();
        // Requests keep their category (D25): deactivate it instead. The foreign key refuses it too, if a request
        // arrives between this check and the delete.
        if (await db.MaintenanceRequests.AnyAsync(r => r.CategoryId == id, cancellationToken))
            return ServiceError.Conflict("category.in_use");
        db.Categories.Remove(category);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (DbErrors.IsForeignKeyViolation(e))
        {
            return ServiceError.Conflict("category.in_use");
        }
        return true;
    }

    private async Task<Result<CategoryItem>> SaveNameAsync(
        Category category, string? requested, bool isNew, CancellationToken cancellationToken)
    {
        var name = requested?.Trim() ?? "";
        if (name.Length is 0 or > Category.NameMaxLength)
            return new FieldErrors().Add("name", "category.name_invalid").ToError();
        // Case- and accent-insensitive through the database collation, like the unique index.
        if (await db.Categories.AnyAsync(c => c.Name == name && c.Id != category.Id, cancellationToken))
            return new FieldErrors().Add("name", "category.name_taken").ToError();

        category.Name = name;
        if (isNew) db.Categories.Add(category);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e))
        {
            return new FieldErrors().Add("name", "category.name_taken").ToError();
        }
        return ToItem(category);
    }

    private static CategoryItem ToItem(Category c) => new(c.Id, c.Name, c.IsActive);
}
