namespace Bam.Data.Objects;

/// <summary>
/// Defines the operation for reading object data from storage by its key.
/// </summary>
public interface IObjectDataReader
{
    /// <summary>
    /// Reads object data from storage using the specified key asynchronously.
    /// </summary>
    /// <param name="dataKey">The key identifying the object to read.</param>
    /// <returns>The result of the read operation, containing the object data if successful.</returns>
    Task<IObjectDataReadResult> ReadObjectDataAsync(IObjectDataKey dataKey);

    /// <summary>
    /// Reads object data strictly (bam.data.objects#39): unlike <see cref="ReadObjectDataAsync"/>, which reports any
    /// fault as an unsuccessful result and leaves an unreadable property null, this throws when a stored property
    /// can't be read in full, so a caller can fail closed.
    /// </summary>
    /// <param name="dataKey">The key identifying the object to read.</param>
    /// <returns>A successful result holding the object data.</returns>
    /// <exception cref="UnreadableObjectDataException">A stored property can't be read.</exception>
    Task<IObjectDataReadResult> ReadObjectDataStrictAsync(IObjectDataKey dataKey);
}