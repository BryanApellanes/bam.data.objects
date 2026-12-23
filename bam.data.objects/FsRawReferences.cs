using System.Security.Cryptography;
using System.Text;
using Bam.Storage;

namespace Bam.Data.Objects;

/// <summary>
/// File-system <see cref="IRawReferences"/>: one empty marker file per referring object, at
/// <c>{root}/raw-refs/{segmented hash}/{owner}</c>, where the owner is the SHA-256 of the object directory's path
/// relative to the root. A <c>complete</c> file at <c>{root}/raw-refs</c> says every pointer in
/// <c>{root}/objects</c> and <c>{root}/archive/objects</c> has its marker. An archived object owns its markers under
/// its archive path, so it keeps its values and a later object at the same key has markers of its own. A value's directories are removed once nothing refers to it, since their names
/// spell its hash.
/// <para>
/// Restoring a store: <c>objects</c>, <c>archive</c>, <c>raw</c> and <c>raw-refs</c> are restored together, from the
/// same backup. Writes put the marker before the value and the value before the pointer, so any one backup is
/// consistent. If only part is restored (say, <c>objects</c> from a newer backup than <c>raw-refs</c>), delete
/// <c>raw-refs/complete</c> before the store is used. The next delete then rebuilds from the stored pointers: it adds
/// every marker a restored pointer lacks, and a leftover marker only keeps a value longer (bam.data.objects#21 review).
/// </para>
/// <para>
/// The same goes for a store that any build older than this one wrote to after <c>complete</c> was written: older builds
/// save values without markers, so delete <c>raw-refs/complete</c> before this build deletes anything (see the README).
/// </para>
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

        List<string> skipped = new List<string>();
        Rebuild(skipped);
        Directory.CreateDirectory(ReferencesPath);

        // An operator reads this file to see which pointers named no value.
        List<string> lines = new List<string> { $"references rebuilt {DateTime.UtcNow:O}; pointers that hold no hash: {skipped.Count}" };
        lines.AddRange(skipped.Select(path => Path.GetRelativePath(RootPath, path)));
        File.WriteAllLines(complete, lines);
    }

    /// <summary>
    /// Records a reference for every pointer in the object store, live and archived. Pointers sit at
    /// <c>{root}/objects/{type path}/{key segments}/{property}/{revision}/dat</c> and
    /// <c>{root}/archive/objects/{type path}/{key}/{property}/{revision}/dat</c>, so the object directory is three levels
    /// above each pointer. A pointer that doesn't hold a hash names no value and is skipped. Markers that already exist
    /// are left as they are.
    /// </summary>
    /// <param name="skipped">Receives the path of each pointer that holds no hash.</param>
    public virtual void Rebuild(ICollection<string>? skipped = null)
    {
        foreach (string area in new[] { Path.Combine(RootPath, "objects"), Path.Combine(RootPath, "archive", "objects") })
        {
            if (!Directory.Exists(area))
            {
                continue;
            }

            foreach (string pointer in Directory.EnumerateFiles(area, "dat", SearchOption.AllDirectories))
            {
                DirectoryInfo? revision = Directory.GetParent(pointer);
                if (revision is null || !ObjectPointers.IsRevision(revision.FullName) || revision.Parent?.Parent is null)
                {
                    continue;
                }

                if (ObjectPointers.TryRead(pointer, out string hash, skipped))
                {
                    Add(hash, revision.Parent.Parent.FullName);
                }
            }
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
        foreach (string segment in SegmentedPath.Segments(hashHexString.ToLowerInvariant()))
        {
            parts.Add(StoragePathGuard.EnsureSafeSegment(segment, nameof(hashHexString)));
        }

        return Path.Combine(parts.ToArray());
    }
}
