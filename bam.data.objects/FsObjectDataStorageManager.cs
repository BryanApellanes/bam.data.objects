using System.Reflection;
using Bam.Data.Objects;
using Bam.Storage;
using Bamn.Data.Objects;
using Type = System.Type;

namespace Bam.Data.Dynamic.Objects;

/// <summary>
/// File-system-based implementation of <see cref="IObjectDataStorageManager"/> that stores object properties as versioned files in a directory tree.
/// </summary>
public class FsObjectDataStorageManager : IObjectDataStorageManager
{
    /// <summary>
    /// Initializes a new instance of the <see cref="FsObjectDataStorageManager"/> class.
    /// </summary>
    /// <param name="rootStorage">The root storage holder for the file system storage location.</param>
    /// <param name="objectDataFactory">The factory used to create object data wrappers and encode/decode properties.</param>
    public FsObjectDataStorageManager(IRootStorageHolder rootStorage, IObjectDataFactory objectDataFactory)
    {
        this.RootStorage = rootStorage;
        this.ObjectDataFactory = objectDataFactory;
    }

    private IRootStorageHolder RootStorage { get; }
    private IObjectDataFactory ObjectDataFactory { get; }
    private IObjectEncoderDecoder ObjectEncoderDecoder => ObjectDataFactory.ObjectEncoderDecoder;

    private IObjectDataLocatorFactory ObjectDataLocatorFactory => ObjectDataFactory.ObjectDataLocatorFactory;

    /// <inheritdoc />
    public event EventHandler<ObjectDataStorageEventArgs>? PropertyWriteStarted;

    /// <inheritdoc />
    public event EventHandler<ObjectDataStorageEventArgs>? PropertyWriteComplete;

    /// <inheritdoc />
    public event EventHandler<ObjectDataStorageEventArgs>? PropertyWriteException;

    /// <inheritdoc />
    public event EventHandler<ObjectDataStorageEventArgs>? PropertyReadStarted;

    /// <inheritdoc />
    public event EventHandler<ObjectDataStorageEventArgs>? PropertyReadComplete;

    /// <inheritdoc />
    public event EventHandler<ObjectDataStorageEventArgs>? PropertyReadException;

    /// <inheritdoc />
    public IRootStorageHolder GetRootStorageHolder()
    {
        return RootStorage;
    }

    /// <inheritdoc />
    public ITypeStorageHolder GetObjectStorageHolder(Type type)
    {
        IRootStorageHolder rootStorageHolder = GetRootStorageHolder();
        string relativeTypePath = GetRelativePathForType(type);
        return new TypeStorageHolder(Path.Combine(rootStorageHolder.FullName!, "objects", relativeTypePath))
        {
            RootStorageHolder = this.RootStorage
        };
    }

    /// <inheritdoc />
    public IPropertyStorageHolder GetPropertyStorageHolder(IPropertyDescriptor propertyDescriptor)
    {
        ITypeStorageHolder typeStorageHolder = GetObjectStorageHolder(propertyDescriptor.ObjectDataKey.TypeDescriptor);
        return new PropertyStorageHolder(Path.Combine(GetObjectStoragePath(propertyDescriptor.ObjectDataKey), propertyDescriptor.PropertyName))
        {
            PropertyName = propertyDescriptor.PropertyName,
            TypeStorageHolder = typeStorageHolder
        };
    }
    
    /// <inheritdoc />
    public virtual IRawStorage GetRawStorage()
    {
        return GetObjectStorage(new DirectoryStorageHolder(Path.Combine(RootStorage.FullName!, "raw")));
    }

    /// <inheritdoc />
    public virtual IRawReferences GetRawReferences()
    {
        return new FsRawReferences(RootStorage.FullName!);
    }

    /// <inheritdoc />
    public virtual string GetObjectStoragePath(IObjectDataKey objectDataKey)
    {
        Args.ThrowIfNull(objectDataKey, nameof(objectDataKey));
        Args.ThrowIfNullOrEmpty(objectDataKey.Key, $"{nameof(objectDataKey)}.Key");
        List<string> parts = new List<string> { GetObjectStorageHolder(objectDataKey.TypeDescriptor).FullName! };
        parts.AddRange(objectDataKey.Key!.Split(2));
        return Path.Combine(parts.ToArray());
    }

    /// <inheritdoc />
    public bool IsSlotWritten(IStorageSlot slot)
    {
        return File.Exists(slot.FullName);
    }

