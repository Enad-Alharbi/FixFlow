using FixFlow.Api.Features.Auth;
using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Comments;

/// <summary>A request's conversation (Phase 10). Who may read and write is decided by the request rules.</summary>
[Route("api/requests/{requestId:guid}/comments")]
[Authorize(Policy = AuthPolicies.TenantMember)]
public class CommentsController(ICommentService comments) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(Guid requestId, CancellationToken cancellationToken) =>
        OkOrError(await comments.ListAsync(Actor, requestId, cancellationToken));

    [HttpPost]
    public async Task<IActionResult> Create(Guid requestId, CreateCommentRequest request, CancellationToken cancellationToken)
    {
        var result = await comments.CreateAsync(Actor, requestId, request, cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : ErrorResult(result.Error!);
    }

    [HttpDelete("{commentId:guid}")]
    public async Task<IActionResult> Delete(Guid requestId, Guid commentId, CancellationToken cancellationToken)
    {
        var result = await comments.DeleteAsync(Actor, requestId, commentId, cancellationToken);
        return result.IsSuccess ? NoContent() : ErrorResult(result.Error!);
    }

    // TenantMember guarantees both claims.
    private RequestActor Actor => new(
        Guid.Parse(User.FindFirst(FixFlowClaims.UserId)!.Value),
        Enum.Parse<UserRole>(User.FindFirst(FixFlowClaims.Role)!.Value));
}
