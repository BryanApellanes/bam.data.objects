namespace Bam.Data.Objects;

/// <summary>
/// Reads the value hashes an object's stored revisions point to. Pointers sit at
/// <c>{object directory}/{property}/{revision}/dat</c> and hold the value's SHA-256 in hex. Reading what is stored,
/// rather than an instance's properties, finds the values of cleared properties and of properties the caller left
/// unset (bam.data.objects#21 review).
/// </summary>
public static class ObjectPointers
{
    /// <summary>
    /// The length of a value hash in hex: <see cref="Bam.Storage.RawData"/> hashes with SHA-256.
    /// </summary>
    public const int HashLength = 64;

    /// <summary>
    /// Gets the hash every revision of every property under the object directory points to.
    /// </summary>
    /// <param name="objectPath">The object's storage directory.</param>
    /// <param name="skipped">Receives the path of each pointer whose content isn't a hash; it names no value.</param>
    /// <returns>The distinct hashes, lower case.</returns>
    public static HashSet<string> GetHashes(string objectPath, ICollection<string>? skipped = null)
    {
        HashSet<string> hashes = new HashSet<string>(StringComparer.Ordinal);
        if (!Directory.Exists(objectPath))
        {
            return hashes;
        }

        foreach (string property in Directory.EnumerateDirectories(objectPath))
        {
            foreach (string revision in Directory.EnumerateDirectories(property))
            {
                string pointer = Path.Combine(revision, "dat");
                if (IsRevision(revision) && File.Exists(pointer) && TryRead(pointer, out string hash, skipped))
                {
                    hashes.Add(hash);
                }
            }
        }

        return hashes;
    }

    /// <summary>
    /// Reads a pointer file's hash.
    /// </summary>
    /// <param name="pointer">The pointer file.</param>
    /// <param name="hash">The hash, lower case, when the content is one.</param>
    /// <param name="skipped">Receives the pointer's path when its content isn't a hash.</param>
    /// <returns>True when the pointer holds a hash.</returns>
    public static bool TryRead(string pointer, out string hash, ICollection<string>? skipped = null)
    {
        hash = File.ReadAllText(pointer).Trim().ToLowerInvariant();
        if (IsHash(hash))
        {
            return true;
        }

        skipped?.Add(pointer);
        hash = string.Empty;
        return false;
    }

    /// <summary>
    /// Whether a directory is a numbered revision.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <returns>True when its name is a revision number.</returns>
    public static bool IsRevision(string directory)
    {
        return int.TryParse(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)), out int _);
    }

    /// <summary>
    /// Whether a value is a SHA-256 hash in hex, so it can safely become a path.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>True when it is.</returns>
    public static bool IsHash(string? value)
    {
        return value is { Length: HashLength } && value.All(Uri.IsHexDigit);
    }
}
