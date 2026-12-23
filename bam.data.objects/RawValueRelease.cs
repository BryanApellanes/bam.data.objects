using Bam.Storage;

namespace Bam.Data.Objects;

/// <summary>
/// Releases an object's reference to a raw value and deletes the value once nothing refers to it, without losing a
/// value that another object references while that happens (bam.data.objects#20, #21). Used by
/// <see cref="ObjectDataDeleter"/> when an object is deleted and by <see cref="Bam.Data.Dynamic.Objects.FsObjectDataStorageManager"/>
/// when it undoes a failed write, so both decide the same way.
/// </summary>
public static class RawValueRelease
{
    /// <summary>
    /// Releases the object's reference to the value. When no reference remains, the value is deleted; if a reference
    /// appears between the release and the delete, as when another object writes the same value meanwhile, the value is
    /// saved again.
    /// </summary>
    /// <param name="references">The store's reference tracker. Call <see cref="IRawReferences.EnsureComplete"/> first.</param>
    /// <param name="rawStorage">The store's raw value storage.</param>
    /// <param name="hashHexString">The value's hash in hex.</param>
    /// <param name="objectStoragePath">The releasing object's storage directory.</param>
    /// <param name="knownValue">The value's content when the caller already has it; otherwise it's loaded before the
    /// delete, so it can be saved again.</param>
    /// <returns>True when the value was deleted and stayed deleted.</returns>
    /// <exception cref="IOException">The delete failed (on Windows, the file is open elsewhere); the caller can retry.</exception>
    public static bool Release(IRawReferences references, IRawStorage rawStorage, string hashHexString, string objectStoragePath, IRawData? knownValue = null)
    {
        if (!references.Release(hashHexString, objectStoragePath))
        {
            return false;
        }

        IRawData? value = knownValue;
        if (value is null)
        {
            try
            {
                value = rawStorage.LoadHashHexString(hashHexString);
            }
            catch (ArgumentException)
            {
                // Nothing stored under this hash ("slot not found"): there is nothing to delete or restore. Any other
                // failure, such as a decryption error, propagates, so nothing is deleted that couldn't be restored.
            }
        }

        rawStorage.DeleteHashHexString(hashHexString);
        if (value is not null && references.IsReferenced(hashHexString))
        {
            rawStorage.Save(value);
            return false;
        }

        return true;
    }
}
