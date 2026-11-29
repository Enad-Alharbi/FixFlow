using FixFlow.Api.Infrastructure.Data;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Features.Locations;

/// <summary>A flat row; the client builds the tree from ParentId (at most a few hundred rows per tenant).</summary>
public record LocationItem(Guid Id, Guid? ParentId, string Name, bool IsActive);

/// <summary>ParentId is read on create only: places are renamed, not moved.</summary>
public record SaveLocationRequest(string? Name, Guid? ParentId);

public interface ILocationService
{
    Task<IReadOnlyList<LocationItem>> ListAsync(bool includeInactive, CancellationToken cancellationToken);
    Task<Result<LocationItem>> CreateAsync(SaveLocationRequest request, CancellationToken cancellationToken);
    Task<Result<LocationItem>> RenameAsync(Guid id, SaveLocationRequest request, CancellationToken cancellationToken);
    Task<Result<LocationItem>> SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken);
    /// <summary>Only a place with nothing under it (409 location.has_children) that no request points at (409 location.in_use).</summary>
    Task<Result<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

public class LocationService(FixFlowDbContext db, TimeProvider time) : ILocationService
{
    /// <summary>
    /// Without inactive rows, a place under an inactive parent is left out too: only places that can be chosen.
    /// </summary>
    public async Task<IReadOnlyList<LocationItem>> ListAsync(bool includeInactive, CancellationToken cancellationToken)
    {
        var all = await db.Locations.AsNoTracking()
            .OrderBy(l => l.Name)
            .Select(l => new LocationItem(l.Id, l.ParentId, l.Name, l.IsActive))
            .ToListAsync(cancellationToken);
        if (includeInactive) return all;

        var byId = all.ToDictionary(l => l.Id);
        bool Usable(LocationItem l) => l.IsActive && (l.ParentId is not { } p || (byId.TryGetValue(p, out var parent) && Usable(parent)));
        return all.Where(Usable).ToList();
    }

    public async Task<Result<LocationItem>> CreateAsync(SaveLocationRequest request, CancellationToken cancellationToken)
    {
        if (request.ParentId is { } parentId)
        {
            // Through the tenant filter: another tenant's id is "not found", like any id that doesn't exist.
            var depth = await DepthAsync(parentId, cancellationToken);
            if (depth == 0) return new FieldErrors().Add("parentId", "location.parent_invalid").ToError();
            if (depth >= Location.MaxDepth) return new FieldErrors().Add("parentId", "location.too_deep").ToError();
        }

        var location = new Location { Name = "", ParentId = request.ParentId, CreatedAt = time.GetUtcNow() };
        return await SaveNameAsync(location, request.Name, isNew: true, cancellationToken);
    }

    public async Task<Result<LocationItem>> RenameAsync(Guid id, SaveLocationRequest request, CancellationToken cancellationToken) =>
        await db.Locations.SingleOrDefaultAsync(l => l.Id == id, cancellationToken) is { } location
            ? await SaveNameAsync(location, request.Name, isNew: false, cancellationToken)
            : ServiceError.NotFound();

    public async Task<Result<LocationItem>> SetActiveAsync(Guid id, bool active, CancellationToken cancellationToken)
    {
        var location = await db.Locations.SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (location is null) return ServiceError.NotFound();
        location.IsActive = active;
        await db.SaveChangesAsync(cancellationToken);
        return ToItem(location);
    }

    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var location = await db.Locations.SingleOrDefaultAsync(l => l.Id == id, cancellationToken);
        if (location is null) return ServiceError.NotFound();
        if (await db.Locations.AnyAsync(l => l.ParentId == id, cancellationToken))
            return ServiceError.Conflict("location.has_children");
        if (await db.MaintenanceRequests.AnyAsync(r => r.LocationId == id, cancellationToken))
            return ServiceError.Conflict("location.in_use"); // past requests keep their place (D25): deactivate it instead
        db.Locations.Remove(location);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (DbErrors.IsForeignKeyViolation(e))
        {
            return ServiceError.Conflict("location.in_use");
        }
        return true;
    }

    /// <summary>1 for a building, 2 for a floor, 3 for a room; 0 when the place doesn't exist (in this tenant).</summary>
    private async Task<int> DepthAsync(Guid id, CancellationToken cancellationToken)
    {
        var depth = 0;
        for (Guid? current = id; current is { } next; depth++) // at most 3 steps: deeper trees can't be created
        {
            var row = await db.Locations.Where(l => l.Id == next).Select(l => new { l.ParentId })
                .SingleOrDefaultAsync(cancellationToken);
            if (row is null) return 0; // only the first id can be missing: the foreign key keeps the chain intact
            current = row.ParentId;
        }
        return depth;
    }

    private async Task<Result<LocationItem>> SaveNameAsync(
        Location location, string? requested, bool isNew, CancellationToken cancellationToken)
    {
        var name = requested?.Trim() ?? "";
        if (name.Length is 0 or > Location.NameMaxLength)
            return new FieldErrors().Add("name", "location.name_invalid").ToError();
        if (await db.Locations.AnyAsync(
                l => l.ParentId == location.ParentId && l.Name == name && l.Id != location.Id, cancellationToken))
            return new FieldErrors().Add("name", "location.name_taken").ToError();

        location.Name = name;
        if (isNew) db.Locations.Add(location);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (DbErrors.IsUniqueViolation(e))
        {
            return new FieldErrors().Add("name", "location.name_taken").ToError();
        }
        return ToItem(location);
    }

    private static LocationItem ToItem(Location l) => new(l.Id, l.ParentId, l.Name, l.IsActive);
}
