using FixFlow.Api.Features.Attachments;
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

    // Room for a full request's worth of files (D31) plus the multipart framing; anything larger is cut off unread.
    private const long BodyLimit = AttachmentService.MaxPerRequest * AttachmentService.MaxSize + 1024 * 1024;

    /// <summary>multipart/form-data: "body", "internal", and any number of "files" (D32).</summary>
    [HttpPost]
    [RequestSizeLimit(BodyLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = BodyLimit)]
    public async Task<IActionResult> Create(
        Guid requestId, [FromForm] CreateCommentRequest request, [FromForm] List<IFormFile>? files,
        CancellationToken cancellationToken)
    {
        var streams = (files ?? []).Select(f => new IncomingFile(f.OpenReadStream(), f.FileName, f.Length)).ToList();
        Result<CommentItem> result;
        try
        {
            result = await comments.CreateAsync(Actor, requestId, request, streams, cancellationToken);
        }
        finally
        {
            foreach (var file in streams) await file.Content.DisposeAsync();
        }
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
