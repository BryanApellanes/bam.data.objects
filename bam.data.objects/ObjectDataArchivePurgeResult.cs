namespace Bam.Data.Objects;

/// <summary>
/// Default implementation of <see cref="IObjectDataArchivePurgeResult"/>.
/// </summary>
public class ObjectDataArchivePurgeResult : IObjectDataArchivePurgeResult
{
    private readonly List<string> _failures = new List<string>();

    /// <inheritdoc />
    public bool Success => _failures.Count == 0;

    /// <inheritdoc />
    public int Purged { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<string> Failures => _failures;

    /// <summary>
    /// Records an archive directory that couldn't be read or purged.
    /// </summary>
    /// <param name="archivePath">The archived object's directory.</param>
    /// <param name="reason">Why it failed.</param>
    public void AddFailure(string archivePath, string reason)
    {
        _failures.Add($"{archivePath}: {reason}");
    }
}
