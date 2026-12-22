using System.Security.Cryptography;
using System.Text;
using Bam.Storage;

namespace Bam.Data.Objects;

/// <summary>
/// File-system <see cref="IRawReferences"/>: one empty marker file per referring object, at
/// <c>{root}/raw-refs/{segmented hash}/{owner}</c>, where the owner is the SHA-256 of the object directory's path
/// relative to the root. A <c>complete</c> file at <c>{root}/raw-refs</c> says every pointer in
/// <c>{root}/objects</c> has its marker. A value's directories are removed once nothing refers to it, since their names
/// spell its hash.
/// </summary>
public class FsRawReferences : IRawReferences
{
    private const string CompleteFileName = "complete";

    /// <summary>
    /// Initializes a new instance of the <see cref="FsRawReferences"/> class for an object store's root.
    /// </summary>
    /// <param name="rootPath">The object store's root directory, which holds <c>objects</c>, <c>raw</c> and <c>raw-refs</c>.</param>
    public FsRawReferences(string rootPath)
    {
        Args.ThrowIfNullOrEmpty(rootPath, nameof(rootPath));
        RootPath = Path.GetFullPath(rootPath);
        ReferencesPath = Path.Combine(RootPath, "raw-refs");
    }

    /// <summary>
    /// Gets the object store's root directory.
    /// </summary>
    public string RootPath { get; }

    /// <summary>
    /// Gets the directory that holds the reference markers.
    /// </summary>
    public string ReferencesPath { get; }

    /// <inheritdoc />
    public void Add(string hashHexString, string objectPath)
    {
        string directory = GetValueDirectory(hashHexString);
        string marker = Path.Combine(directory, GetOwner(objectPath));
        if (File.Exists(marker))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllBytes(marker, Array.Empty<byte>());
        }
        catch (DirectoryNotFoundException)
        {
            // A release pruned the directory between the create and the write: make it again.
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(marker, Array.Empty<byte>());
        }
    }

    /// <inheritdoc />
    public bool Release(string hashHexString, string objectPath)
    {
        string directory = GetValueDirectory(hashHexString);
        string marker = Path.Combine(directory, GetOwner(objectPath));
        if (File.Exists(marker))
        {
            File.Delete(marker);
        }

        bool unreferenced = !IsReferenced(hashHexString);
        if (unreferenced)
        {
            // The directory names spell the value's hash: leave none behind once nothing refers to it.
            EmptyDirectories.Prune(directory, ReferencesPath);
        }

        return unreferenced;
    }

    /// <inheritdoc />
    public bool IsReferenced(string hashHexString)
    {
        string directory = GetValueDirectory(hashHexString);
        return Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any();
    }

    /// <inheritdoc />
    public void EnsureComplete()
    {
        string complete = Path.Combine(ReferencesPath, CompleteFileName);
        if (File.Exists(complete))
        {
            return;
        }

        Rebuild();
        Directory.CreateDirectory(ReferencesPath);
        File.WriteAllBytes(complete, Array.Empty<byte>());
    }

    /// <summary>
    /// Records a reference for every pointer in the object store. Pointers sit at
    /// <c>{root}/objects/{type path}/{key segments}/{property}/{revision}/dat</c> and hold the value's hash, so the
    /// object directory is three levels above each pointer. Markers that already exist are left as they are.
    /// </summary>
    public virtual void Rebuild()
    {
        string objects = Path.Combine(RootPath, "objects");
        if (!Directory.Exists(objects))
        {
            return;
        }

        foreach (string pointer in Directory.EnumerateFiles(objects, "dat", SearchOption.AllDirectories))
        {
            DirectoryInfo? revision = Directory.GetParent(pointer);
            if (revision is null || !int.TryParse(revision.Name, out int _) || revision.Parent?.Parent is null)
            {
                continue;
            }

            string hash = File.ReadAllText(pointer).Trim();
            if (hash.Length == 0)
            {
                continue;
            }

            Add(hash, revision.Parent.Parent.FullName);
        }
    }

    /// <summary>
    /// Gets the marker name for an object: the SHA-256, in hex, of its storage directory's path relative to the root,
    /// with forward slashes, so the same object gets the same name on every platform.
    /// </summary>
    /// <param name="objectPath">The full path of the object's storage directory.</param>
    /// <returns>The marker file name.</returns>
    public string GetOwner(string objectPath)
    {
        Args.ThrowIfNullOrEmpty(objectPath, nameof(objectPath));
        string relative = Path.GetRelativePath(RootPath, Path.GetFullPath(objectPath)).Replace('\\', '/').TrimEnd('/');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(relative))).ToLowerInvariant();
    }

    private string GetValueDirectory(string hashHexString)
    {
        Args.ThrowIfNullOrEmpty(hashHexString, nameof(hashHexString));
        List<string> parts = new List<string> { ReferencesPath };
        foreach (string segment in SegmentedPath.Segments(hashHexString))
        {
            parts.Add(StoragePathGuard.EnsureSafeSegment(segment, nameof(hashHexString)));
        }

        return Path.Combine(parts.ToArray());
    }
}
