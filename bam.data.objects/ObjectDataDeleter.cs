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

            // Release the values first, from what's stored rather than the instance's properties, so cleared and unset
            // properties count, and so a delete that fails part way still has its pointers and a retry finishes it
            // (bam.data.objects#20, #21 review). Values written before references were tracked get theirs first.
            IRawReferences references = StorageManager.GetRawReferences();
            references.EnsureComplete();
            ReleaseValues(references, ObjectPointers.GetHashes(objectStoragePath), objectStoragePath);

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

    /// <summary>
    /// Releases the deleted object's reference to each value and deletes the values nothing else refers to. A value
    /// is read before it's deleted; if another object recorded a reference in the meantime, the value is saved
    /// again, so a concurrent write can't lose it. Between the delete and the save, a concurrent read of that other
    /// object sees the property as unreadable, and a crash in that window loses the value.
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
            catch (ArgumentException)
            {
                // Nothing stored under this hash ("slot not found"): there is nothing to delete or restore. Any other
                // failure, such as a decryption error, propagates, so nothing is deleted that couldn't be restored.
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