    /// <inheritdoc />
    public IPropertyStorageRevisionSlot GetLatestPropertyStorageRevisionSlot(IPropertyDescriptor propertyDescriptor)
    {
        return GetPropertyStorageRevisionSlot(propertyDescriptor, GetLatestRevisionNumber(propertyDescriptor));
    }
    
    /// <inheritdoc />
    public IPropertyStorageRevisionSlot GetNextPropertyStorageRevisionSlot(IProperty property)
    {
        return GetPropertyStorageRevisionSlot(property.ToDescriptor(), GetNextRevisionNumber(property));
    }

    /// <inheritdoc />
    public IPropertyStorageRevisionSlot GetPropertyStorageRevisionSlot(IPropertyDescriptor propertyDescriptor,
        int version)
    {
        return new PropertyStorageRevisionSlot(GetPropertyStorageHolder(propertyDescriptor), version);
    }
    
    /// <inheritdoc />
    public int GetLatestRevisionNumber(IPropertyDescriptor property)
    {
        List<IPropertyStorageRevisionSlot> slots = GetPropertyStorageVersionSlots(property).ToList();
        if (slots.Any())
        {
            return slots[^1].Revision;
        }

        return 0;
    }

    /// <inheritdoc />
    public int GetNextRevisionNumber(IProperty property)
    {
        return GetLatestRevisionNumber(property.ToDescriptor()) + 1;
    }

    /// <inheritdoc />
    public bool IsEqualToLatestRevision(IProperty property)
    {
        int latestRevision = GetLatestRevisionNumber(property.ToDescriptor());
        if (latestRevision == 0)
        {
            return false;
        }
        IProperty latest = ReadProperty(property.Parent, property.ToDescriptor(), GetLatestPropertyStorageRevisionSlot(property.ToDescriptor()))!;
        return latest != null && Equals(latest.Decode(), property.Decode());
    }

    /// <inheritdoc />
    public bool RevisionExists(IPropertyDescriptor property, int revisionNumber = 1)
    {
        return IsSlotWritten(GetPropertyStorageRevisionSlot(property, revisionNumber));
    }

    private void SetVersions(IProperty property)
    {
        property.Versions = ReadRevisions(property.Parent, property.ToDescriptor());
    }
    
    /// <inheritdoc />
    public IEnumerable<IPropertyRevision> ReadRevisions(IObjectData parent, IPropertyDescriptor propertyDescriptor)
    {
        foreach (IPropertyStorageRevisionSlot propertyStorageSlot in GetPropertyStorageVersionSlots(propertyDescriptor))
        {
            yield return new PropertyRevision(ReadProperty(parent, propertyDescriptor, propertyStorageSlot)!, propertyStorageSlot.Revision, propertyStorageSlot.MetaData);
        }
    }
    
    /// <inheritdoc />
    public IEnumerable<IPropertyStorageRevisionSlot> GetPropertyStorageVersionSlots(IPropertyDescriptor property)
    {
        int number = 1;

        IPropertyStorageRevisionSlot slot = GetPropertyStorageRevisionSlot(property, number);
        while (IsSlotWritten(slot))
        {
            yield return slot;
            number++;
            slot = GetPropertyStorageRevisionSlot(property, number);
        }
    }

    /// <inheritdoc />
    public IPropertyWriteResult WriteProperty(IProperty property)
    {
        IPropertyStorageRevisionSlot slot = GetNextPropertyStorageRevisionSlot(property);
        return WriteProperty(slot, property);
    }
    
