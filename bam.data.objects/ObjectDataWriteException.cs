namespace Bam.Data.Objects;

/// <summary>
/// Thrown when an object write doesn't complete: the writer reported a failure, or one of the object's property writes
/// failed (bam.data.objects#11). A repository throws it rather than return the object, so a caller can't take a
/// partial write for a successful one.
/// <para>
/// A failure can be transient: two writers saving the same value for the first time at once can collide on its file
/// (BryanApellanes/bam.storage#14). Writing the same object again is safe; it writes the properties that are missing
/// and completes the object.
/// </para>
/// </summary>
public class ObjectDataWriteException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ObjectDataWriteException"/> class.
    /// </summary>
    /// <param name="type">The type of the object whose write failed.</param>
    /// <param name="writeResult">The write result, or null when the writer returned none.</param>
    public ObjectDataWriteException(Type type, IObjectDataWriteResult? writeResult)
        : base(BuildMessage(type, writeResult))
    {
        this.ObjectType = type;
        this.WriteResult = writeResult;
        this.FailedProperties = GetFailedProperties(writeResult);
    }

    /// <summary>
    /// Gets the type of the object whose write failed.
    /// </summary>
    public Type ObjectType { get; }

    /// <summary>
    /// Gets the write result, or null when the writer returned none.
    /// </summary>
    public IObjectDataWriteResult? WriteResult { get; }

    /// <summary>
    /// Gets the names of the properties whose writes failed. Empty when the write failed as a whole.
    /// </summary>
    public IReadOnlyList<string> FailedProperties { get; }

    /// <summary>
    /// Whether a write result reports a complete write: the result says it succeeded and no property write failed.
    /// </summary>
    /// <param name="writeResult">The write result.</param>
    /// <returns>True when the write completed.</returns>
    public static bool IsComplete(IObjectDataWriteResult? writeResult)
    {
        return writeResult is { Success: true } && GetFailedProperties(writeResult).Count == 0;
    }

    /// <summary>
    /// Throws when a write result doesn't report a complete write.
    /// </summary>
    /// <param name="type">The type of the object written.</param>
    /// <param name="writeResult">The write result.</param>
    /// <exception cref="ObjectDataWriteException">The write didn't complete.</exception>
    public static void ThrowIfIncomplete(Type type, IObjectDataWriteResult? writeResult)
    {
        if (!IsComplete(writeResult))
        {
            throw new ObjectDataWriteException(type, writeResult);
        }
    }

    private static IReadOnlyList<string> GetFailedProperties(IObjectDataWriteResult? writeResult)
    {
        if (writeResult?.PropertyWriteResults == null)
        {
            return new List<string>();
        }

        return writeResult.PropertyWriteResults
            .Where(entry => entry.Value?.Status == PropertyWriteResults.Failed)
            .Select(entry => entry.Key)
            .ToList();
    }

    private static string BuildMessage(Type type, IObjectDataWriteResult? writeResult)
    {
        string typeName = type?.FullName ?? "UNSPECIFIED_TYPE_NAME";
        if (writeResult == null)
        {
            return $"Writing {typeName} failed: the writer returned no result.";
        }

        IReadOnlyList<string> failed = GetFailedProperties(writeResult);
        string detail = string.IsNullOrEmpty(writeResult.Message) ? string.Empty : $" {writeResult.Message}";
        if (failed.Count > 0)
        {
            return $"Writing {typeName} failed for {string.Join(", ", failed)}.{detail}";
        }

        return $"Writing {typeName} failed.{detail}";
    }
}
