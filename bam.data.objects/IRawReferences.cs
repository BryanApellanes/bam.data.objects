namespace Bam.Data.Objects;

/// <summary>
/// Tracks which objects refer to each content-addressed raw value, so deleting an object can remove the values only
/// it used (bam.data.objects#20). Raw values are keyed by the hash of their content, so two objects with the same
/// value share one stored copy.
/// </summary>
public interface IRawReferences
{
    /// <summary>
    /// Records that the object stored at <paramref name="objectPath"/> refers to the value with the specified hash.
    /// Call it before the value is saved, so a concurrent delete can't remove the value in between.
    /// </summary>
    /// <param name="hashHexString">The value's hash in hex.</param>
    /// <param name="objectPath">The full path of the object's storage directory.</param>
    void Add(string hashHexString, string objectPath);

    /// <summary>
    /// Removes the object's reference to the value.
    /// </summary>
    /// <param name="hashHexString">The value's hash in hex.</param>
    /// <param name="objectPath">The full path of the object's storage directory.</param>
    /// <returns>True when no reference to the value remains, so the value can be deleted.</returns>
    bool Release(string hashHexString, string objectPath);

    /// <summary>
    /// Whether any object refers to the value.
    /// </summary>
    /// <param name="hashHexString">The value's hash in hex.</param>
    /// <returns>True when at least one reference is recorded.</returns>
    bool IsReferenced(string hashHexString);

    /// <summary>
    /// Makes sure every stored pointer has its reference recorded, scanning the object store once if values were
    /// written before references were tracked. Call it before releasing references.
    /// </summary>
    void EnsureComplete();
}