    private IPropertyWriteResult WriteProperty(IPropertyStorageRevisionSlot revisionSlot, IProperty property)
    {
        Args.ThrowIfNull(revisionSlot, nameof(revisionSlot));
        Args.ThrowIfNull(property, nameof(property));
        Args.ThrowIfNull(property.Parent, $"{nameof(property)}.Parent");
        
        IObjectDataKey objectDataKey = property.Parent.GetObjectKey();
        PropertyWriteResult result = new PropertyWriteResult
        {
            ObjectDataKey = objectDataKey,
            Property = property,
        };
        IRawData? addedValue = null;
        try
        {
            PropertyWriteStarted?.Invoke(this, new ObjectDataStorageEventArgs()
            {
                PropertyWriteResult = result
            });
            
            // The reference marker comes first, then the value, then the pointer. At every step the store is safe: a
            // crash or a backup taken part way can leave a marker or a value nothing points to, which only keeps a
            // value, but never a pointer without its marker, which would let a delete remove a value still in use. A
            // write that fails with an exception undoes its marker and value (UndoFailedWrite); only a crash leaves
            // them, and they stay until the object is deleted.
            IRawData rawData = property.ToRawData();
            GetRawReferences().Add(rawData.HashHexString, GetObjectStoragePath(objectDataKey));
            addedValue = rawData;
            IRawStorage rawStorage = this.GetRawStorage();
            result.ValueStorageSlot = GetStoredValueSlot(rawStorage, rawData) ?? rawStorage.Save(rawData);

            ISlottedStorage pointerSlottedStorage = this.GetObjectStorage(revisionSlot);
            result.PointerStorageSlot = pointerSlottedStorage.Save(property.ToRawDataPointer());
            result.RawData = rawData;
            result.Status = PropertyWriteResults.Success;
            
            PropertyWriteComplete?.Invoke(this, new ObjectDataStorageEventArgs()
            {
                PropertyWriteResult = result
            });
        }
        catch (Exception ex)
        {
            result.Message = ProcessMode.Current.Mode == ProcessModes.Prod
                ? ex.GetBaseException().Message
                : ex.GetMessageAndStackTrace();
            result.Status = PropertyWriteResults.Failed;
            if (addedValue is not null)
            {
                string? undoFailure = UndoFailedWrite(addedValue, GetObjectStoragePath(objectDataKey));
                if (undoFailure is not null)
                {
                    result.Message += $" (and undoing the write failed: {undoFailure})";
                }
            }

            PropertyWriteException?.Invoke(this, new ObjectDataStorageEventArgs()
            {
                PropertyWriteResult = result,
                Exception = ex
            });
        }

        return result;
    }

    /// <summary>
    /// Returns the slot already holding <paramref name="value"/>, or null when it has to be saved. Values are
    /// content-addressed and shared by every object holding the same content, so rewriting one in place on every write
    /// raced concurrent readers and writers of other objects: a reader could be refused by a sharing lock or see a
    /// truncated file, and a writer could fail (bam.data.objects#40 review). A stored value is reused only when it
    /// loads and hashes to the same content, so a damaged one is still written over.
    /// </summary>
    /// <param name="rawStorage">The raw value storage.</param>
    /// <param name="value">The value about to be written.</param>
    /// <returns>The existing slot, or null to save the value.</returns>
    protected virtual IStorageSlot? GetStoredValueSlot(IRawStorage rawStorage, IRawData value)
    {
        if (rawStorage is not FsSlottedStorage fsStorage)
        {
            return null;
        }

        try
        {
            IStorageSlot slot = fsStorage.GetHashHexStringStorageSlot(value.HashHexString);
            if (!File.Exists(slot.FullName))
            {
                return null;
            }

            IRawData stored = fsStorage.LoadHashHexString(value.HashHexString);
            if (stored?.Value is { Length: > 0 } && string.Equals(stored.HashHexString, value.HashHexString, StringComparison.OrdinalIgnoreCase))
            {
                return slot;
            }
        }
        catch (Exception)
        {
            // Unreadable right now: save it, which repairs a damaged value.
        }

        return null;
    }

    /// <summary>
    /// Undoes the marker a failed write added, and the value if nothing else refers to it (bam.data.objects#21 review).
    /// The marker stays when one of the object's stored pointers already names the value, as when an earlier revision
    /// holds the same content or the pointer was saved before the failure. Otherwise the value is released through
    /// <see cref="RawValueRelease"/>, the same path a delete takes: references are made complete first, so a value
    /// written before they were tracked is never taken for unused, and a value another object references meanwhile is
    /// saved again.
    /// </summary>
    /// <param name="value">The value the failed write was storing.</param>
    /// <param name="objectStoragePath">The object's storage directory.</param>
    /// <returns>Null when the undo finished or wasn't needed; otherwise why it didn't finish. What's left only keeps a
    /// value until the object is deleted.</returns>
    protected virtual string? UndoFailedWrite(IRawData value, string objectStoragePath)
    {
        try
        {
            if (ObjectPointers.GetHashes(objectStoragePath).Contains(value.HashHexString))
            {
                return null;
            }

            IRawReferences references = GetRawReferences();
            references.EnsureComplete();
            RawValueRelease.Release(references, GetRawStorage(), value.HashHexString, objectStoragePath, value);
            return null;
        }
        catch (Exception ex)
        {
            return ex.GetBaseException().Message;
        }
    }

