using FixFlow.Api.Features.Auth;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Locations;

/// <summary>
/// The tenant's location tree (D10). Every tenant member can read the places that can be chosen (requesters pick
/// one in Phase 7); only Supervisors see inactive ones and make changes. The tenant comes from the token only.
/// </summary>
[Route("api/locations")]
[Authorize(Policy = AuthPolicies.TenantMember)]
public class LocationsController(ILocationService locations) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        Ok(await locations.ListAsync(includeInactive && IsSupervisor, cancellationToken));

    [HttpPost]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Create(SaveLocationRequest request, CancellationToken cancellationToken)
    {
        var result = await locations.CreateAsync(request, cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : ErrorResult(result.Error!);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Rename(Guid id, SaveLocationRequest request, CancellationToken cancellationToken) =>
        OkOrError(await locations.RenameAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken cancellationToken) =>
        OkOrError(await locations.SetActiveAsync(id, false, cancellationToken));

    [HttpPost("{id:guid}/reactivate")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Reactivate(Guid id, CancellationToken cancellationToken) =>
        OkOrError(await locations.SetActiveAsync(id, true, cancellationToken));

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await locations.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : ErrorResult(result.Error!);
    }

    private bool IsSupervisor => User.HasClaim(FixFlowClaims.Role, nameof(UserRole.Supervisor));
}
