using System.Reflection;
using Bam.Storage;

namespace Bam.Data.Objects;

/// <summary>
/// Default implementation of <see cref="IObjectDataDeleter"/> that removes object property storage, ID index entries, and UUID index entries from the file system.
/// </summary>
public class ObjectDataDeleter : IObjectDataDeleter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ObjectDataDeleter"/> class.
    /// </summary>
    /// <param name="factory">The factory used to create object data wrappers.</param>
    /// <param name="storageManager">The storage manager used to resolve storage paths.</param>
    /// <param name="compositeKeyCalculator">The composite key calculator used to compute IDs for index cleanup.</param>
    public ObjectDataDeleter(IObjectDataFactory factory, IObjectDataStorageManager storageManager, ICompositeKeyCalculator compositeKeyCalculator)
    {
        this.Factory = factory;
        this.StorageManager = storageManager;
        this.CompositeKeyCalculator = compositeKeyCalculator;
    }

    private IObjectDataFactory Factory { get; }
    private IObjectDataStorageManager StorageManager { get; }
    private ICompositeKeyCalculator CompositeKeyCalculator { get; }

    /// <inheritdoc />
    public Task<IObjectDataDeleteResult> DeleteAsync(object data)
    {
        IObjectData objectData = Factory.GetObjectData(data);
        return DeleteAsync(objectData);
    }

    /// <inheritdoc />
    public async Task<IObjectDataDeleteResult> DeleteAsync(IObjectData data)
    {
        try
        {
            IObjectDataKey objectDataKey = data.GetObjectKey();
            ulong id = CompositeKeyCalculator.CalculateULongKey(data);

            string objectStoragePath = StorageManager.GetObjectStoragePath(objectDataKey);

            // Find every value the object's revisions point to before its pointers go, and make sure values written
            // before references were tracked have theirs (bam.data.objects#20).
            HashSet<string> valueHashes = GetValueHashes(data);
            IRawReferences references = StorageManager.GetRawReferences();
            references.EnsureComplete();

            // Delete the object's property storage directory
            if (Directory.Exists(objectStoragePath))
            {
                Directory.Delete(objectStoragePath, true);
            }

            // Delete the id index file
            string indexPath = GetIndexPath(objectDataKey.TypeDescriptor, id);
            if (File.Exists(indexPath))
            {
                File.Delete(indexPath);
            }

            // Delete the uuid index file if uuid exists
            string uuid = GetUuid(data.Data);
            if (!string.IsNullOrEmpty(uuid))
            {
                string uuidIndexPath = GetUuidIndexPath(objectDataKey.TypeDescriptor, uuid);
                if (File.Exists(uuidIndexPath))
                {
                    File.Delete(uuidIndexPath);
                }
            }

            ReleaseValues(references, valueHashes, objectStoragePath);

            return new ObjectDataDeleteResult { Success = true };
        }
        catch (Exception ex)
        {
            return new ObjectDataDeleteResult
            {
                Success = false,
                Message = ProcessMode.Current.Mode == ProcessModes.Prod
                    ? ex.GetBaseException().Message
                    : ex.GetMessageAndStackTrace()
            };
        }
    }

    private HashSet<string> GetValueHashes(IObjectData data)
    {
        HashSet<string> hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (IProperty property in data.Properties)
        {
            foreach (IPropertyStorageRevisionSlot slot in StorageManager.GetPropertyStorageVersionSlots(property.ToDescriptor()))
            {
                string? hash = StorageManager.GetObjectStorage(slot).LoadSlot(slot)?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(hash))
                {
                    hashes.Add(hash);
                }
            }
        }

        return hashes;
    }

    /// <summary>
    /// Releases the deleted object's reference to each value and deletes the values nothing else refers to. A value
    /// is read before it's deleted; if another object recorded a reference in the meantime, the value is saved
    /// again, so a concurrent write can't lose it.
    /// </summary>
    private void ReleaseValues(IRawReferences references, IEnumerable<string> valueHashes, string objectStoragePath)
    {
        IRawStorage rawStorage = StorageManager.GetRawStorage();
        foreach (string hash in valueHashes)
        {
            if (!references.Release(hash, objectStoragePath))
            {
                continue;
            }

            IRawData? value = null;
            try
            {
                value = rawStorage.LoadHashHexString(hash);
            }
            catch (Exception)
            {
                // Nothing stored under this hash: there is nothing to delete or restore.
            }

            rawStorage.DeleteHashHexString(hash);
            if (value is not null && references.IsReferenced(hash))
            {
                rawStorage.Save(value);
            }
        }
    }

    private static string GetUuid(object data)
    {
        PropertyInfo uuidProp = data.GetType().GetProperty("Uuid")!;
        return (uuidProp?.GetValue(data) as string)!;
    }

    private string GetIndexPath(TypeDescriptor typeDescriptor, ulong id)
    {
        List<string> parts = new List<string>();
        parts.Add(StorageManager.GetRootStorageHolder().FullName!);
        parts.Add("index");
        string fullName = typeDescriptor.Type.FullName ?? "UNSPECIFIED_TYPE_NAME";
        parts.AddRange(fullName.Split('.'));
        parts.Add(id.ToString());
        return Path.Combine(parts.ToArray());
    }

    private string GetUuidIndexPath(TypeDescriptor typeDescriptor, string uuid)
    {
        List<string> parts = new List<string>();
        parts.Add(StorageManager.GetRootStorageHolder().FullName!);
        parts.Add("index-uuid");
        string fullName = typeDescriptor.Type.FullName ?? "UNSPECIFIED_TYPE_NAME";
        parts.AddRange(fullName.Split('.'));
        parts.Add(uuid);
        return Path.Combine(parts.ToArray());
    }
}
