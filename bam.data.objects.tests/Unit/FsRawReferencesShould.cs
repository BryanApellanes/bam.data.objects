using Bam.Data.Objects;
using Bam.DependencyInjection;
using Bam.Test;

namespace Bam.Application.Unit;

[UnitTestMenu("FsRawReferencesShould")]
public class FsRawReferencesShould : UnitTestMenuContainer
{
    public FsRawReferencesShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
    {
    }

    [UnitTest]
    public void CountReferencesPerObject()
    {
        string root = Root(nameof(CountReferencesPerObject));
        When.A<FsRawReferences>("adds and releases references per object", () => new FsRawReferences(root), references =>
            {
                string hash = new string('a', 64);
                string first = Path.Combine(root, "objects", "Ns", "Type", "ab", "cd");
                string second = Path.Combine(root, "objects", "Ns", "Type", "ef", "01");
                references.Add(hash, first);
                references.Add(hash, first);
                references.Add(hash, second);
                bool lastAfterFirst = references.Release(hash, first);
                bool referencedAfterFirst = references.IsReferenced(hash);
                bool lastAfterSecond = references.Release(hash, second);
                bool lastAfterRepeat = references.Release(hash, second);
                bool pruned = !Directory.EnumerateDirectories(references.ReferencesPath).Any();
                return new CountOutcome(lastAfterFirst, referencedAfterFirst, lastAfterSecond, references.IsReferenced(hash), lastAfterRepeat, pruned,
                    references.GetOwner(first) == references.GetOwner(first + Path.DirectorySeparatorChar), references.GetOwner(first) != references.GetOwner(second));
            })
            .TheTest
            .ShouldPass<CountOutcome>((because, outcome) =>
            {
                because.ItsTrue("adding the same object twice is one reference, so releasing it once leaves the other object's", !outcome.LastAfterFirst && outcome.ReferencedAfterFirst);
                because.ItsTrue("releasing the last object's reference reports the value unreferenced", outcome.LastAfterSecond && !outcome.ReferencedAtEnd);
                because.ItsTrue("releasing again still reports it unreferenced", outcome.LastAfterRepeat);
                because.ItsTrue("no directory named after the value's hash is left", outcome.Pruned);
                because.ItsTrue("an object's marker name ignores a trailing separator", outcome.OwnerStable);
                because.ItsTrue("different objects get different markers", outcome.OwnersDiffer);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    [UnitTest]
    public void RebuildReferencesFromStoredPointers()
    {
        string root = Root(nameof(RebuildReferencesFromStoredPointers));
        When.A<FsRawReferences>("rebuilds references from the pointers under objects", () => new FsRawReferences(root), references =>
            {
                string hash = new string('b', 64);
                string other = new string('c', 64);
                string objectPath = Path.Combine(root, "objects", "Ns", "Type", "ab", "cd");
                Write(Path.Combine(objectPath, "Name", "1", "dat"), hash);
                Write(Path.Combine(objectPath, "Name", "2", "dat"), hash + Environment.NewLine);
                Write(Path.Combine(objectPath, "Name", "not-a-revision", "dat"), other);
                references.EnsureComplete();
                bool complete = File.Exists(Path.Combine(root, "raw-refs", "complete"));
                bool referenced = references.IsReferenced(hash);
                bool ignored = !references.IsReferenced(other);
                bool last = references.Release(hash, objectPath);
                Write(Path.Combine(objectPath, "Count", "1", "dat"), other);
                references.EnsureComplete();
                return new RebuildOutcome(complete, referenced, ignored, last, !references.IsReferenced(other));
            })
            .TheTest
            .ShouldPass<RebuildOutcome>((because, outcome) =>
            {
                because.ItsTrue("the rebuild marks the store complete", outcome.Complete);
                because.ItsTrue("a pointer's value gets its object's reference", outcome.Referenced);
                because.ItsTrue("a dat file outside a numbered revision is not a pointer", outcome.IgnoredNonRevision);
                because.ItsTrue("both revisions of one object are one reference", outcome.LastAfterRelease);
                because.ItsTrue("once complete, it doesn't scan again", outcome.NotRescanned);
            })
            .SoBeHappy()
            .UnlessItFailed();
    }

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Root(string name)
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(FsRawReferencesShould), name);
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }

        return root;
    }

    private sealed record CountOutcome(bool LastAfterFirst, bool ReferencedAfterFirst, bool LastAfterSecond, bool ReferencedAtEnd, bool LastAfterRepeat, bool Pruned, bool OwnerStable, bool OwnersDiffer);

    private sealed record RebuildOutcome(bool Complete, bool Referenced, bool IgnoredNonRevision, bool LastAfterRelease, bool NotRescanned);
}
