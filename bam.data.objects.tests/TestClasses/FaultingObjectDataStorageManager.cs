using Bam.Data.Dynamic.Objects;
using Bam.Storage;

namespace Bam.Data.Objects.Tests.TestClasses;

/// <summary>
/// An <see cref="FsObjectDataStorageManager"/> that can fail raw saves, pointer saves and raw deletes, and fake a
/// concurrent reference, to pin the deleter's retry and restore paths and the undo of a failed write
/// (bam.data.objects#21 review).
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
    /// Gets or sets how many raw deletes go through before <see cref="FailingDeletes"/> starts counting.
    /// </summary>
    public int DeletesBeforeFailing { get; set; }

    /// <summary>
    /// Gets or sets whether, right after a release reports a value unreferenced, the value reads as referenced again,
    /// as if another object had written it meanwhile.
    /// </summary>
    public bool ReferenceAfterRelease { get; set; }

    /// <summary>
    /// Gets or sets how many raw value saves still throw <see cref="IOException"/>.
    /// </summary>
    public int FailingRawSaves { get; set; }

    /// <summary>
    /// Gets or sets how many property pointer saves still throw <see cref="IOException"/>. Only a save into a property
    /// revision slot counts, so the search index and other object-storage writes go through.
    /// </summary>
    public int FailingPointerSaves { get; set; }

    public override ISlottedStorage GetObjectStorage(IStorageHolder storageIdentifier)
    {
        return new FaultingSlottedStorage(base.GetObjectStorage(storageIdentifier), this);
    }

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

        public IStorageSlot Save(IRawData rawData)
        {
            if (_owner.FailingRawSaves > 0)
            {
                _owner.FailingRawSaves--;
                throw new IOException("the disk refused the value");
            }

            return _inner.Save(rawData);
        }

        public IRawData LoadHashHexString(string hashHexString) => _inner.LoadHashHexString(hashHexString);

        public bool DeleteHashHexString(string hashHexString)
        {
            if (_owner.DeletesBeforeFailing > 0)
            {
                _owner.DeletesBeforeFailing--;
                return _inner.DeleteHashHexString(hashHexString);
            }

            if (_owner.FailingDeletes > 0)
            {
                _owner.FailingDeletes--;
                throw new IOException("the file is open elsewhere");
            }

            return _inner.DeleteHashHexString(hashHexString);
        }
    }

    private sealed class FaultingSlottedStorage : ISlottedStorage
    {
        private readonly ISlottedStorage _inner;
        private readonly FaultingObjectDataStorageManager _owner;

        public FaultingSlottedStorage(ISlottedStorage inner, FaultingObjectDataStorageManager owner)
        {
            _inner = inner;
            _owner = owner;
        }

        public IStorageHolder RootHolder => _inner.RootHolder;

        public IStorageSlot CurrentSlot
        {
            get => _inner.CurrentSlot;
            set => _inner.CurrentSlot = value;
        }

        public IStorageSlot GetSlot(string relativePath) => _inner.GetSlot(relativePath);

        public IStorageSlot Save(IStorageSlot slot, IRawData rawData) => _inner.Save(slot, rawData);

        public IStorageSlot Save(string relativePath, IRawData rawData) => _inner.Save(relativePath, rawData);

        public IStorageSlot Save(byte[] data) => _inner.Save(data);

        public IStorageSlot Save(IStorageSlot slot, byte[] data) => _inner.Save(slot, data);

        public IStorageSlot Save(string relativePath, byte[] data) => _inner.Save(relativePath, data);

        public IRawData LoadSlot(IStorageSlot slot) => _inner.LoadSlot(slot);

        public IRawData Load(string relativePath) => _inner.Load(relativePath);

        public IStorageSlot Save(IRawData rawData)
        {
            if (_owner.FailingPointerSaves > 0 && _inner.CurrentSlot is IPropertyStorageRevisionSlot)
            {
                _owner.FailingPointerSaves--;
                throw new IOException("the disk refused the pointer");
            }

            return _inner.Save(rawData);
        }

        public IRawData LoadHashHexString(string hashHexString) => _inner.LoadHashHexString(hashHexString);

        public bool DeleteHashHexString(string hashHexString) => _inner.DeleteHashHexString(hashHexString);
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
