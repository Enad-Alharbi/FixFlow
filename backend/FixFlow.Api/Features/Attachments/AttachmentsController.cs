using FixFlow.Api.Features.Auth;
using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Attachments;

/// <summary>Downloading a file from a conversation message (D31, D32). Files are sent with the message itself.</summary>
[Route("api/requests/{requestId:guid}/attachments")]
[Authorize(Policy = AuthPolicies.TenantMember)]
public class AttachmentsController(IAttachmentService attachments) : ApiControllerBase
{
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

    // TenantMember guarantees both claims.
    private RequestActor Actor => new(
        Guid.Parse(User.FindFirst(FixFlowClaims.UserId)!.Value),
        Enum.Parse<UserRole>(User.FindFirst(FixFlowClaims.Role)!.Value));
}
