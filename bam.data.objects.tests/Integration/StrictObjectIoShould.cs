using Bam.Console;
using Bam.Data.Dynamic.Objects;
using Bam.Data.Dynamic.TestClasses;
using Bam.Data.Objects.Tests.TestClasses;
using Bam.Data.Repositories;
using Bam.DependencyInjection;
using Bam.Encryption;
using Bam.Services;
using Bam.Storage;
using Bam.Test;

namespace Bam.Data.Objects.Tests.Integration;

/// <summary>
/// Pins bam.data.objects#11 (Create and Update throw when a property write fails) and bam.data.objects#39 (an opt-in
/// strict read refuses a row it can't read in full, where the lenient read drops it or returns the property null).
/// </summary>
[UnitTestMenu("StrictObjectIoShould")]
public class StrictObjectIoShould : UnitTestMenuContainer
{
    public StrictObjectIoShould() : base()
    {
        Configure(svcRegistry => svcRegistry.CopyFrom(BamConsoleContext.GetDefaultServiceRegistry()));
    }

    // ---- bam.data.objects#11: a failed property write fails the whole write ----

    [UnitTest]
    public void ThrowFromCreateWhenAPointerSaveFails()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ThrowFromCreateWhenAPointerSaveFails));
        CreateShouldThrow(root, "a pointer save", manager => manager.FailingPointerSaves = 1);
    }

    [UnitTest]
    public void ThrowFromCreateWhenAValueSaveFails()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ThrowFromCreateWhenAValueSaveFails));
        CreateShouldThrow(root, "a value save", manager => manager.FailingRawSaves = 1);
    }

    private static void CreateShouldThrow(string root, string fault, Action<FaultingObjectDataStorageManager> arm)
    {
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>($"creates an object while {fault} fails (bam.data.objects#11)",
            () => FaultingRepository(root, out manager),
            repository =>
            {
                // A healthy row first, so the type's search-index directories exist and the queries below go through the
                // index rather than falling back to a scan.
                repository.Create(new TestRepoData { Name = "seed-" + Guid.NewGuid().ToString("N"), Count = 40 });
                long count = Random.Shared.NextInt64(1_000_000, long.MaxValue);
                string name = "create-" + Guid.NewGuid().ToString("N");
                TestRepoData data = new TestRepoData { Name = name, Count = count };
                arm(manager);
                ObjectDataWriteException? thrown = null;
                try
                {
                    repository.Create(data);
                }
                catch (ObjectDataWriteException ex)
                {
                    thrown = ex;
                }

                bool faultFired = manager.FailingRawSaves == 0 && manager.FailingPointerSaves == 0;
                bool retrievable = repository.Retrieve<TestRepoData>(data.Id) is not null;
                bool listed = repository.RetrieveAll<TestRepoData>().Any(row => row.Id == data.Id);
                bool indexed = ConfigureTestRegistry(root).Get<IObjectDataSearchIndexer>().HasIndex(typeof(TestRepoData), nameof(TestRepoData.Count));
                int byCount = repository.Query<TestRepoData>(new Dictionary<string, object> { { nameof(TestRepoData.Count), count } }).Count();
                int byName = repository.Query<TestRepoData>(new Dictionary<string, object> { { nameof(TestRepoData.Name), name } }).Count();
                return new FailedWriteOutcome(faultFired, thrown is not null, thrown?.FailedProperties.Count ?? 0, thrown?.ObjectType, retrievable, listed, indexed, byCount + byName);
            })
        .TheTest
        .ShouldPass<FailedWriteOutcome>((because, outcome) =>
        {
            because.ItsTrue("the fault fired", outcome.FaultFired);
            because.ItsTrue("create throws ObjectDataWriteException", outcome.Threw);
            because.ItsTrue($"naming the one property that failed ({outcome.FailedProperties})", outcome.FailedProperties == 1);
            because.ItsTrue("and the object's type", outcome.ObjectType == typeof(TestRepoData));
            because.ItsTrue("the object isn't retrievable by id", !outcome.Retrievable);
            because.ItsTrue("nor listed", !outcome.Listed);
            because.ItsTrue("the queries below go through the search index", outcome.Indexed);
            because.ItsTrue($"nor returned by an indexed query on any of its values ({outcome.IndexedHits})", outcome.IndexedHits == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ThrowFromUpdateWhenAPropertyWriteFails()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ThrowFromUpdateWhenAPropertyWriteFails));
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("updates an object while one pointer save fails (bam.data.objects#11)",
            () => FaultingRepository(root, out manager),
            repository =>
            {
                string firstName = "update-" + Guid.NewGuid().ToString("N");
                TestRepoData created = repository.Create(new TestRepoData { Name = firstName, Count = 43 });
                created.Name = "renamed-" + Guid.NewGuid().ToString("N");
                created.Count = 44;
                manager.FailingPointerSaves = 1;
                ObjectDataWriteException? thrown = null;
                try
                {
                    repository.Update(created);
                }
                catch (ObjectDataWriteException ex)
                {
                    thrown = ex;
                }

                bool faultFired = manager.FailingPointerSaves == 0;
                // a retry with the same state completes the write
                TestRepoData retried = repository.Update(created);
                TestRepoData? read = repository.Retrieve<TestRepoData>(created.Id);
                return new FailedUpdateOutcome(faultFired, thrown is not null, thrown?.FailedProperties.Count ?? 0, read?.Name == retried.Name && read?.Count == 44);
            })
        .TheTest
        .ShouldPass<FailedUpdateOutcome>((because, outcome) =>
        {
            because.ItsTrue("the fault fired", outcome.FaultFired);
            because.ItsTrue("update throws ObjectDataWriteException", outcome.Threw);
            because.ItsTrue($"naming the one property that failed ({outcome.FailedProperties})", outcome.FailedProperties == 1);
            because.ItsTrue("an update retried once the store recovers completes it", outcome.RetryReadsBack);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReportAWriteFailedWhenAPropertyWriteFails()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReportAWriteFailedWhenAPropertyWriteFails));
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("writes an object through the storage manager while one pointer save fails",
            () => FaultingRepository(root, out manager),
            repository =>
            {
                IObjectDataFactory factory = ConfigureTestRegistry(root).Get<IObjectDataFactory>();
                IObjectData data = factory.GetObjectData(new TestRepoData { Name = "result-" + Guid.NewGuid().ToString("N"), Count = 47 });
                manager.FailingPointerSaves = 1;
                IObjectDataWriteResult failed = manager.WriteObject(data);
                IObjectDataWriteResult healthy = manager.WriteObject(factory.GetObjectData(new TestRepoData { Name = "healthy-" + Guid.NewGuid().ToString("N"), Count = 48 }));
                return new WriteResultOutcome(failed.Success, ObjectDataWriteException.IsComplete(failed), healthy.Success, ObjectDataWriteException.IsComplete(healthy));
            })
        .TheTest
        .ShouldPass<WriteResultOutcome>((because, outcome) =>
        {
            because.ItsTrue("the object write reports failure", !outcome.FailedSuccess);
            because.ItsTrue("and isn't complete", !outcome.FailedComplete);
            because.ItsTrue("a healthy write still reports success", outcome.HealthySuccess && outcome.HealthyComplete);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FindAFailedUpdateByTheValuesItWrote()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(FindAFailedUpdateByTheValuesItWrote));
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("updates an object while one pointer save fails, doesn't retry, then queries it through the search index (#40 review)",
            () => FaultingRepository(root, out manager),
            repository =>
            {
                TestRepoData created = repository.Create(new TestRepoData { Name = "before-" + Guid.NewGuid().ToString("N"), Count = Random.Shared.NextInt64(1_000_000, long.MaxValue) });
                string newName = "after-" + Guid.NewGuid().ToString("N");
                long newCount = Random.Shared.NextInt64(1_000_000, long.MaxValue);
                created.Name = newName;
                created.Count = newCount;
                manager.FailingPointerSaves = 1;
                bool threw = false;
                try
                {
                    repository.Update(created);
                }
                catch (ObjectDataWriteException)
                {
                    threw = true;
                }

                TestRepoData? stored = repository.Retrieve<TestRepoData>(created.Id);
                bool nameWritten = stored?.Name == newName;
                bool countWritten = stored?.Count == newCount;
                bool foundByName = repository.Query<TestRepoData>(new Dictionary<string, object> { { nameof(TestRepoData.Name), newName } }).Any(row => row.Id == created.Id);
                bool foundByCount = repository.Query<TestRepoData>(new Dictionary<string, object> { { nameof(TestRepoData.Count), newCount } }).Any(row => row.Id == created.Id);
                return new FailedUpdateIndexOutcome(threw, nameWritten, countWritten, foundByName, foundByCount);
            })
        .TheTest
        .ShouldPass<FailedUpdateIndexOutcome>((because, outcome) =>
        {
            because.ItsTrue("the update throws", outcome.Threw);
            because.ItsTrue("one of the two changed properties was written", outcome.NameWritten != outcome.CountWritten);
            because.ItsTrue("an indexed query on the written name finds the row", !outcome.NameWritten || outcome.FoundByName);
            because.ItsTrue("an indexed query on the written count finds the row", !outcome.CountWritten || outcome.FoundByCount);
            because.ItsTrue("an indexed query on the value that wasn't written doesn't", (outcome.NameWritten || !outcome.FoundByName) && (outcome.CountWritten || !outcome.FoundByCount));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReuseAStoredValueWhileAReaderHoldsIt()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReuseAStoredValueWhileAReaderHoldsIt));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates a row whose value is already stored while a reader holds that value file open (#40 review r2)",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                long shared = Random.Shared.NextInt64(1_000_000, long.MaxValue);
                TestRepoData first = repository.Create(new TestRepoData { Name = "first-" + Guid.NewGuid().ToString("N"), Count = shared });
                StoredPaths paths = PathsOf(registry, first, nameof(TestRepoData.Count), typeof(long));

                // A reader holding the value open (read share only) refuses any rewrite of it, so this create succeeds only
                // when the stored value is reused rather than saved again.
                string? heldFailure = null;
                using (new FileStream(paths.Value, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try
                    {
                        repository.Create(new TestRepoData { Name = "second-" + Guid.NewGuid().ToString("N"), Count = shared });
                    }
                    catch (ObjectDataWriteException ex)
                    {
                        heldFailure = ex.Message;
                    }
                }

                return new HeldValueOutcome(heldFailure);
            })
        .TheTest
        .ShouldPass<HeldValueOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the create reuses the held value instead of failing ({outcome.Failure ?? "no failure"})", outcome.Failure is null);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RepairADamagedValueOnTheNextWrite()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RepairADamagedValueOnTheNextWrite));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("writes a value whose stored file is damaged, then reads the row that shared it (#40 review r2)",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                long shared = Random.Shared.NextInt64(1_000_000, long.MaxValue);
                TestRepoData first = repository.Create(new TestRepoData { Name = "damaged-" + Guid.NewGuid().ToString("N"), Count = shared });
                StoredPaths paths = PathsOf(registry, first, nameof(TestRepoData.Count), typeof(long));
                File.WriteAllText(paths.Value, "}garbage{");
                string? refusedBefore = Refusal(() => repository.RetrieveStrict<TestRepoData>(first.Id));

                repository.Create(new TestRepoData { Name = "repairer-" + Guid.NewGuid().ToString("N"), Count = shared });
                TestRepoData? repaired = repository.RetrieveStrict<TestRepoData>(first.Id);
                return new RepairOutcome(refusedBefore, repaired?.Count == shared, File.ReadAllText(paths.Value) == shared.ToString(System.Globalization.CultureInfo.InvariantCulture));
            })
        .TheTest
        .ShouldPass<RepairOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the damaged value is refused first ({outcome.RefusedBefore ?? "no refusal"})", outcome.RefusedBefore == nameof(TestRepoData.Count));
            because.ItsTrue("after the next write of the same value, the first row reads strictly again", outcome.ReadsBack);
            because.ItsTrue("with the value file written over", outcome.FileRepaired);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void WriteAndReadSharedValuesConcurrently()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(WriteAndReadSharedValuesConcurrently));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates and updates rows sharing values with rows another thread reads strictly (#40 review)",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository =>
            {
                // The rows read share their Count values (0 and 1) with every row the writer creates and updates, so they
                // all point at the same two content-addressed value files.
                List<TestRepoData> targets = new List<TestRepoData>();
                for (int i = 0; i < 6; i++)
                {
                    targets.Add(repository.Create(new TestRepoData { Name = "target-" + Guid.NewGuid().ToString("N"), Count = i % 2 }));
                }

                TimeSpan duration = TimeSpan.FromSeconds(3);
                Task<ConcurrentCounts> writer = Task.Run(() =>
                {
                    int writes = 0;
                    int failures = 0;
                    System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                    while (watch.Elapsed < duration)
                    {
                        try
                        {
                            TestRepoData row = repository.Create(new TestRepoData { Name = "writer-" + Guid.NewGuid().ToString("N"), Count = writes % 2 });
                            row.Count = (writes + 1) % 2;
                            repository.Update(row);
                            writes += 2;
                        }
                        catch (ObjectDataWriteException)
                        {
                            failures++;
                        }
                    }

                    return new ConcurrentCounts(writes, failures);
                });
                Task<ConcurrentCounts> reader = Task.Run(() =>
                {
                    int reads = 0;
                    int refusals = 0;
                    System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                    while (watch.Elapsed < duration)
                    {
                        foreach (TestRepoData target in targets)
                        {
                            try
                            {
                                TestRepoData? read = repository.RetrieveStrict<TestRepoData>(target.Id);
                                if (read?.Count != target.Count)
                                {
                                    refusals++;
                                }
                            }
                            catch (UnreadableObjectDataException)
                            {
                                refusals++;
                            }

                            reads++;
                        }
                    }

                    return new ConcurrentCounts(reads, refusals);
                });
                Task.WaitAll(writer, reader);
                return new ConcurrencyOutcome(writer.Result.Done, writer.Result.Failed, reader.Result.Done, reader.Result.Failed);
            })
        .TheTest
        .ShouldPass<ConcurrencyOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the writer wrote ({outcome.Writes})", outcome.Writes > 0);
            because.ItsTrue($"without a failed write ({outcome.WriteFailures})", outcome.WriteFailures == 0);
            because.ItsTrue($"the reader read ({outcome.Reads})", outcome.Reads > 0);
            because.ItsTrue($"without a refusal or a wrong value ({outcome.Refusals})", outcome.Refusals == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    // ---- bam.data.objects#39: the strict read refuses what it can't read ----

    [UnitTest]
    public void RefuseALockedValueStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseALockedValueStrictly));
        StrictReadShouldRefuse(root, "a locked value file", paths => Lock(paths.Value), LenientResult.Dropped, false);
    }

    [UnitTest]
    public void RefuseAGarbageValueStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAGarbageValueStrictly));
        StrictReadShouldRefuse(root, "a garbage value file", paths => Overwrite(paths.Value, "}garbage{"), LenientResult.Dropped, false);
    }

    [UnitTest]
    public void RefuseAMissingValueStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAMissingValueStrictly));
        StrictReadShouldRefuse(root, "a missing value file", paths => Remove(paths.Value), LenientResult.Dropped, false);
    }

    [UnitTest]
    public void RefuseAnEmptyValueWithAStoredRevisionStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAnEmptyValueWithAStoredRevisionStrictly));
        StrictReadShouldRefuse(root, "an empty value file", paths => Overwrite(paths.Value, string.Empty), LenientResult.PropertyNull, false);
    }

    [UnitTest]
    public void RefuseAValueThatDoesNotMatchItsPointerStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAValueThatDoesNotMatchItsPointerStrictly));
        StrictReadShouldRefuse(root, "a value swapped for another valid one", paths => Overwrite(paths.Value, "\"someone-else\""), LenientResult.PropertySwapped, false);
    }

    [UnitTest]
    public void RefuseAnEmptyPointerStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAnEmptyPointerStrictly));
        StrictReadShouldRefuse(root, "an empty pointer file", paths => Overwrite(paths.Pointer, string.Empty), LenientResult.Dropped, false);
    }

    [UnitTest]
    public void RefuseAGarbagePointerStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAGarbagePointerStrictly));
        StrictReadShouldRefuse(root, "a garbage pointer file", paths => Overwrite(paths.Pointer, "not a pointer"), LenientResult.Dropped, false);
    }

    [UnitTest]
    public void RefuseALockedPointerStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseALockedPointerStrictly));
        StrictReadShouldRefuse(root, "a locked pointer file", paths => Lock(paths.Pointer), LenientResult.Dropped, false);
    }

    [UnitTest]
    public void RefuseAnEmptyEncryptedValueStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAnEmptyEncryptedValueStrictly));
        StrictReadShouldRefuse(root, "an empty encrypted value file", paths => Overwrite(paths.Value, string.Empty), null, true);
    }

    [UnitTest]
    public void RefuseAGarbageEncryptedValueStrictly()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RefuseAGarbageEncryptedValueStrictly));
        StrictReadShouldRefuse(root, "a garbage encrypted value file", paths => Overwrite(paths.Value, "}garbage{"), null, true);
    }

    private static void StrictReadShouldRefuse(string root, string fault, Func<StoredPaths, IDisposable?> damage, LenientResult? lenientExpected, bool encrypted)
    {
        CleanDirectory(root);

        When.A<ObjectDataRepository>($"reads a row with {fault}, strictly and leniently (bam.data.objects#39)",
            () => (encrypted ? ConfigureEncryptedTestRegistry(root) : ConfigureTestRegistry(root)).Get<ObjectDataRepository>(),
            repository =>
            {
                ServiceRegistry registry = encrypted ? ConfigureEncryptedTestRegistry(root) : ConfigureTestRegistry(root);
                string name = "strict-" + Guid.NewGuid().ToString("N");
                TestRepoData healthy = repository.Create(new TestRepoData { Name = "healthy-" + Guid.NewGuid().ToString("N"), Count = 50 });
                TestRepoData damaged = repository.Create(new TestRepoData { Name = name, Count = 51 });
                StoredPaths paths = PathsOf(registry, damaged);

                StrictReads strict;
                TestRepoData? lenientRetrieved;
                bool lenientListed;
                string? lenientListedName;
                using (damage(paths))
                {
                    strict = ReadStrictly(repository, damaged, name);
                    lenientRetrieved = repository.Retrieve<TestRepoData>(damaged.Id);
                    TestRepoData? listed = repository.RetrieveAll<TestRepoData>().FirstOrDefault(row => row.Id == damaged.Id);
                    lenientListed = listed is not null;
                    lenientListedName = listed?.Name;
                }

                TestRepoData? healthyStrict = repository.RetrieveStrict<TestRepoData>(healthy.Id);
                return new StrictRefusalOutcome(strict, lenientRetrieved is not null, lenientRetrieved?.Name, lenientListed, lenientListedName, name,
                    healthyStrict?.Name == healthy.Name);
            })
        .TheTest
        .ShouldPass<StrictRefusalOutcome>((because, outcome) =>
        {
            because.ItsTrue($"strict retrieve by id refuses, naming the property ({outcome.Strict.ById ?? "no refusal"})", outcome.Strict.ById == nameof(TestRepoData.Name));
            because.ItsTrue($"strict retrieve by uuid refuses ({outcome.Strict.ByUuid ?? "no refusal"})", outcome.Strict.ByUuid == nameof(TestRepoData.Name));
            because.ItsTrue($"strict retrieve-all refuses ({outcome.Strict.All ?? "no refusal"})", outcome.Strict.All == nameof(TestRepoData.Name));
            because.ItsTrue($"strict query refuses ({outcome.Strict.Query ?? "no refusal"})", outcome.Strict.Query == nameof(TestRepoData.Name));
            because.ItsTrue("a healthy row still reads strictly by id", outcome.HealthyReadsStrictly);
            switch (lenientExpected)
            {
                case LenientResult.Dropped:
                    because.ItsTrue("the lenient read still drops the row from retrieve", !outcome.LenientRetrieved);
                    because.ItsTrue("and from retrieve-all", !outcome.LenientListed);
                    break;
                case LenientResult.PropertyNull:
                    because.ItsTrue("the lenient read still returns the row", outcome.LenientRetrieved && outcome.LenientListed);
                    because.ItsTrue($"with the property null ({outcome.LenientName ?? "null"})", outcome.LenientName is null && outcome.LenientListedName is null);
                    break;
                case LenientResult.PropertySwapped:
                    because.ItsTrue("the lenient read still returns the row", outcome.LenientRetrieved && outcome.LenientListed);
                    because.ItsTrue($"with the swapped value ({outcome.LenientName ?? "null"})", outcome.LenientName == "someone-else");
                    break;
                default:
                    because.ItsTrue("the lenient read doesn't return the stored value", outcome.LenientName != outcome.StoredName && outcome.LenientListedName != outcome.StoredName);
                    break;
            }
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReadAValueStrictlyOnceItIsReadableAgain()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReadAValueStrictlyOnceItIsReadableAgain));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("refuses a locked value strictly, then reads the original once the lock is released",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                string name = "relock-" + Guid.NewGuid().ToString("N");
                TestRepoData created = repository.Create(new TestRepoData { Name = name, Count = 53 });
                StoredPaths paths = PathsOf(registry, created);
                string? refused;
                using (Lock(paths.Value))
                {
                    refused = Refusal(() => repository.QueryStrict<TestRepoData>(row => row.Name == name));
                }

                List<TestRepoData> found = repository.QueryStrict<TestRepoData>(row => row.Name == name).ToList();
                return new RelockOutcome(refused, found.Count, found.FirstOrDefault()?.Id == created.Id);
            })
        .TheTest
        .ShouldPass<RelockOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the locked value is refused ({outcome.Refused ?? "no refusal"})", outcome.Refused == nameof(TestRepoData.Name));
            because.ItsTrue($"once readable, the query finds the row ({outcome.Found})", outcome.Found == 1 && outcome.SameRow);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReadHealthyRowsStrictlyAsTheLenientReadDoes()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReadHealthyRowsStrictlyAsTheLenientReadDoes));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("reads healthy rows, a never-set property and a cleared one, strictly",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository =>
            {
                TestRepoData neverNamed = repository.Create(new TestRepoData { Name = null!, Count = 55 });
                TestRepoData cleared = repository.Create(new TestRepoData { Name = "cleared-" + Guid.NewGuid().ToString("N"), Count = 56 });
                cleared.Name = null!;
                repository.Update(cleared);
                string kept = "kept-" + Guid.NewGuid().ToString("N");
                TestRepoData named = repository.Create(new TestRepoData { Name = kept, Count = 57 });

                List<TestRepoData> strictAll = repository.RetrieveAllStrict<TestRepoData>().ToList();
                List<object> strictUntyped = repository.RetrieveAllStrict(typeof(TestRepoData)).ToList();
                List<TestRepoData> lenientAll = repository.RetrieveAll<TestRepoData>().ToList();
                TestRepoData? strictNever = repository.RetrieveStrict<TestRepoData>(neverNamed.Id);
                TestRepoData? strictCleared = repository.RetrieveStrict<TestRepoData>(cleared.Uuid);
                TestRepoData? strictNamed = repository.RetrieveStrict<TestRepoData>(named.Id);
                TestRepoData? missing = repository.RetrieveStrict<TestRepoData>(ulong.MaxValue - 7);
                return new HealthyOutcome(strictAll.Count, strictUntyped.Count, lenientAll.Count, strictNever is not null && strictNever.Name is null && strictNever.Count == 55,
                    strictCleared is not null && strictCleared.Name is null && strictCleared.Count == 56, strictNamed?.Name == kept, missing is null);
            })
        .TheTest
        .ShouldPass<HealthyOutcome>((because, outcome) =>
        {
            because.ItsTrue($"strict retrieve-all returns every row ({outcome.StrictCount})", outcome.StrictCount == 3);
            because.ItsTrue($"so does the untyped overload ({outcome.StrictUntypedCount})", outcome.StrictUntypedCount == 3);
            because.ItsTrue($"as many as the lenient read ({outcome.LenientCount})", outcome.LenientCount == outcome.StrictCount);
            because.ItsTrue("a property never set reads back null without a refusal", outcome.NeverSetReadsNull);
            because.ItsTrue("a property cleared to null reads back null without a refusal", outcome.ClearedReadsNull);
            because.ItsTrue("a stored value reads back", outcome.NamedReadsBack);
            because.ItsTrue("an id nothing has returns null", outcome.MissingIsNull);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    // ---- helpers ----

    private static StrictReads ReadStrictly(ObjectDataRepository repository, TestRepoData damaged, string name)
    {
        return new StrictReads(
            Refusal(() => repository.RetrieveStrict<TestRepoData>(damaged.Id)),
            Refusal(() => repository.RetrieveStrict<TestRepoData>(damaged.Uuid)),
            Refusal(() => repository.RetrieveAllStrict<TestRepoData>()),
            Refusal(() => repository.QueryStrict<TestRepoData>(row => row.Name == name)));
    }

    /// <summary>
    /// Runs a read, returning the property an <see cref="UnreadableObjectDataException"/> names (or "(object)" when it
    /// names none), or null when the read didn't refuse. Any other exception fails the test.
    /// </summary>
    private static string? Refusal(Action read)
    {
        try
        {
            read();
            return null;
        }
        catch (UnreadableObjectDataException ex)
        {
            return ex.PropertyName ?? "(object)";
        }
    }

    private static StoredPaths PathsOf(ServiceRegistry registry, TestRepoData data)
    {
        return PathsOf(registry, data, nameof(TestRepoData.Name), typeof(string));
    }

    private static StoredPaths PathsOf(ServiceRegistry registry, TestRepoData data, string propertyName, Type propertyType)
    {
        IObjectDataStorageManager storage = registry.Get<IObjectDataStorageManager>();
        IObjectDataFactory factory = registry.Get<IObjectDataFactory>();
        IPropertyDescriptor name = new PropertyDescriptor
        {
            ObjectDataKey = factory.GetObjectData(data).GetObjectKey(),
            PropertyName = propertyName,
            PropertyType = propertyType
        };
        string pointer = storage.GetLatestPropertyStorageRevisionSlot(name).FullName!;
        string hash = File.ReadAllText(pointer).Trim();
        FsSlottedStorage raw = (FsSlottedStorage)storage.GetRawStorage();
        return new StoredPaths(pointer, raw.GetHashHexStringStorageSlot(hash).FullName!);
    }

    private static IDisposable Lock(string path)
    {
        return new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private static IDisposable? Overwrite(string path, string content)
    {
        File.WriteAllText(path, content);
        return null;
    }

    private static IDisposable? Remove(string path)
    {
        File.Delete(path);
        return null;
    }

    private static ObjectDataRepository FaultingRepository(string root, out FaultingObjectDataStorageManager manager)
    {
        ServiceRegistry registry = ConfigureTestRegistry(root);
        manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
        registry.For<IObjectDataStorageManager>().UseSingleton(manager);
        return registry.Get<ObjectDataRepository>();
    }

    private static void CleanDirectory(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private static ServiceRegistry ConfigureTestRegistry(string root)
    {
        ServiceRegistry serviceRegistry = IntegrationTests.ConfigureDependencies(root);
        serviceRegistry
            .For<IObjectDecoder>().Use<JsonObjectDataEncoder>()
            .For<IPropertyWriter>().Use<PropertyWriter>()
            .For<IObjectDataStorageManager>().Use<FsObjectDataStorageManager>();
        return Complete(serviceRegistry);
    }

    private static ServiceRegistry ConfigureEncryptedTestRegistry(string root)
    {
        ServiceRegistry serviceRegistry = IntegrationTests.ConfigureDependencies(root);
        serviceRegistry
            .For<IAesKeySource>().Use(EncryptionKey)
            .For<IEncryptor>().Use<AesEncryptor>()
            .For<IDecryptor>().Use<AesDecryptor>();
        serviceRegistry
            .For<IObjectDecoder>().Use<JsonObjectDataEncoder>()
            .For<IPropertyWriter>().Use<PropertyWriter>()
            .For<IObjectDataStorageManager>().Use<EncryptedFsObjectDataStorageManager>();
        return Complete(serviceRegistry);
    }

    // One key for the process, so every registry built over an encrypted root reads what another wrote.
    private static readonly AesKey EncryptionKey = new AesKey();

    private static ServiceRegistry Complete(ServiceRegistry serviceRegistry)
    {
        serviceRegistry
            .For<IObjectEncoderDecoder>().UseSingleton(serviceRegistry.Get<IObjectDecoder>())
            .For<IObjectDataLocatorFactory>().Use<ObjectDataLocatorFactory>()
            .For<IObjectDataWriter>().Use<ObjectDataWriter>()
            .For<IObjectDataIndexer>().Use<ObjectDataIndexer>()
            .For<IObjectDataDeleter>().Use<ObjectDataDeleter>()
            .For<IObjectDataFactory>().Use<ObjectDataFactory>()
            .For<IObjectDataArchiver>().Use<ObjectDataArchiver>()
            .For<IObjectDataSearchIndexer>().Use<ObjectDataSearchIndexer>()
            .For<IObjectDataSearcher>().Use<ObjectDataSearcher>();
        return serviceRegistry;
    }

    private enum LenientResult
    {
        Dropped,
        PropertyNull,
        PropertySwapped
    }

    private sealed record StoredPaths(string Pointer, string Value);

    private sealed record StrictReads(string? ById, string? ByUuid, string? All, string? Query);

    private sealed record FailedWriteOutcome(bool FaultFired, bool Threw, int FailedProperties, Type? ObjectType, bool Retrievable, bool Listed, bool Indexed, int IndexedHits);

    private sealed record FailedUpdateOutcome(bool FaultFired, bool Threw, int FailedProperties, bool RetryReadsBack);

    private sealed record FailedUpdateIndexOutcome(bool Threw, bool NameWritten, bool CountWritten, bool FoundByName, bool FoundByCount);

    private sealed record ConcurrentCounts(int Done, int Failed);

    private sealed record HeldValueOutcome(string? Failure);

    private sealed record RepairOutcome(string? RefusedBefore, bool ReadsBack, bool FileRepaired);

    private sealed record ConcurrencyOutcome(int Writes, int WriteFailures, int Reads, int Refusals);

    private sealed record WriteResultOutcome(bool FailedSuccess, bool FailedComplete, bool HealthySuccess, bool HealthyComplete);

    private sealed record StrictRefusalOutcome(StrictReads Strict, bool LenientRetrieved, string? LenientName, bool LenientListed, string? LenientListedName, string StoredName, bool HealthyReadsStrictly);

    private sealed record RelockOutcome(string? Refused, int Found, bool SameRow);

    private sealed record HealthyOutcome(int StrictCount, int StrictUntypedCount, int LenientCount, bool NeverSetReadsNull, bool ClearedReadsNull, bool NamedReadsBack, bool MissingIsNull);
}
