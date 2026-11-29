using FixFlow.Api.Features.Auth;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Categories;

/// <summary>
/// The tenant's categories. Every tenant member can read the active ones (requesters pick one in Phase 7); only
/// Supervisors see inactive ones and make changes (CLAUDE.md §7.2). The tenant comes from the token only.
/// </summary>
[Route("api/categories")]
[Authorize(Policy = AuthPolicies.TenantMember)]
public class CategoriesController(ICategoryService categories) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        Ok(await categories.ListAsync(includeInactive && IsSupervisor, cancellationToken));

    [HttpPost]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Create(SaveCategoryRequest request, CancellationToken cancellationToken)
    {
        var result = await categories.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : ErrorResult(result.Error!);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Rename(Guid id, SaveCategoryRequest request, CancellationToken cancellationToken) =>
        OkOrError(await categories.RenameAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken cancellationToken) =>
        OkOrError(await categories.SetActiveAsync(id, false, cancellationToken));

    [HttpPost("{id:guid}/reactivate")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Reactivate(Guid id, CancellationToken cancellationToken) =>
        OkOrError(await categories.SetActiveAsync(id, true, cancellationToken));

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await categories.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : ErrorResult(result.Error!);
    }

    private bool IsSupervisor => User.HasClaim(FixFlowClaims.Role, nameof(UserRole.Supervisor));
}
