using Microsoft.Extensions.Options;

namespace FixFlow.Api.Infrastructure.Storage;

/// <summary>
/// Where uploaded files live (CLAUDE.md §17: never in the database). Paths are relative and built by the caller from
/// ids only, e.g. "tenants/{tenantId}/requests/{requestId}/{attachmentId}". Swap the implementation for object
/// storage later without touching the features.
/// </summary>
public interface IFileStorage
{
    Task SaveAsync(string path, Stream content, CancellationToken cancellationToken);
    /// <summary>null when the file is missing.</summary>
    Stream? OpenRead(string path);
    /// <summary>No error when the file is already gone.</summary>
    void Delete(string path);
}

public class StorageOptions
{
    public const string Section = "Storage";
    /// <summary>A folder on disk; relative paths are resolved against the app's content root.</summary>
    public string Root { get; set; } = "";
}

/// <summary>Development storage: a folder (a Docker volume in Compose, see compose.yaml).</summary>
public class LocalFileStorage(IOptions<StorageOptions> options, IHostEnvironment environment) : IFileStorage
{
    private readonly string _root = Path.GetFullPath(Path.Combine(environment.ContentRootPath, options.Value.Root));

    public async Task SaveAsync(string path, Stream content, CancellationToken cancellationToken)
    {
        var full = Full(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        // CreateNew: a generated name never exists yet; failing beats silently overwriting another file.
        await using var file = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, cancellationToken);
    }

    public Stream? OpenRead(string path)
    {
        var full = Full(path);
        return File.Exists(full)
            ? new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : null;
    }

    public void Delete(string path) => File.Delete(Full(path));

    // Defence in depth: callers build paths from ids, but a path must never climb out of the root.
    private string Full(string path)
    {
        var full = Path.GetFullPath(Path.Combine(_root, path));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("The storage path leaves the storage root.");
        return full;
    }
}
