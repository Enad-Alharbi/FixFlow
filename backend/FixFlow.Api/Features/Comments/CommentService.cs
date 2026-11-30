using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;
using FixFlow.Api.Infrastructure.Http;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Features.Comments;

public interface ICommentService
{
    /// <summary>Oldest first, as a conversation reads. A Requester never gets internal comments (D12).</summary>
    Task<Result<IReadOnlyList<CommentItem>>> ListAsync(RequestActor actor, Guid requestId, CancellationToken cancellationToken);
    /// <summary>Only when the request's actions include "comment" (403 comment.not_allowed otherwise).</summary>
    Task<Result<CommentItem>> CreateAsync(RequestActor actor, Guid requestId, CreateCommentRequest request, CancellationToken cancellationToken);
    /// <summary>The author only; the row stays, marked deleted.</summary>
    Task<Result<bool>> DeleteAsync(RequestActor actor, Guid requestId, Guid commentId, CancellationToken cancellationToken);
}

/// <summary>
/// Who may see and write on a request is decided by <see cref="IRequestService"/> (visibility and the "comment"
/// action), so the comment rules never drift from the request rules.
/// </summary>
public class CommentService(FixFlowDbContext db, IRequestService requests, TimeProvider time) : ICommentService
{
    public async Task<Result<IReadOnlyList<CommentItem>>> ListAsync(
        RequestActor actor, Guid requestId, CancellationToken cancellationToken)
    {
        var request = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!request.IsSuccess) return request.Error!;

        var seesInternal = actor.Role != UserRole.Requester;
        var rows = await db.RequestComments.AsNoTracking()
            .Where(c => c.RequestId == requestId && (seesInternal || !c.IsInternal))
            .OrderBy(c => c.CreatedAt)
            .Select(c => new
            {
                c.Id, c.AuthorId, Name = c.Author!.DisplayName, c.Author.IsDeleted, Erased = c.Author.ErasedAt != null,
                c.Body, c.IsInternal, c.CreatedAt, c.DeletedAt,
            })
            .ToListAsync(cancellationToken);
        return rows.Select(c => ToItem(actor, c.Id, RequestService.Person(c.AuthorId, c.Name, c.IsDeleted, c.Erased),
            c.Body, c.IsInternal, c.CreatedAt, c.DeletedAt, c.AuthorId)).ToList();
    }

    public async Task<Result<CommentItem>> CreateAsync(
        RequestActor actor, Guid requestId, CreateCommentRequest request, CancellationToken cancellationToken)
    {
        var details = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!details.IsSuccess) return details.Error!;
        if (!details.Value!.Actions.Contains(RequestActions.Comment)
            || (request.Internal && actor.Role == UserRole.Requester))
            return new ServiceError(StatusCodes.Status403Forbidden, "comment.not_allowed");

        var body = request.Body?.Trim() ?? "";
        if (body.Length is 0 or > RequestComment.BodyMaxLength)
            return new FieldErrors().Add("body", "comment.body_invalid").ToError();

        var comment = new RequestComment
        {
            RequestId = requestId, AuthorId = actor.UserId, Body = body, IsInternal = request.Internal,
            CreatedAt = time.GetUtcNow(),
        };
        db.RequestComments.Add(comment);
        await db.SaveChangesAsync(cancellationToken);

        var author = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId)
            .Select(u => RequestService.Person(u.Id, u.DisplayName, u.IsDeleted, u.ErasedAt != null))
            .SingleAsync(cancellationToken);
        return ToItem(actor, comment.Id, author, body, comment.IsInternal, comment.CreatedAt, null, actor.UserId);
    }

    public async Task<Result<bool>> DeleteAsync(
        RequestActor actor, Guid requestId, Guid commentId, CancellationToken cancellationToken)
    {
        var request = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!request.IsSuccess) return request.Error!;

        var comment = await db.RequestComments.SingleOrDefaultAsync(
            c => c.Id == commentId && c.RequestId == requestId && c.DeletedAt == null
                 && (actor.Role != UserRole.Requester || !c.IsInternal), // an internal comment doesn't exist for a Requester
            cancellationToken);
        if (comment is null) return ServiceError.NotFound();
        if (comment.AuthorId != actor.UserId) return new ServiceError(StatusCodes.Status403Forbidden, "comment.not_allowed");

        comment.DeletedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static CommentItem ToItem(
        RequestActor actor, Guid id, RequestPerson author, string body, bool isInternal, DateTimeOffset createdAt,
        DateTimeOffset? deletedAt, Guid authorId) =>
        new(id, author, deletedAt is null ? body : null, isInternal, createdAt, deletedAt is not null,
            CanDelete: deletedAt is null && authorId == actor.UserId);
}
