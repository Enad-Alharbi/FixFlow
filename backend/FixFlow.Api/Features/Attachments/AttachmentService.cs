using FixFlow.Api.Features.Requests;
using FixFlow.Api.Infrastructure.Data;
using FixFlow.Api.Infrastructure.Http;
using FixFlow.Api.Infrastructure.Storage;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Features.Attachments;

public interface IAttachmentService
{
    /// <summary>Oldest first. Anyone who can open the request.</summary>
    Task<Result<IReadOnlyList<AttachmentItem>>> ListAsync(RequestActor actor, Guid requestId, CancellationToken cancellationToken);
    /// <summary>Same rule as writing a comment (the request's "comment" action); type, size and count checked here.</summary>
    Task<Result<AttachmentItem>> UploadAsync(
        RequestActor actor, Guid requestId, Stream? content, string? fileName, long length, CancellationToken cancellationToken);
    Task<Result<AttachmentFile>> OpenAsync(RequestActor actor, Guid requestId, Guid attachmentId, CancellationToken cancellationToken);
    /// <summary>The uploader only; removes the row and the file.</summary>
    Task<Result<bool>> DeleteAsync(RequestActor actor, Guid requestId, Guid attachmentId, CancellationToken cancellationToken);
}

/// <summary>
/// Request visibility and the "comment" action come from <see cref="IRequestService"/>, so files follow exactly the
/// request rules. The storage path starts with the caller's tenant (from the token, via ITenantContext).
/// </summary>
public class AttachmentService(
    FixFlowDbContext db, IRequestService requests, IFileStorage storage, ITenantContext tenant, TimeProvider time,
    ILogger<AttachmentService> logger)
    : IAttachmentService
{
    public const long MaxSize = 10 * 1024 * 1024; // D31: 10 MB per file
    public const int MaxPerRequest = 10;           // D31: 10 files per request

    public async Task<Result<IReadOnlyList<AttachmentItem>>> ListAsync(
        RequestActor actor, Guid requestId, CancellationToken cancellationToken)
    {
        var request = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!request.IsSuccess) return request.Error!;

        var rows = await db.RequestAttachments.AsNoTracking()
            .Where(a => a.RequestId == requestId)
            .OrderBy(a => a.CreatedAt)
            .Select(a => new
            {
                a.Id, a.FileName, a.ContentType, a.Size, a.UploadedById, Name = a.UploadedBy!.DisplayName,
                a.UploadedBy.IsDeleted, Erased = a.UploadedBy.ErasedAt != null, a.CreatedAt,
            })
            .ToListAsync(cancellationToken);
        return rows.Select(a => new AttachmentItem(a.Id, a.FileName, a.ContentType, a.Size,
            RequestService.Person(a.UploadedById, a.Name, a.IsDeleted, a.Erased), a.CreatedAt,
            CanDelete: a.UploadedById == actor.UserId)).ToList();
    }

    public async Task<Result<AttachmentItem>> UploadAsync(
        RequestActor actor, Guid requestId, Stream? content, string? fileName, long length, CancellationToken cancellationToken)
    {
        var request = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!request.IsSuccess) return request.Error!;
        if (!request.Value!.Actions.Contains(RequestActions.Comment))
            return new ServiceError(StatusCodes.Status403Forbidden, "attachment.not_allowed");

        if (content is null) return FileError("attachment.file_required");
        if (length == 0) return FileError("attachment.empty");
        if (length > MaxSize) return FileError("attachment.too_large");

        var header = new byte[FileTypes.HeaderLength];
        var read = await content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        var contentType = FileTypes.Detect(header.AsSpan(0, read));
        if (contentType is null) return FileError("attachment.type_invalid");
        content.Seek(0, SeekOrigin.Begin); // form files are buffered, so they can be read again from the start

        // shortcut: two uploads at the same instant can both pass this count and reach 11; fine for a soft limit.
        if (await db.RequestAttachments.CountAsync(a => a.RequestId == requestId, cancellationToken) >= MaxPerRequest)
            return ServiceError.Conflict("attachment.limit_reached");

        var attachment = new RequestAttachment
        {
            // TenantId set here, not left to the save interceptor: the file is written first and its path needs it.
            // The interceptor still checks it matches the current tenant.
            Id = Guid.CreateVersion7(), TenantId = tenant.TenantId, RequestId = requestId, UploadedById = actor.UserId,
            FileName = CleanName(fileName), ContentType = contentType, Size = length, CreatedAt = time.GetUtcNow(),
        };
        db.RequestAttachments.Add(attachment);
        await storage.SaveAsync(attachment.StoragePath, content, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            storage.Delete(attachment.StoragePath); // no row, so no file either
            throw;
        }

        var items = await ListAsync(actor, requestId, cancellationToken);
        return items.Value!.Single(i => i.Id == attachment.Id);
    }

    public async Task<Result<AttachmentFile>> OpenAsync(
        RequestActor actor, Guid requestId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var request = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!request.IsSuccess) return request.Error!;

        var attachment = await db.RequestAttachments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == attachmentId && a.RequestId == requestId, cancellationToken);
        var stream = attachment is null ? null : storage.OpenRead(attachment.StoragePath);
        if (attachment is null || stream is null) return ServiceError.NotFound();
        return new AttachmentFile(stream, attachment.ContentType, attachment.FileName);
    }

    public async Task<Result<bool>> DeleteAsync(
        RequestActor actor, Guid requestId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var request = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!request.IsSuccess) return request.Error!;

        var attachment = await db.RequestAttachments
            .SingleOrDefaultAsync(a => a.Id == attachmentId && a.RequestId == requestId, cancellationToken);
        if (attachment is null) return ServiceError.NotFound();
        if (attachment.UploadedById != actor.UserId)
            return new ServiceError(StatusCodes.Status403Forbidden, "attachment.not_allowed");

        db.RequestAttachments.Remove(attachment);
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            storage.Delete(attachment.StoragePath);
        }
        catch (IOException e)
        {
            // The row is gone, so nobody can reach the file; an orphan file is untidy, not a leak.
            logger.LogWarning(e, "Could not delete attachment file {AttachmentId}", attachment.Id);
        }
        return true;
    }

    private static ServiceError FileError(string code) => new FieldErrors().Add("file", code).ToError();

    /// <summary>The last path segment, without control characters, at most 255 characters; "file" if nothing is left.</summary>
    private static string CleanName(string? name)
    {
        var clean = new string(Path.GetFileName(name?.Replace('\\', '/') ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > RequestAttachment.FileNameMaxLength) clean = clean[^RequestAttachment.FileNameMaxLength..];
        return clean.Length == 0 ? "file" : clean;
    }
}
