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
    /// Gets the archive directories that matched but couldn't be purged, with the reason. Each carries a purge mark, so
    /// a rerun finishes it without reading or matching it again.
    /// </summary>
    IReadOnlyList<string> Failures { get; }

    /// <summary>
    /// Gets the archive directories that couldn't be read, so the predicate never saw them, with the reason. They are
    /// left alone; whether one should have been purged is unknown.
    /// </summary>
    IReadOnlyList<string> Unreadable { get; }
}
