using FixFlow.Api.Features.Auth;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Requests;

/// <summary>
/// Maintenance requests (Phase 7). The tenant and the caller come from the token only; which requests the caller sees
/// and may change is decided in <see cref="IRequestService"/> (requirements §4).
/// </summary>
[Route("api/requests")]
[Authorize(Policy = AuthPolicies.TenantMember)]
public class RequestsController(IRequestService requests) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] RequestQuery query, CancellationToken cancellationToken) =>
        Ok(await requests.ListAsync(Actor, query, cancellationToken));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        OkOrError(await requests.GetAsync(Actor, id, cancellationToken));

    [HttpPost]
    [Authorize(Policy = AuthPolicies.RequestCreator)]
    public async Task<IActionResult> Create(CreateRequestRequest request, CancellationToken cancellationToken)
    {
        var result = await requests.CreateAsync(Actor, request, cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : ErrorResult(result.Error!);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateRequestRequest request, CancellationToken cancellationToken) =>
        OkOrError(await requests.UpdateAsync(Actor, id, request, cancellationToken));

    /// <summary>Kept from Phase 7 for the existing screen; the same as a "cancel" transition.</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancellationToken) =>
        OkOrError(await requests.TransitionAsync(Actor, id, new TransitionRequest(RequestActions.Cancel, null), cancellationToken));

    /// <summary>A status move (start, resolve, confirm, close, notFixed, reject, cancel); the service checks who and when.</summary>
    [HttpPost("{id:guid}/transitions")]
    public async Task<IActionResult> Transition(Guid id, TransitionRequest request, CancellationToken cancellationToken) =>
        OkOrError(await requests.TransitionAsync(Actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/rating")]
    public async Task<IActionResult> Rate(Guid id, RateRequest request, CancellationToken cancellationToken) =>
        OkOrError(await requests.RateAsync(Actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/assign")]
    [Authorize(Policy = AuthPolicies.TenantSupervisor)]
    public async Task<IActionResult> Assign(Guid id, AssignRequest request, CancellationToken cancellationToken) =>
        OkOrError(await requests.AssignAsync(Actor, id, request, cancellationToken));

    // TenantMember guarantees both claims.
    private RequestActor Actor => new(
        Guid.Parse(User.FindFirst(FixFlowClaims.UserId)!.Value),
        Enum.Parse<UserRole>(User.FindFirst(FixFlowClaims.Role)!.Value));
}
