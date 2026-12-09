using FixFlow.Api.Features.Requests;
using FixFlow.Api.Features.Users;
using FixFlow.Api.Infrastructure.Data;
using FixFlow.Api.Infrastructure.Http;
using FixFlow.Api.Infrastructure.Storage;
using FixFlow.Api.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace FixFlow.Api.Features.Attachments;

public interface IAttachmentService
{
    /// <summary>
    /// Checks every file (type by content, size, the 10-per-request limit) before storing any, then stores them and
    /// adds their rows to the context unsaved. The caller saves, and calls <see cref="Discard"/> if that fails.
    /// </summary>
    Task<Result<IReadOnlyList<RequestAttachment>>> StageAsync(
        Guid requestId, Guid commentId, Guid uploadedById, IReadOnlyList<IncomingFile> files, CancellationToken cancellationToken);
    /// <summary>Deletes the stored files of attachments whose rows are gone (or were never saved).</summary>
    void Discard(IEnumerable<RequestAttachment> attachments);
    /// <summary>Anyone who can see the message the file belongs to.</summary>
    Task<Result<AttachmentFile>> OpenAsync(RequestActor actor, Guid requestId, Guid attachmentId, CancellationToken cancellationToken);
}

/// <summary>
/// Files arrive in conversation messages (D32); <see cref="Comments.CommentService"/> decides who may send and see
/// them. The storage path starts with the caller's tenant (from the token, via ITenantContext).
/// </summary>
public class AttachmentService(
    FixFlowDbContext db, IRequestService requests, IFileStorage storage, ITenantContext tenant, TimeProvider time,
    ILogger<AttachmentService> logger)
    : IAttachmentService
{
    public const long MaxSize = 10 * 1024 * 1024; // D31: 10 MB per file
    public const int MaxPerRequest = 10;           // D31: 10 files per request

    public async Task<Result<IReadOnlyList<RequestAttachment>>> StageAsync(
        Guid requestId, Guid commentId, Guid uploadedById, IReadOnlyList<IncomingFile> files, CancellationToken cancellationToken)
    {
        if (files.Count == 0) return Array.Empty<RequestAttachment>();

        var types = new List<string>();
        foreach (var file in files)
        {
            if (file.Length == 0) return FileError("attachment.empty");
            if (file.Length > MaxSize) return FileError("attachment.too_large");
            var header = new byte[FileTypes.HeaderLength];
            var read = await file.Content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
            var contentType = FileTypes.Detect(header.AsSpan(0, read));
            if (contentType is null) return FileError("attachment.type_invalid");
            file.Content.Seek(0, SeekOrigin.Begin); // form files are buffered, so they can be read again from the start
            types.Add(contentType);
        }

        // shortcut: two uploads at the same instant can both pass this count and reach 11; fine for a soft limit.
        if (await db.RequestAttachments.CountAsync(a => a.RequestId == requestId, cancellationToken) + files.Count > MaxPerRequest)
            return ServiceError.Conflict("attachment.limit_reached");

        var now = time.GetUtcNow();
        var staged = new List<RequestAttachment>();
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                var attachment = new RequestAttachment
                {
                    // TenantId set here, not left to the save interceptor: the file is written first and its path
                    // needs it. The interceptor still checks it matches the current tenant.
                    Id = Guid.CreateVersion7(), TenantId = tenant.TenantId, RequestId = requestId, CommentId = commentId,
                    UploadedById = uploadedById, FileName = CleanName(files[i].FileName), ContentType = types[i],
                    Size = files[i].Length, CreatedAt = now,
                };
                await storage.SaveAsync(attachment.StoragePath, files[i].Content, cancellationToken);
                staged.Add(attachment);
            }
        }
        catch
        {
            Discard(staged); // nothing half-sent
            throw;
        }
        db.RequestAttachments.AddRange(staged);
        return staged;
    }

    public void Discard(IEnumerable<RequestAttachment> attachments)
    {
        foreach (var attachment in attachments)
        {
            try
            {
                storage.Delete(attachment.StoragePath);
            }
            catch (IOException e)
            {
                // No row points at it, so nobody can reach the file; an orphan file is untidy, not a leak.
                logger.LogWarning(e, "Could not delete attachment file {AttachmentId}", attachment.Id);
            }
        }
    }

    public async Task<Result<AttachmentFile>> OpenAsync(
        RequestActor actor, Guid requestId, Guid attachmentId, CancellationToken cancellationToken)
    {
        var request = await requests.GetAsync(actor, requestId, cancellationToken);
        if (!request.IsSuccess) return request.Error!;

        var seesInternal = actor.Role != UserRole.Requester;
        var attachment = await db.RequestAttachments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == attachmentId && a.RequestId == requestId
                                       && a.Comment!.DeletedAt == null && (seesInternal || !a.Comment.IsInternal),
                cancellationToken);
        var stream = attachment is null ? null : storage.OpenRead(attachment.StoragePath);
        if (attachment is null || stream is null) return ServiceError.NotFound();
        return new AttachmentFile(stream, attachment.ContentType, attachment.FileName);
    }

    private static ServiceError FileError(string code) => new FieldErrors().Add("files", code).ToError();

    /// <summary>The last path segment, without control characters, at most 255 characters; "file" if nothing is left.</summary>
    private static string CleanName(string? name)
    {
        var clean = new string(Path.GetFileName(name?.Replace('\\', '/') ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (clean.Length > RequestAttachment.FileNameMaxLength) clean = clean[^RequestAttachment.FileNameMaxLength..];
        return clean.Length == 0 ? "file" : clean;
    }
}
