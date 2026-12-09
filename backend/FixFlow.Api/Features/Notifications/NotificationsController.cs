using FixFlow.Api.Features.Auth;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixFlow.Api.Features.Notifications;

/// <summary>The signed-in user's own notifications (D33).</summary>
[Route("api/notifications")]
[Authorize(Policy = AuthPolicies.TenantMember)]
public class NotificationsController(INotificationService notifications) : ApiControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] NotificationQuery query, CancellationToken cancellationToken) =>
        Ok(await notifications.ListAsync(UserId, query, cancellationToken));

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken cancellationToken) =>
        Ok(await notifications.UnreadCountAsync(UserId, cancellationToken));

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken cancellationToken)
    {
        var result = await notifications.MarkReadAsync(UserId, id, cancellationToken);
        return result.IsSuccess ? NoContent() : ErrorResult(result.Error!);
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken cancellationToken)
    {
        await notifications.MarkAllReadAsync(UserId, cancellationToken);
        return NoContent();
    }

    // TenantMember guarantees the claim.
    private Guid UserId => Guid.Parse(User.FindFirst(FixFlowClaims.UserId)!.Value);
}