    /// <inheritdoc />
    public IProperty ReadProperty(IObjectData parent, IPropertyDescriptor propertyDescriptor)
    {
        IProperty property = ReadProperty(parent, propertyDescriptor, GetLatestPropertyStorageRevisionSlot(propertyDescriptor))!;
        SetVersions(property!);
        return property;
    }

    /// <inheritdoc />
    public IObjectDataWriteResult WriteObject(IObjectData data)
    {
        ObjectDataWriteResult result = new ObjectDataWriteResult(data);
        try
        {
            foreach (IProperty property in data.Properties)
            {
                result.AddPropertyWriteResult(this.WriteProperty(property));
            }

            IObjectDataKey objectDataKey = data.GetObjectKey();
            // data.Properties leaves out null values, so a property set to null since it was last
            // written would keep its old value and read back as it.  Write a null revision for each
            // property that is null now and whose latest stored revision is not known to be null
            // (bam.data.objects#9).  A property with no stored revision stays unwritten, so writing
            // an object under a fresh key stores no null revisions.
            foreach (IProperty cleared in ClearedProperties(data, objectDataKey))
            {
                result.AddPropertyWriteResult(this.WriteProperty(cleared));
            }
            result.KeySlot = new FsStorageSlot(new DirectoryStorageHolder(GetObjectStoragePath(objectDataKey)), "key");

            // An object write fails if any of its property writes fail (bam.data.objects#11): a partial write must
            // not be reported as a successful one.
            List<IPropertyWriteResult> failed = result.PropertyWriteResults.Values
                .Where(propertyWriteResult => propertyWriteResult.Status == PropertyWriteResults.Failed)
                .ToList();
            if (failed.Count > 0)
            {
                result.Success = false;
                result.Message = string.Join("; ", failed.Select(propertyWriteResult => $"{propertyWriteResult.Property?.PropertyName}: {propertyWriteResult.Message}"));
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Message = ProcessMode.Current.Mode == ProcessModes.Prod
                ? ex.GetBaseException().Message
                : ex.GetMessageAndStackTrace();
        }

        return result;
    }
    
    /// <summary>
    /// Returns a null-valued property for each property of <paramref name="data"/> that is null now
    /// and has a stored revision that isn't known to be null: the properties an update cleared.
    /// A latest revision that can't be read counts as holding a value, so the clear fails closed
    /// (bam.data.objects#10 review): a redundant null revision reads back the same null, while a
    /// skipped one would leave the old value current.
    /// </summary>
    private IEnumerable<IProperty> ClearedProperties(IObjectData data, IObjectDataKey objectDataKey)
    {
        IDataTypeTranslator translator = Bam.Data.DataTypeTranslator.Default;
        List<IProperty> cleared = new List<IProperty>();
        foreach (PropertyInfo propertyInfo in data.TypeDescriptor.Type.GetProperties())
        {
            if (translator.EnumFromType(propertyInfo.PropertyType) == DataTypes.Default || propertyInfo.GetIndexParameters().Length > 0)
            {
                continue;
            }
            if (propertyInfo.GetValue(data.Data) is not null)
            {
                continue;
            }
            IPropertyDescriptor descriptor = new PropertyDescriptor
            {
                ObjectDataKey = objectDataKey,
                PropertyName = propertyInfo.Name,
                PropertyType = propertyInfo.PropertyType
            };
            if (GetLatestRevisionNumber(descriptor) == 0)
            {
                continue;
            }
            IProperty? latest = ReadProperty(data, descriptor, GetLatestPropertyStorageRevisionSlot(descriptor));
            if (latest is not null && latest.Decode() is null)
            {
                continue;
            }
            cleared.Add(new Property(data, propertyInfo.Name, null!));
        }
        return cleared;
    }

    /// <inheritdoc />
    public IObjectData ReadObject(IObjectDataKey objectDataKey)
    {
        Args.ThrowIfNull(objectDataKey, nameof(objectDataKey));
        Type type = objectDataKey.TypeDescriptor.Type;
        object data = type.Construct();
        IObjectData objectData = this.ObjectDataFactory.GetObjectData(data);

        foreach (PropertyInfo propertyInfo in GetReadableProperties(type))
        {
            IPropertyDescriptor descriptor = new PropertyDescriptor()
            {
                ObjectDataKey = objectDataKey,
                PropertyName = propertyInfo.Name,
                PropertyType = propertyInfo.PropertyType
            };

            if (GetLatestRevisionNumber(descriptor) == 0) continue;

            IProperty readProperty = ReadProperty(objectData, descriptor);
            if (readProperty != null)
            {
                propertyInfo.SetValue(data, readProperty.Decode());
            }
        }

        return objectData;
    }

    /// <inheritdoc />
    public IObjectData ReadObjectStrict(IObjectDataKey objectDataKey)
    {
        Args.ThrowIfNull(objectDataKey, nameof(objectDataKey));
        Type type = objectDataKey.TypeDescriptor.Type;
        object data = type.Construct();
        IObjectData objectData = this.ObjectDataFactory.GetObjectData(data);

        foreach (PropertyInfo propertyInfo in GetReadableProperties(type))
        {
            IPropertyDescriptor descriptor = new PropertyDescriptor()
            {
                ObjectDataKey = objectDataKey,
                PropertyName = propertyInfo.Name,
                PropertyType = propertyInfo.PropertyType
            };

            int latestRevision;
            try
            {
                latestRevision = GetLatestRevisionNumber(descriptor);
            }
            catch (Exception ex)
            {
                throw new UnreadableObjectDataException(objectDataKey, propertyInfo.Name, "its revisions can't be listed.", ex);
            }

            if (latestRevision == 0) continue;

            object? value = ReadPropertyValueStrict(objectData, descriptor, GetPropertyStorageRevisionSlot(descriptor, latestRevision));
            try
            {
                propertyInfo.SetValue(data, value);
            }
            catch (Exception ex)
            {
                throw new UnreadableObjectDataException(objectDataKey, propertyInfo.Name, "its value doesn't fit the property.", ex);
            }
        }

        return objectData;
    }

    /// <summary>
    /// The properties a read sets: those of a stored data type that can be written. A computed (get-only) property
    /// derives its value from the others; setting it throws, which used to drop the whole object from every read
    /// (bam.data.objects#32).
    /// </summary>
    private static IEnumerable<PropertyInfo> GetReadableProperties(Type type)
    {
        IDataTypeTranslator translator = Bam.Data.DataTypeTranslator.Default;
        foreach (PropertyInfo propertyInfo in type.GetProperties())
        {
            if (translator.EnumFromType(propertyInfo.PropertyType) == DataTypes.Default) continue;
            if (!propertyInfo.CanWrite || propertyInfo.GetIndexParameters().Length > 0) continue;
            yield return propertyInfo;
        }
    }

    /// <summary>
    /// Reads a property revision's value strictly, raising the same read events as the lenient read: a refusal raises
    /// <see cref="PropertyReadException"/> before it's thrown.
    /// </summary>
    private object? ReadPropertyValueStrict(IObjectData parent, IPropertyDescriptor propertyDescriptor, IPropertyStorageRevisionSlot revisionSlot)
    {
        PropertyReadStarted?.Invoke(this,
            new ObjectDataStorageEventArgs() { PropertyDescriptor = propertyDescriptor, ReadingFrom = revisionSlot });
        try
        {
            object? value = ReadPropertyValueStrictCore(parent, propertyDescriptor, revisionSlot);
            PropertyReadComplete?.Invoke(this,
                new ObjectDataStorageEventArgs() { PropertyDescriptor = propertyDescriptor, ReadingFrom = revisionSlot });
            return value;
        }
        catch (UnreadableObjectDataException ex)
        {
            PropertyReadException?.Invoke(this,
                new ObjectDataStorageEventArgs() { PropertyDescriptor = propertyDescriptor, ReadingFrom = revisionSlot, Exception = ex });
            throw;
        }
    }

    /// <summary>
    /// Reads a property revision's value, throwing <see cref="UnreadableObjectDataException"/> instead of returning
    /// null when it can't be read (bam.data.objects#39). The pointer must hold a value hash, the value must load, must
    /// not be empty (every value written is at least a JSON literal, so a null property is stored as <c>null</c>), and
    /// must hash to what its pointer names.
    /// </summary>
    private object? ReadPropertyValueStrictCore(IObjectData parent, IPropertyDescriptor propertyDescriptor, IPropertyStorageRevisionSlot revisionSlot)
    {
        IObjectDataKey objectDataKey = propertyDescriptor.ObjectDataKey;
        string propertyName = propertyDescriptor.PropertyName;

        string pointer;
        try
        {
            IRawData pointerData = this.GetObjectStorage(revisionSlot).LoadSlot(revisionSlot);
            pointer = (pointerData?.ToString() ?? string.Empty).Trim().ToLowerInvariant();
        }
        catch (Exception ex)
        {
            throw new UnreadableObjectDataException(objectDataKey, propertyName, "its pointer can't be loaded.", ex);
        }

        if (!ObjectPointers.IsHash(pointer))
        {
            throw new UnreadableObjectDataException(objectDataKey, propertyName, "its pointer doesn't name a stored value.");
        }

        IRawData rawData;
        try
        {
            rawData = this.GetRawStorage().LoadHashHexString(pointer);
        }
        catch (Exception ex)
        {
            throw new UnreadableObjectDataException(objectDataKey, propertyName, "its value can't be loaded.", ex);
        }

        if (rawData?.Value == null || rawData.Value.Length == 0)
        {
            throw new UnreadableObjectDataException(objectDataKey, propertyName, "it has a stored revision but its value is empty.");
        }

        if (!string.Equals(rawData.HashHexString, pointer, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnreadableObjectDataException(objectDataKey, propertyName, "its value doesn't match its pointer.");
        }

        try
        {
            return this.ObjectDataFactory.PropertyFromRawData(parent, propertyDescriptor, rawData).Decode();
        }
        catch (Exception ex)
        {
            throw new UnreadableObjectDataException(objectDataKey, propertyName, "its value can't be decoded.", ex);
        }
    }

    /// <inheritdoc />
    public virtual ISlottedStorage GetObjectStorage()
    {
        return GetObjectStorage(this.RootStorage);
    }

    /// <inheritdoc />
    public ISlottedStorage GetObjectStorage(IStorageSlot slot)
    {
        ISlottedStorage slottedStorage = GetObjectStorage(slot.StorageHolder!);
        slottedStorage.CurrentSlot = slot;
        return slottedStorage;
    }

    /// <inheritdoc />
    public virtual ISlottedStorage GetObjectStorage(IStorageHolder storageIdentifier)
    {
        return new FsSlottedStorage(storageIdentifier.FullName!);
    }
    
    private IProperty? ReadProperty(IObjectData parent, IPropertyDescriptor propertyDescriptor, IStorageSlot storageSlot)
    {
        try
        {
            Args.ThrowIfNull(propertyDescriptor, nameof(propertyDescriptor));
            Args.ThrowIfNull(propertyDescriptor.ObjectDataKey, $"{nameof(propertyDescriptor)}.ObjectKey");
            Args.ThrowIfNull(propertyDescriptor.ObjectDataKey.TypeDescriptor, $"{nameof(propertyDescriptor)}.ObjectKey.Type");
            Args.ThrowIfNull(storageSlot, nameof(storageSlot));

            PropertyReadStarted?.Invoke(this,
                new ObjectDataStorageEventArgs() { PropertyDescriptor = propertyDescriptor, ReadingFrom = storageSlot });

            ISlottedStorage pointerSlottedStorage = this.GetObjectStorage(storageSlot);
            IRawData pointerData = pointerSlottedStorage.LoadSlot(storageSlot);
            IRawStorage rawStorage = this.GetRawStorage();
            IRawData rawData = rawStorage.LoadHashHexString(pointerData.ToString()!);

            PropertyReadComplete?.Invoke(this,
                new ObjectDataStorageEventArgs() { PropertyDescriptor = propertyDescriptor, ReadingFrom = storageSlot });

            return this.ObjectDataFactory.PropertyFromRawData(parent, propertyDescriptor, rawData);
        }
        catch (Exception ex)
        {
            this.PropertyReadException?.Invoke(this, new ObjectDataStorageEventArgs() { Exception = ex });
        }

        return null;
    }
    
    private string GetRelativePathForType(Type type)
    {
        Args.ThrowIfNull(type, nameof(type));
        string fullName = type.FullName ?? "UNSPECIFIED_TYPE_NAME";
        
        List<string> parts = new List<string>();
        parts.AddRange(fullName.DelimitSplit("."));
        return Path.Combine(parts.ToArray());
    }
}