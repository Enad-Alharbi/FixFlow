using FixFlow.Api.Features.Attachments;
using FixFlow.Api.Features.Notifications;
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
    /// <summary>
    /// Only when the request's actions include "comment" (403 comment.not_allowed otherwise). Text, files, or both
    /// (D32); the message and its files are saved together or not at all.
    /// </summary>
    Task<Result<CommentItem>> CreateAsync(
        RequestActor actor, Guid requestId, CreateCommentRequest request, IReadOnlyList<IncomingFile> files,
        CancellationToken cancellationToken);
    /// <summary>The author only; the row stays, marked deleted, and its files are removed.</summary>
    Task<Result<bool>> DeleteAsync(RequestActor actor, Guid requestId, Guid commentId, CancellationToken cancellationToken);
}

/// <summary>
/// Who may see and write on a request is decided by <see cref="IRequestService"/> (visibility and the "comment"
/// action), so the comment rules never drift from the request rules.
/// </summary>
public class CommentService(
    FixFlowDbContext db, IRequestService requests, IAttachmentService attachments, NotificationWriter notifications,
    TimeProvider time)
    : ICommentService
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
        var files = (await db.RequestAttachments.AsNoTracking()
                .Where(a => a.RequestId == requestId)
                .OrderBy(a => a.CreatedAt)
                .Select(a => new { a.CommentId, Item = new AttachmentItem(a.Id, a.FileName, a.ContentType, a.Size) })
                .ToListAsync(cancellationToken))
            .ToLookup(a => a.CommentId, a => a.Item);
        return rows.Select(c => ToItem(actor, c.Id, RequestService.Person(c.AuthorId, c.Name, c.IsDeleted, c.Erased),
            c.Body, c.IsInternal, c.CreatedAt, c.DeletedAt, c.AuthorId, [.. files[c.Id]])).ToList();
    }

    public async Task<Result<CommentItem>> CreateAsync(
        RequestActor actor, Guid requestId, CreateCommentRequest request, IReadOnlyList<IncomingFile> files,
        CancellationToken cancellationToken)
    {
        var details = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!details.IsSuccess) return details.Error!;
        if (!details.Value!.Actions.Contains(RequestActions.Comment)
            || (request.Internal && actor.Role == UserRole.Requester))
            return new ServiceError(StatusCodes.Status403Forbidden, "comment.not_allowed");

        var body = request.Body?.Trim() ?? "";
        if (body.Length > RequestComment.BodyMaxLength || (body.Length == 0 && files.Count == 0))
            return new FieldErrors().Add("body", "comment.body_invalid").ToError();

        var comment = new RequestComment
        {
            Id = Guid.CreateVersion7(), RequestId = requestId, AuthorId = actor.UserId, Body = body,
            IsInternal = request.Internal, CreatedAt = time.GetUtcNow(),
        };
        var staged = await attachments.StageAsync(requestId, comment.Id, actor.UserId, files, cancellationToken);
        if (!staged.IsSuccess) return staged.Error!;
        db.RequestComments.Add(comment);
        try
        {
            // An internal message never reaches the requester, not even as a notification (D12, D33).
            await notifications.AddAsync(NotificationType.CommentAdded, requestId, actor.UserId,
                [request.Internal ? null : details.Value.Requester.Id, details.Value.Technician?.Id],
                cancellationToken: cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            attachments.Discard(staged.Value!); // no message, so no files either
            throw;
        }

        var author = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId)
            .Select(u => RequestService.Person(u.Id, u.DisplayName, u.IsDeleted, u.ErasedAt != null))
            .SingleAsync(cancellationToken);
        return ToItem(actor, comment.Id, author, body, comment.IsInternal, comment.CreatedAt, null, actor.UserId,
            [.. staged.Value!.Select(a => new AttachmentItem(a.Id, a.FileName, a.ContentType, a.Size))]);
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

        var files = await db.RequestAttachments.Where(a => a.CommentId == comment.Id).ToListAsync(cancellationToken);
        db.RequestAttachments.RemoveRange(files);
        comment.DeletedAt = time.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        attachments.Discard(files); // after the rows are gone, so a failed save never leaves rows without files
        return true;
    }

    private static CommentItem ToItem(
        RequestActor actor, Guid id, RequestPerson author, string body, bool isInternal, DateTimeOffset createdAt,
        DateTimeOffset? deletedAt, Guid authorId, IReadOnlyList<AttachmentItem> files) =>
        new(id, author, deletedAt is null ? body : null, isInternal, createdAt, deletedAt is not null,
            CanDelete: deletedAt is null && authorId == actor.UserId, Attachments: deletedAt is null ? files : []);
}
