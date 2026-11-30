using FixFlow.Api.Features.Auth;
using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Attachments;

/// <summary>Files on a request (Phase 10, D31). Who may read and upload is decided by the request rules.</summary>
[Route("api/requests/{requestId:guid}/attachments")]
[Authorize(Policy = AuthPolicies.TenantMember)]
public class AttachmentsController(IAttachmentService attachments) : ApiControllerBase
{
    // A little over the 10 MB file limit, for the multipart framing: anything larger is cut off before it is read.
    private const long BodyLimit = AttachmentService.MaxSize + 1024 * 1024;

    [HttpGet]
    public async Task<IActionResult> List(Guid requestId, CancellationToken cancellationToken) =>
        OkOrError(await attachments.ListAsync(Actor, requestId, cancellationToken));

    /// <summary>multipart/form-data with one "file" field.</summary>
    [HttpPost]
    [RequestSizeLimit(BodyLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = BodyLimit)]
    public async Task<IActionResult> Upload(Guid requestId, IFormFile? file, CancellationToken cancellationToken)
    {
        await using var content = file?.OpenReadStream();
        var result = await attachments.UploadAsync(Actor, requestId, content, file?.FileName, file?.Length ?? 0, cancellationToken);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : ErrorResult(result.Error!);
    }

    /// <summary>
    /// The file, always as a download (Content-Disposition: attachment) with the detected type and nosniff, so the
    /// browser never runs it as a page from the API's origin.
    /// </summary>
    [HttpGet("{attachmentId:guid}")]
    public async Task<IActionResult> Download(Guid requestId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var result = await attachments.OpenAsync(Actor, requestId, attachmentId, cancellationToken);
        if (!result.IsSuccess) return ErrorResult(result.Error!);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Value!.Content, result.Value.ContentType, result.Value.FileName);
    }

    [HttpDelete("{attachmentId:guid}")]
    public async Task<IActionResult> Delete(Guid requestId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var result = await attachments.DeleteAsync(Actor, requestId, attachmentId, cancellationToken);
        return result.IsSuccess ? NoContent() : ErrorResult(result.Error!);
    }

    // TenantMember guarantees both claims.
    private RequestActor Actor => new(
        Guid.Parse(User.FindFirst(FixFlowClaims.UserId)!.Value),
        Enum.Parse<UserRole>(User.FindFirst(FixFlowClaims.Role)!.Value));
}
