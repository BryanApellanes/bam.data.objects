namespace Bam.Data.Objects;

/// <summary>
/// Where archived objects live: <c>{root}/archive/objects/{Type.FullName parts}/{key}</c>, with <c>-1</c>, <c>-2</c>, …
/// appended when a key is archived again. Shared by <see cref="ObjectDataArchiver"/>, which writes there, and
/// <see cref="ObjectDataArchivePurger"/>, which reads and removes from there, so they can't disagree.
/// </summary>
public static class ArchivePaths
{
    /// <summary>
    /// Gets the directory that holds every archived object of a type.
    /// </summary>
    /// <param name="rootPath">The object store's root directory.</param>
    /// <param name="type">The archived objects' type.</param>
    /// <returns>The type's archive directory.</returns>
    public static string GetTypeDirectory(string rootPath, Type type)
    {
        Args.ThrowIfNullOrEmpty(rootPath, nameof(rootPath));
        Args.ThrowIfNull(type, nameof(type));
        List<string> parts = new List<string> { rootPath, "archive", "objects" };
        string fullName = type.FullName ?? "UNSPECIFIED_TYPE_NAME";
        parts.AddRange(fullName.Split('.'));
        return Path.Combine(parts.ToArray());
    }

    /// <summary>
    /// Gets the directory that holds the archived objects of every type.
    /// </summary>
    /// <param name="rootPath">The object store's root directory.</param>
    /// <returns>The archive's object directory.</returns>
    public static string GetObjectsDirectory(string rootPath)
    {
        Args.ThrowIfNullOrEmpty(rootPath, nameof(rootPath));
        return Path.Combine(rootPath, "archive", "objects");
    }
}
