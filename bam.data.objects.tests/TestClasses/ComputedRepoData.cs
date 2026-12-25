using Bam.Data.Repositories;

namespace Bam.Data.Dynamic.TestClasses;

/// <summary>A keyed record with a computed (get-only) property (bam.data.objects#32).</summary>
[Serializable]
public class ComputedRepoData : KeyedAuditRepoData
{
    /// <summary>The key.</summary>
    [CompositeKey]
    public string Handle { get; set; } = null!;

    /// <summary>When it was made.</summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>A day after <see cref="CreatedUtc"/>: computed, never set.</summary>
    public DateTime Later => CreatedUtc.AddDays(1);
}
