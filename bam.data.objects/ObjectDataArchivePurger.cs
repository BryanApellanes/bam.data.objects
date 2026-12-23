using System.Reflection;
using Bam.Storage;

namespace Bam.Data.Objects;

/// <summary>
/// Default <see cref="IObjectDataArchivePurger"/>: reads each archived object of a type from its latest revision
/// pointers, and for each match releases its raw values through <see cref="RawValueRelease"/> (the path a live delete
/// takes), then removes its archive directory and prunes the empty directories above it (bam.data.objects#24).
/// Values go before the directory, so a purge that fails part way still has the pointers a rerun needs.
/// </summary>
public class ObjectDataArchivePurger : IObjectDataArchivePurger
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ObjectDataArchivePurger"/> class.
    /// </summary>
    /// <param name="factory">Builds object data wrappers and decodes stored values.</param>
    /// <param name="storageManager">The object store whose archive is purged.</param>
    public ObjectDataArchivePurger(IObjectDataFactory factory, IObjectDataStorageManager storageManager)
    {
        Factory = factory;
        StorageManager = storageManager;
    }

    private IObjectDataFactory Factory { get; }

    private IObjectDataStorageManager StorageManager { get; }

    /// <inheritdoc />
    public Task<IObjectDataArchivePurgeResult> PurgeAsync<T>(Func<T, bool> match) where T : class
    {
        Args.ThrowIfNull(match, nameof(match));
        ObjectDataArchivePurgeResult result = new ObjectDataArchivePurgeResult();
        string rootPath = StorageManager.GetRootStorageHolder().FullName!;
        string typeDirectory = ArchivePaths.GetTypeDirectory(rootPath, typeof(T));
        if (!Directory.Exists(typeDirectory))
        {
            return Task.FromResult<IObjectDataArchivePurgeResult>(result);
        }

        IRawReferences references = StorageManager.GetRawReferences();
        IRawStorage rawStorage = StorageManager.GetRawStorage();
        bool referencesComplete = false;
        foreach (string archivePath in Directory.GetDirectories(typeDirectory))
        {
            try
            {
                T archived = ReadArchived<T>(archivePath, rawStorage);
                if (!match(archived))
                {
                    continue;
                }

                if (!referencesComplete)
                {
                    references.EnsureComplete();
                    referencesComplete = true;
                }

                foreach (string hash in ObjectPointers.GetHashes(archivePath))
                {
                    RawValueRelease.Release(references, rawStorage, hash, archivePath);
                }

                Directory.Delete(archivePath, true);
                EmptyDirectories.Prune(typeDirectory, ArchivePaths.GetObjectsDirectory(rootPath));
                result.Purged++;
            }
            catch (Exception ex)
            {
                result.AddFailure(archivePath, ex.GetBaseException().Message);
            }
        }

        return Task.FromResult<IObjectDataArchivePurgeResult>(result);
    }

    /// <summary>
    /// Builds an archived object from the latest revision of each of its properties. A property with no stored
    /// revision keeps its default value.
    /// </summary>
    private T ReadArchived<T>(string archivePath, IRawStorage rawStorage) where T : class
    {
        Type type = typeof(T);
        T data = (T)type.Construct();
        IObjectData objectData = Factory.GetObjectData(data);
        IDataTypeTranslator translator = Bam.Data.DataTypeTranslator.Default;
        foreach (PropertyInfo propertyInfo in type.GetProperties())
        {
            if (!propertyInfo.CanWrite || translator.EnumFromType(propertyInfo.PropertyType) == DataTypes.Default)
            {
                continue;
            }

            string? pointer = LatestPointer(Path.Combine(archivePath, propertyInfo.Name));
            if (pointer is null || !ObjectPointers.TryRead(pointer, out string hash))
            {
                continue;
            }

            IPropertyDescriptor descriptor = new PropertyDescriptor
            {
                ObjectDataKey = objectData.GetObjectKey(),
                PropertyName = propertyInfo.Name,
                PropertyType = propertyInfo.PropertyType
            };
            IRawData rawData = rawStorage.LoadHashHexString(hash);
            propertyInfo.SetValue(data, Factory.PropertyFromRawData(objectData, descriptor, rawData).Decode());
        }

        return data;
    }

    /// <summary>
    /// Gets the pointer of a property's highest-numbered revision, or null when it has none.
    /// </summary>
    private static string? LatestPointer(string propertyDirectory)
    {
        if (!Directory.Exists(propertyDirectory))
        {
            return null;
        }

        string? latest = null;
        int latestRevision = int.MinValue;
        foreach (string revision in Directory.GetDirectories(propertyDirectory))
        {
            string pointer = Path.Combine(revision, "dat");
            if (int.TryParse(Path.GetFileName(revision), out int number) && number > latestRevision && File.Exists(pointer))
            {
                latestRevision = number;
                latest = pointer;
            }
        }

        return latest;
    }
}
