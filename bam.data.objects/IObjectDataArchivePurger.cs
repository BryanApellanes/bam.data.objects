namespace Bam.Data.Objects;

/// <summary>
/// Removes archived objects for good, with the raw values only they used (bam.data.objects#24). Archiving keeps an
/// object's bytes for recovery; account deletion (bam.useraccounts#41) needs a way to remove them too.
/// </summary>
public interface IObjectDataArchivePurger
{
    /// <summary>
    /// Deletes every archived object of type <typeparamref name="T"/> that <paramref name="match"/> accepts, releasing
    /// its raw values the way a live delete does: a value goes only when nothing else, live or archived, refers to it.
    /// Safe to run again: a rerun finds whatever a failed run left.
    /// </summary>
    /// <typeparam name="T">The archived objects' type.</typeparam>
    /// <param name="match">Decides, from an archived object's latest values, whether it's purged. If it throws, the
    /// object is reported in <see cref="IObjectDataArchivePurgeResult.Unreadable"/> and the purge goes on.</param>
    /// <returns>How many archived objects were purged, and any failures.</returns>
    Task<IObjectDataArchivePurgeResult> PurgeAsync<T>(Func<T, bool> match) where T : class;
}
