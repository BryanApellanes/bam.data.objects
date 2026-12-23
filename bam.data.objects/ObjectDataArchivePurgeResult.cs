namespace Bam.Data.Objects;

/// <summary>
/// Default implementation of <see cref="IObjectDataArchivePurgeResult"/>.
/// </summary>
public class ObjectDataArchivePurgeResult : IObjectDataArchivePurgeResult
{
    private readonly List<string> _failures = new List<string>();
    private readonly List<string> _unreadable = new List<string>();

    /// <inheritdoc />
    public bool Success => _failures.Count == 0 && _unreadable.Count == 0;

    /// <inheritdoc />
    public int Purged { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<string> Failures => _failures;

    /// <inheritdoc />
    public IReadOnlyList<string> Unreadable => _unreadable;

    /// <summary>
    /// Records a matched archive directory that couldn't be purged.
    /// </summary>
    /// <param name="archivePath">The archived object's directory.</param>
    /// <param name="reason">Why it failed.</param>
    public void AddFailure(string archivePath, string reason)
    {
        _failures.Add($"{archivePath}: {reason}");
    }

    /// <summary>
    /// Records an archive directory that couldn't be read.
    /// </summary>
    /// <param name="archivePath">The archived object's directory.</param>
    /// <param name="reason">Why it couldn't be read.</param>
    public void AddUnreadable(string archivePath, string reason)
    {
        _unreadable.Add($"{archivePath}: {reason}");
    }
}
