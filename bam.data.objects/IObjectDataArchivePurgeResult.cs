namespace Bam.Data.Objects;

/// <summary>
/// The result of <see cref="IObjectDataArchivePurger.PurgeAsync{T}"/>.
/// </summary>
public interface IObjectDataArchivePurgeResult
{
    /// <summary>
    /// Gets whether every matching archived object was purged.
    /// </summary>
    bool Success { get; }

    /// <summary>
    /// Gets how many archived objects were purged.
    /// </summary>
    int Purged { get; }

    /// <summary>
    /// Gets the archive directories that couldn't be read or purged, with the reason; a rerun retries them.
    /// </summary>
    IReadOnlyList<string> Failures { get; }
}
