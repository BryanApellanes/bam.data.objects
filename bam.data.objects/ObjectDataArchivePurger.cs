using System.Reflection;
using Bam.Storage;

namespace Bam.Data.Objects;

/// <summary>
/// Default <see cref="IObjectDataArchivePurger"/>: reads each archived object of a type from its latest revision
/// pointers, and for each match releases its raw values through <see cref="RawValueRelease"/> (the path a live delete
/// takes), then removes its archive directory and prunes the empty directories above it (bam.data.objects#24).
/// A purge mark goes into the directory before its first value is released. A later run purges a marked directory
/// without reading it or asking the predicate, because a released value may be gone, so the object can no longer be
/// read. Values go before the directory, and the mark goes after the pointers, so a purge that fails part way keeps
/// what a rerun needs to finish.
/// </summary>
public class ObjectDataArchivePurger : IObjectDataArchivePurger
{
    /// <summary>
    /// The name of the file that marks an archive directory as being purged.
    /// </summary>
    /// <remarks>It starts with a dot, so no property directory can have the same name, on any file system.</remarks>
    public const string PurgeMark = ".purging";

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
            string mark = Path.Combine(archivePath, PurgeMark);
            bool marked = File.Exists(mark);
            if (!marked)
            {
                string stage = "reading it";
                try
                {
                    // An empty child is what's left when a purge removed the mark but not the directory.
                    if (!Directory.EnumerateFileSystemEntries(archivePath).Any())
                    {
                        Directory.Delete(archivePath);
                        EmptyDirectories.Prune(typeDirectory, ArchivePaths.GetObjectsDirectory(rootPath));
                        continue;
                    }

                    // A child with no pointer for any property of T isn't an archived T: it may be the directory of
                    // a type whose namespace continues this type's full name.
                    if (!HoldsPointerOf<T>(archivePath))
                    {
                        continue;
                    }

                    T archived = ReadArchived<T>(archivePath, rawStorage);
                    stage = "the predicate";
                    if (!match(archived))
                    {
                        continue;
                    }

                    // ReadArchived checks only each property's latest revision. An older revision's pointer that isn't
                    // a hash would be dropped by the release below, leaving its value in raw storage while the archive
                    // that could find it is removed (bam.data.objects#31). Checked after the match, so damage in
                    // another row doesn't fail every purge.
                    List<string> damaged = new List<string>();
                    ObjectPointers.GetHashes(archivePath, damaged);
                    if (damaged.Count > 0)
                    {
                        result.AddUnreadable(archivePath, $"pointers that don't hold a hash: {string.Join(", ", damaged.Select(pointer => Path.GetRelativePath(archivePath, pointer)))}");
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    result.AddUnreadable(archivePath, $"{stage} threw: {ex.GetBaseException().Message}");
                    continue;
                }
            }

            try
            {
                if (!referencesComplete)
                {
                    references.EnsureComplete();
                    referencesComplete = true;
                }

                if (!marked)
                {
                    File.WriteAllText(mark, string.Empty);
                }

                foreach (string hash in ObjectPointers.GetHashes(archivePath))
                {
                    RawValueRelease.Release(references, rawStorage, hash, archivePath);
                }

                RemoveArchive(archivePath, mark);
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
    /// Removes an archive directory whose values are released: the property directories first, then the purge mark,
    /// then the directory. A failure part way leaves the mark while any pointer remains.
    /// </summary>
    private static void RemoveArchive(string archivePath, string mark)
    {
        foreach (string property in Directory.GetDirectories(archivePath))
        {
            Directory.Delete(property, true);
        }

        File.Delete(mark);
        Directory.Delete(archivePath, true);
    }

    /// <summary>
    /// Whether a directory holds a revision pointer for at least one property of <typeparamref name="T"/>.
    /// </summary>
    private static bool HoldsPointerOf<T>(string archivePath)
    {
        IDataTypeTranslator translator = Bam.Data.DataTypeTranslator.Default;
        foreach (PropertyInfo propertyInfo in typeof(T).GetProperties())
        {
            if (propertyInfo.CanWrite && translator.EnumFromType(propertyInfo.PropertyType) != DataTypes.Default
                && LatestPointer(Path.Combine(archivePath, propertyInfo.Name)) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Builds an archived object from the latest revision of each of its properties. A property with no stored
    /// revision keeps its default value.
    /// </summary>
    /// <exception cref="InvalidDataException">A property's latest pointer doesn't hold a hash.</exception>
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
            if (pointer is null)
            {
                continue;
            }

            // A pointer that's there but doesn't hold a hash is damage, not an unset property: reading on with the
            // default would let a damaged match key hide a row from the purge, or purge a row without retiring the
            // value whose pointer is damaged (bam.data.objects#31). The caller reports the row unreadable and keeps it.
            if (!ObjectPointers.TryRead(pointer, out string hash))
            {
                throw new InvalidDataException($"the {propertyInfo.Name} pointer at {pointer} doesn't hold a hash");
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
