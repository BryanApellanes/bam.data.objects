namespace Bam.Data.Objects;

/// <summary>
/// Thrown by a strict read when a stored object can't be read in full (bam.data.objects#39): a stored property's
/// pointer or value can't be loaded, is damaged or doesn't match its pointer, or reads back empty. The lenient read
/// drops such a row or returns the property as null; a strict read refuses instead, so a check built on it fails closed.
/// <para>
/// It detects damage, not tampering by someone who can write to the store. A refusal can also be transient: a read
/// that meets a revision of the same object while it's being written, or a value being written for the first time,
/// can be refused until the write finishes (BryanApellanes/bam.storage#14 makes slot writes atomic). Reading again
/// tells the two apart; damage is refused every time.
/// </para>
/// </summary>
public class UnreadableObjectDataException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UnreadableObjectDataException"/> class.
    /// </summary>
    /// <param name="objectDataKey">The key of the object that can't be read.</param>
    /// <param name="propertyName">The property that can't be read, or null when the object as a whole can't be.</param>
    /// <param name="reason">Why it can't be read.</param>
    /// <param name="innerException">The fault behind it, if any.</param>
    public UnreadableObjectDataException(IObjectDataKey objectDataKey, string? propertyName, string reason, Exception? innerException = null)
        : base(BuildMessage(objectDataKey, propertyName, reason), innerException)
    {
        this.ObjectDataKey = objectDataKey;
        this.PropertyName = propertyName;
    }

    /// <summary>
    /// Gets the key of the object that can't be read.
    /// </summary>
    public IObjectDataKey ObjectDataKey { get; }

    /// <summary>
    /// Gets the property that can't be read, or null when the object as a whole can't be.
    /// </summary>
    public string? PropertyName { get; }

    private static string BuildMessage(IObjectDataKey objectDataKey, string? propertyName, string reason)
    {
        string typeName = objectDataKey?.TypeDescriptor?.Type?.FullName ?? "UNSPECIFIED_TYPE_NAME";
        string key = objectDataKey?.Key ?? "(no key)";
        string property = propertyName == null ? string.Empty : $" property {propertyName}";
        return $"Stored {typeName} {key}{property} can't be read: {reason}";
    }
}
