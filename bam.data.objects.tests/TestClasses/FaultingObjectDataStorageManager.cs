using Bam.Data.Dynamic.Objects;
using Bam.Storage;

namespace Bam.Data.Objects.Tests.TestClasses;

/// <summary>
/// An <see cref="FsObjectDataStorageManager"/> that can fail raw deletes and fake a concurrent reference, to pin the
/// deleter's retry and restore paths (bam.data.objects#21 review).
/// </summary>
public class FaultingObjectDataStorageManager : FsObjectDataStorageManager
{
    public FaultingObjectDataStorageManager(IRootStorageHolder rootStorage, IObjectDataFactory objectDataFactory) : base(rootStorage, objectDataFactory)
    {
    }

    /// <summary>
    /// Gets or sets how many raw deletes still throw <see cref="IOException"/>.
    /// </summary>
    public int FailingDeletes { get; set; }

    /// <summary>
    /// Gets or sets whether, right after a release reports a value unreferenced, the value reads as referenced again,
    /// as if another object had written it meanwhile.
    /// </summary>
    public bool ReferenceAfterRelease { get; set; }

    public override IRawStorage GetRawStorage()
    {
        return new FaultingRawStorage(base.GetRawStorage(), this);
    }

    public override IRawReferences GetRawReferences()
    {
        return new RacingReferences(base.GetRawReferences(), this);
    }

    private sealed class FaultingRawStorage : IRawStorage
    {
        private readonly IRawStorage _inner;
        private readonly FaultingObjectDataStorageManager _owner;

        public FaultingRawStorage(IRawStorage inner, FaultingObjectDataStorageManager owner)
        {
            _inner = inner;
            _owner = owner;
        }

        public IStorageSlot Save(IRawData rawData) => _inner.Save(rawData);

        public IRawData LoadHashHexString(string hashHexString) => _inner.LoadHashHexString(hashHexString);

        public bool DeleteHashHexString(string hashHexString)
        {
            if (_owner.FailingDeletes > 0)
            {
                _owner.FailingDeletes--;
                throw new IOException("the file is open elsewhere");
            }

            return _inner.DeleteHashHexString(hashHexString);
        }
    }

    private sealed class RacingReferences : IRawReferences
    {
        private readonly IRawReferences _inner;
        private readonly FaultingObjectDataStorageManager _owner;
        private readonly HashSet<string> _raced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public RacingReferences(IRawReferences inner, FaultingObjectDataStorageManager owner)
        {
            _inner = inner;
            _owner = owner;
        }

        public void Add(string hashHexString, string objectPath) => _inner.Add(hashHexString, objectPath);

        public bool Release(string hashHexString, string objectPath)
        {
            bool last = _inner.Release(hashHexString, objectPath);
            if (last && _owner.ReferenceAfterRelease)
            {
                _raced.Add(hashHexString);
            }

            return last;
        }

        public bool IsReferenced(string hashHexString) => _raced.Contains(hashHexString) || _inner.IsReferenced(hashHexString);

        public void EnsureComplete() => _inner.EnsureComplete();
    }
}
