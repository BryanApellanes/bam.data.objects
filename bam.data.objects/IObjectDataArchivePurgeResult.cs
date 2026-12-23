namespace Bam.Data.Objects;

/// <summary>
/// The result of <see cref="IObjectDataArchivePurger.PurgeAsync{T}"/>.
/// </summary>
public interface IObjectDataArchivePurgeResult
{
    /// <summary>
    /// Gets whether every matching archived object was purged and every archived object could be read: false when
    /// <see cref="Failures"/> or <see cref="Unreadable"/> has an entry.
    /// </summary>
    bool Success { get; }

    /// <summary>
    /// Gets how many archived objects were purged.
    /// </summary>
    int Purged { get; }

    /// <summary>
    /// Gets the archive directories that matched but couldn't be purged, with the reason. One that failed after its
    /// purge mark was written keeps the mark, so a rerun finishes it without reading or matching it again; one that
    /// failed before is read and matched again.
    /// </summary>
    IReadOnlyList<string> Failures { get; }

    /// <summary>
    /// Gets the archive directories that couldn't be read, or whose predicate call threw, with the reason. They are
    /// left alone; whether one should have been purged is unknown.
    /// </summary>
    IReadOnlyList<string> Unreadable { get; }
}
