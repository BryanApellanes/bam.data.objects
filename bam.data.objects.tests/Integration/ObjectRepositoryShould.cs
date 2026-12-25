using Bam.Console;
using Bam.Data.Dynamic.Objects;
using Bam.Data.Dynamic.TestClasses;
using Bam.Data.Repositories;
using Bam.DependencyInjection;
using Bam.Encryption;
using Bam.Services;
using Bam.Storage;
using Bam.Test;
using Bam.Data.Objects.Tests.TestClasses;

namespace Bam.Data.Objects.Tests.Integration;

[UnitTestMenu("ObjectRepositoryShould")]
public class ObjectRepositoryShould : UnitTestMenuContainer
{
    public ObjectRepositoryShould(): base()
    {
        Configure(svcRegistry => svcRegistry.CopyFrom(BamConsoleContext.GetDefaultServiceRegistry()));
    }

    [UnitTest]
    public void ReadBackARecordWithAComputedProperty()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReadBackARecordWithAComputedProperty));
        DateTime created = new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
        // One handle per run: the root isn't cleaned, so a fixed handle would find earlier runs' rows (the #33 review).
        string handle = "computed-" + Guid.NewGuid().ToString("N");
        When.A<ObjectDataRepository>("creates a record with a get-only property, then retrieves, queries and lists it (bam.data.objects#32)",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                repository.AddType<ComputedRepoData>();
                ComputedRepoData stored = repository.Create(new ComputedRepoData { Handle = handle, CreatedUtc = created });
                ComputedRepoData? retrieved = repository.Retrieve<ComputedRepoData>(stored.Id);
                List<ComputedRepoData> queried = repository.Query<ComputedRepoData>(new Dictionary<string, object> { { nameof(ComputedRepoData.Handle), handle } }).ToList();
                List<ComputedRepoData> all = repository.RetrieveAll<ComputedRepoData>().ToList();
                return new ComputedOutcome(retrieved, queried, all);
            })
        .TheTest
        .ShouldPass<ComputedOutcome>((because, outcome) =>
        {
            because.ItsTrue("it's retrieved by id", outcome.Retrieved is not null && outcome.Retrieved.Handle == handle);
            because.ItsTrue($"found by a keyed query ({outcome.Queried.Count})", outcome.Queried.Count == 1 && outcome.Queried[0].CreatedUtc == created);
            because.ItsTrue($"and listed ({outcome.All.Count})", outcome.All.Count(row => row.Handle == handle) == 1);
            because.ItsTrue("with the computed value derived from what was read", outcome.Queried.Count == 1 && outcome.Queried[0].Later == created.AddDays(1));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record ComputedOutcome(ComputedRepoData? Retrieved, List<ComputedRepoData> Queried, List<ComputedRepoData> All);

    [UnitTest]
    public async Task Create()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(Create));
        TestRepoData data = new TestRepoData();

        When.A<ObjectDataRepository>("creates a TestRepoData entry",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) => repository.Create(data))
        .TheTest
        .ShouldPass(because =>
        {
            because.ItsTrue("result is the same reference as input", ReferenceEquals(because.Result, data));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task Retrieve()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(Create));
        TestRepoData data = new TestRepoData();

        When.A<ObjectDataRepository>("creates and retrieves a TestRepoData entry",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData result = repository.Create(data);
                TestRepoData retrieved = repository.Retrieve<TestRepoData>(result.Id);
                return new object[] { result.Id, retrieved?.Id ?? 0UL };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            ulong createdId = (ulong)results[0];
            ulong retrievedId = (ulong)results[1];
            because.ItsTrue("created Id is greater than 0", createdId > 0);
            because.ItsTrue("retrieved Id equals created Id", retrievedId == createdId);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task RetrieveByUuid()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(Create));
        TestRepoData data = new TestRepoData();
        string originalUuid = data.Uuid;

        When.A<ObjectDataRepository>("creates and retrieves a TestRepoData entry by UUID",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData result = repository.Create(data);
                TestRepoData retrieved = repository.Retrieve<TestRepoData>(originalUuid);
                return new object[] { retrieved, result.Id };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            TestRepoData retrieved = (TestRepoData)results[0];
            ulong createdId = (ulong)results[1];
            because.ItsTrue("retrieved is not null", retrieved != null);
            because.ItsTrue("retrieved Uuid equals original", originalUuid.Equals(retrieved?.Uuid));
            because.ItsTrue("retrieved Id equals created Id", retrieved?.Id == createdId);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task Delete()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(Delete));
        CleanDirectory(root);
        TestRepoData data = new TestRepoData();

        When.A<ObjectDataRepository>("creates and deletes a TestRepoData entry",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData created = repository.Create(data);
                ulong createdId = created.Id;
                bool deleted = repository.Delete(created);
                TestRepoData retrieved = repository.Retrieve<TestRepoData>(createdId);
                return new object[] { deleted, retrieved == null };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool deleted = (bool)results[0];
            bool retrievedIsNull = (bool)results[1];
            because.ItsTrue("delete returned true", deleted);
            because.ItsTrue("retrieve after delete returns null", retrievedIsNull);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task CreateNonGeneric()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(CreateNonGeneric));
        TestRepoData data = new TestRepoData();

        When.A<ObjectDataRepository>("creates a TestRepoData entry using non-generic Create",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                object result = repository.Create((object)data);
                TestRepoData created = (TestRepoData)result;
                TestRepoData retrieved = repository.Retrieve<TestRepoData>(created.Id);
                return new object[] { created.Id, retrieved?.Id ?? 0UL };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            ulong createdId = (ulong)results[0];
            ulong retrievedId = (ulong)results[1];
            because.ItsTrue("created Id is greater than 0", createdId > 0);
            because.ItsTrue("retrieved Id equals created Id", retrievedId == createdId);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task Update()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(Update));
        CleanDirectory(root);
        TestRepoData data = new TestRepoData();
        string originalUuid = data.Uuid;

        When.A<ObjectDataRepository>("creates and updates a TestRepoData entry",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData created = repository.Create(data);
                ulong createdId = created.Id;
                repository.Update(created);
                TestRepoData retrieved = repository.Retrieve<TestRepoData>(createdId);
                return new object[] { retrieved != null, originalUuid, retrieved?.Uuid!, createdId, retrieved?.Id ?? 0UL };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool notNull = (bool)results[0];
            string origUuid = (string)results[1];
            string retrievedUuid = (string)results[2];
            ulong createdId = (ulong)results[3];
            ulong retrievedId = (ulong)results[4];
            because.ItsTrue("retrieved is not null after update", notNull);
            because.ItsTrue("Uuid is preserved after update", origUuid.Equals(retrievedUuid));
            because.ItsTrue("Id is preserved after update", createdId == retrievedId);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task RetrieveAll()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RetrieveAll));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates multiple entries and retrieves all",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                TestRepoData data3 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);
                repository.Create(data3);
                IEnumerable<TestRepoData> all = repository.RetrieveAll<TestRepoData>();
                return all.Count();
            })
        .TheTest
        .ShouldPass(because =>
        {
            int count = (int)because.Result;
            because.ItsTrue("retrieved all 3 entries", count == 3);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task QueryWithPredicate()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(QueryWithPredicate));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates entries and queries with predicate",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                TestRepoData data3 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);
                repository.Create(data3);
                ulong targetId = data2.Id;
                IEnumerable<TestRepoData> results = repository.Query<TestRepoData>(item => item.Id == targetId);
                return new object[] { results.Count(), results.FirstOrDefault()?.Uuid!, data2.Uuid };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            int count = (int)results[0];
            string retrievedUuid = (string)results[1];
            string expectedUuid = (string)results[2];
            because.ItsTrue("query returned 1 matching entry", count == 1);
            because.ItsTrue("matched entry has correct Uuid", expectedUuid.Equals(retrievedUuid));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task QueryWithDictionary()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(QueryWithDictionary));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates entries and queries with dictionary",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                TestRepoData data3 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);
                repository.Create(data3);
                Dictionary<string, object> queryParams = new Dictionary<string, object>
                {
                    { "Uuid", data1.Uuid }
                };
                IEnumerable<TestRepoData> results = repository.Query<TestRepoData>(queryParams);
                return new object[] { results.Count(), results.FirstOrDefault()?.Id ?? 0UL, data1.Id };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            int count = (int)results[0];
            ulong retrievedId = (ulong)results[1];
            ulong expectedId = (ulong)results[2];
            because.ItsTrue("query returned 1 matching entry", count == 1);
            because.ItsTrue("matched entry has correct Id", retrievedId == expectedId);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task BatchRetrieveAll()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(BatchRetrieveAll));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates entries and batch retrieves",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                TestRepoData data3 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);
                repository.Create(data3);
                int batchCount = 0;
                int totalItems = 0;
                repository.BatchRetrieveAll(typeof(TestRepoData), 2, batch =>
                {
                    batchCount++;
                    totalItems += batch.Count();
                });
                return new object[] { batchCount, totalItems };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            int batchCount = (int)results[0];
            int totalItems = (int)results[1];
            because.ItsTrue("received 2 batches (2+1)", batchCount == 2);
            because.ItsTrue("total items is 3", totalItems == 3);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchByProperty()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchByProperty));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates entries and searches by Uuid",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                TestRepoData data3 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);
                repository.Create(data3);

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Uuid", data2.Uuid);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                object? foundData = result.Results.FirstOrDefault()?.Data;
                string? foundUuid = (foundData as TestRepoData)?.Uuid;
                return new object[] { result.Success, result.TotalCount, foundUuid!, data2.Uuid };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            string foundUuid = (string)results[2];
            string expectedUuid = (string)results[3];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found exactly 1 result", count == 1);
            because.ItsTrue("found correct entry by Uuid", expectedUuid.Equals(foundUuid));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchMultiCriteria()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchMultiCriteria));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates entries and searches by multiple criteria",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Uuid", data1.Uuid)
                    .Where("Cuid", data1.Cuid);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                object? foundData = result.Results.FirstOrDefault()?.Data;
                string? foundCuid = (foundData as TestRepoData)?.Cuid;
                return new object[] { result.Success, result.TotalCount, foundCuid!, data1.Cuid };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            string foundCuid = (string)results[2];
            string expectedCuid = (string)results[3];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found exactly 1 result", count == 1);
            because.ItsTrue("found correct entry by Cuid", expectedCuid.Equals(foundCuid));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchAfterDelete()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchAfterDelete));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("creates, deletes, then searches",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);

                string deletedUuid = data1.Uuid;
                repository.Delete(data1);

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Uuid", deletedUuid);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("deleted entry not found in search", count == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchNoResults()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchNoResults));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("searches for non-existent value",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                repository.Create(data1);

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Uuid", "non-existent-uuid-value");

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("no results found", count == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task UpdateAPropertyToNull()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(UpdateAPropertyToNull));
        CleanDirectory(root);
        ClearedPropertyOutcome outcome = ClearAProperty(ConfigureTestRegistry(root));

        When.A<ObjectDataRepository>("updates a property to null over the file store",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) => outcome)
        .TheTest
        .ShouldPass<ClearedPropertyOutcome>((because, result) => AssertCleared(because, result))
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task EncryptedUpdateAPropertyToNull()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(EncryptedUpdateAPropertyToNull));
        CleanDirectory(root);
        ClearedPropertyOutcome outcome = ClearAProperty(ConfigureEncryptedTestRegistry(root));

        When.A<ObjectDataRepository>("updates a property to null over the encrypted file store",
            () => ConfigureEncryptedTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) => outcome)
        .TheTest
        .ShouldPass<ClearedPropertyOutcome>((because, result) => AssertCleared(because, result))
        .SoBeHappy()
        .UnlessItFailed();
    }

    // bam.data.objects#9: Update used to skip null properties, so a cleared value came back on every read.
    private static ClearedPropertyOutcome ClearAProperty(ServiceRegistry registry)
    {
        ObjectDataRepository repository = registry.Get<ObjectDataRepository>();
        IObjectDataStorageManager storage = registry.Get<IObjectDataStorageManager>();
        IObjectDataFactory factory = registry.Get<IObjectDataFactory>();

        TestRepoData neverNamed = repository.Create(new TestRepoData { Name = null!, Count = 1 });
        int neverNamedRevisions = storage.GetLatestRevisionNumber(NameOf(factory, neverNamed));

        string oldName = "named-" + Guid.NewGuid().ToString("N");
        TestRepoData created = repository.Create(new TestRepoData { Name = oldName, Count = 2, Modified = DateTime.UtcNow });
        created.Name = null!;
        created.Modified = null;
        repository.Update(created);
        int revisionsAfterClear = storage.GetLatestRevisionNumber(NameOf(factory, created));
        repository.Update(created);
        int revisionsAfterSecondUpdate = storage.GetLatestRevisionNumber(NameOf(factory, created));
        IPropertyDescriptor name = NameOf(factory, created);
        string? firstRevision = storage.ReadRevisions(factory.GetObjectData(created), name).First().Property.Decode() as string;

        TestRepoData? retrieved = repository.Retrieve<TestRepoData>(created.Id);
        TestRepoData? fromAll = repository.RetrieveAll<TestRepoData>().FirstOrDefault(item => item.Id == created.Id);
        ulong createdId = created.Id;
        TestRepoData? fromQuery = repository.Query<TestRepoData>(item => item.Id == createdId).FirstOrDefault();
        int oldNameMatches = repository.Query<TestRepoData>(new Dictionary<string, object> { { "Name", oldName } }).Count();
        // the predicate path filters what it reads back, so it found the stale value before the fix
        int oldNameScanMatches = repository.Query<TestRepoData>(item => item.Name == oldName).Count();

        return new ClearedPropertyOutcome(neverNamedRevisions, retrieved?.Name, retrieved?.Count ?? 0, retrieved?.Modified, fromAll?.Name, fromQuery?.Name,
            revisionsAfterClear, revisionsAfterSecondUpdate, firstRevision, oldName, oldNameMatches, oldNameScanMatches);
    }

    private static IPropertyDescriptor NameOf(IObjectDataFactory factory, TestRepoData data)
    {
        return new PropertyDescriptor
        {
            ObjectDataKey = factory.GetObjectData(data).GetObjectKey(),
            PropertyName = nameof(TestRepoData.Name),
            PropertyType = typeof(string)
        };
    }

    private static void AssertCleared(Because because, ClearedPropertyOutcome outcome)
    {
        because.ItsTrue("create writes no revision for a null property", outcome.NeverNamedRevisions == 0);
        because.ItsTrue("retrieve reads the cleared property back as null", outcome.Retrieved is null);
        because.ItsTrue("the other properties are kept", outcome.RetrievedCount == 2);
        because.ItsTrue("a nullable value type is cleared too", outcome.RetrievedModified is null);
        because.ItsTrue("retrieve-all reads it back as null", outcome.FromAll is null);
        because.ItsTrue("query reads it back as null", outcome.FromQuery is null);
        because.ItsTrue("clearing writes one new revision", outcome.RevisionsAfterClear == 2);
        because.ItsTrue("updating it while still null writes no further revision", outcome.RevisionsAfterSecondUpdate == 2);
        because.ItsTrue("the earlier value stays in the history", outcome.OldName.Equals(outcome.FirstRevision));
        because.ItsTrue("a query on the old value no longer finds it", outcome.OldNameMatches == 0);
        because.ItsTrue("a predicate query on the old value no longer finds it", outcome.OldNameScanMatches == 0);
    }

    [UnitTest]
    public async Task ClearAPropertyWhoseLatestRevisionCannotBeRead()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ClearAPropertyWhoseLatestRevisionCannotBeRead));
        CleanDirectory(root);

        // bam.data.objects#10 review: an unreadable latest revision must not skip the clear.
        When.A<ObjectDataRepository>("clears a property whose latest revision can't be read",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                IObjectDataStorageManager storage = registry.Get<IObjectDataStorageManager>();
                IObjectDataFactory factory = registry.Get<IObjectDataFactory>();
                TestRepoData created = repository.Create(new TestRepoData { Name = "unreadable-" + Guid.NewGuid().ToString("N"), Count = 3 });
                IPropertyDescriptor name = NameOf(factory, created);
                File.WriteAllText(storage.GetLatestPropertyStorageRevisionSlot(name).FullName!, "not a pointer");

                created.Name = null!;
                repository.Update(created);
                int revisions = storage.GetLatestRevisionNumber(name);
                TestRepoData? retrieved = repository.Retrieve<TestRepoData>(created.Id);
                return new UnreadableClearOutcome(revisions, retrieved is not null, retrieved?.Name);
            })
        .TheTest
        .ShouldPass<UnreadableClearOutcome>((because, outcome) =>
        {
            because.ItsTrue("a null revision is written over the unreadable one", outcome.Revisions == 2);
            because.ItsTrue("the object still reads back", outcome.Retrieved);
            because.ItsTrue("the property reads back as null", outcome.Name is null);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void DeleteTheValuesOnlyTheDeletedObjectUsed()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(DeleteTheValuesOnlyTheDeletedObjectUsed));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("deletes an object's values, keeping the ones another object shares (bam.data.objects#20)",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository => DeleteTwoSharingObjects(repository, root, false))
        .TheTest
        .ShouldPass<RawValueOutcome>(AssertRawValues)
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void DeleteTheValuesOnlyTheDeletedObjectUsedWhenEncrypted()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(DeleteTheValuesOnlyTheDeletedObjectUsedWhenEncrypted));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("deletes an object's encrypted values, keeping the shared ones",
            () => ConfigureEncryptedTestRegistry(root).Get<ObjectDataRepository>(),
            repository => DeleteTwoSharingObjects(repository, root, false))
        .TheTest
        .ShouldPass<RawValueOutcome>(AssertRawValues)
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepSharedValuesWrittenBeforeReferencesWereTracked()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(KeepSharedValuesWrittenBeforeReferencesWereTracked));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("rebuilds the references of a store written before they were tracked, then deletes",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository => DeleteTwoSharingObjects(repository, root, true))
        .TheTest
        .ShouldPass<RawValueOutcome>((because, outcome) =>
        {
            AssertRawValues(because, outcome);
            because.ItsTrue("the rebuild marks the references complete", outcome.ReferencesComplete);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void DeleteTheValuesOfClearedAndUnsetProperties()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(DeleteTheValuesOfClearedAndUnsetProperties));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("deletes values from what's stored: a cleared property, and an instance holding only the key (#21 review)",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            repository =>
            {
                TestRepoData cleared = repository.Create(new TestRepoData { Name = "cleared-" + Guid.NewGuid().ToString("N"), Count = 11 });
                cleared.Name = null!;
                repository.Update(cleared);
                bool clearedDeleted = repository.Delete(cleared);
                int afterCleared = CountFiles(Path.Combine(root, "raw"));

                TestRepoData full = repository.Create(new TestRepoData { Name = "keyonly-" + Guid.NewGuid().ToString("N"), Count = 12 });
                bool keyOnlyDeleted = repository.Delete(new TestRepoData { Id = full.Id, Uuid = full.Uuid, Cuid = full.Cuid });
                int afterKeyOnly = CountFiles(Path.Combine(root, "raw"));
                return new StoredValuesOutcome(clearedDeleted, afterCleared, keyOnlyDeleted, afterKeyOnly, repository.Retrieve<TestRepoData>(full.Id) is null);
            })
        .TheTest
        .ShouldPass<StoredValuesOutcome>((because, outcome) =>
        {
            because.ItsTrue($"a cleared property's old value goes with the object ({outcome.AfterCleared} raw files left)", outcome.ClearedDeleted && outcome.AfterCleared == 0);
            because.ItsTrue($"an instance holding only the key deletes every stored value ({outcome.AfterKeyOnly} raw files left)", outcome.KeyOnlyDeleted && outcome.AfterKeyOnly == 0);
            because.ItsTrue("and the object is gone", outcome.KeyOnlyGone);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishAFailedDeleteOnRetry()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(FinishAFailedDeleteOnRetry));
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("finishes a delete that failed part way when it's retried (#21 review)",
            () =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
                registry.For<IObjectDataStorageManager>().UseSingleton(manager);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                TestRepoData created = repository.Create(new TestRepoData { Name = "retry-" + Guid.NewGuid().ToString("N"), Count = 13 });
                manager.FailingDeletes = 1;
                bool first = repository.Delete(created);
                bool stillThere = repository.Retrieve<TestRepoData>(created.Id) is not null;
                bool second = repository.Delete(created);
                return new RetryOutcome(first, stillThere, second, CountFiles(Path.Combine(root, "raw")), CountDirectories(Path.Combine(root, "raw-refs")));
            })
        .TheTest
        .ShouldPass<RetryOutcome>((because, outcome) =>
        {
            because.ItsTrue("the first delete reports the failure", !outcome.FirstDeleted);
            because.ItsTrue("the object's pointers are still there to retry from", outcome.StillThere);
            because.ItsTrue("the retry succeeds", outcome.SecondDeleted);
            because.ItsTrue($"and leaves no values ({outcome.RawLeft}) and no reference directories ({outcome.ReferenceDirectoriesLeft})", outcome.RawLeft == 0 && outcome.ReferenceDirectoriesLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void UndoAWriteWhoseValueSaveFailed()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(UndoAWriteWhoseValueSaveFailed));
        FailedWriteShouldLeaveNothing(root, "a value save", manager => manager.FailingRawSaves = 1);
    }

    [UnitTest]
    public void UndoAWriteWhosePointerSaveFailed()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(UndoAWriteWhosePointerSaveFailed));
        FailedWriteShouldLeaveNothing(root, "a pointer save", manager => manager.FailingPointerSaves = 1);
    }

    [UnitTest]
    public void RestoreAValueReferencedWhileAFailedWriteIsUndone()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RestoreAValueReferencedWhileAFailedWriteIsUndone));
        string control = root + "-control";
        CleanDirectory(root);
        CleanDirectory(control);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("undoes a failed write while another object references its value (#21 review r3)",
            () =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
                registry.For<IObjectDataStorageManager>().UseSingleton(manager);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string name = "race-" + Guid.NewGuid().ToString("N");
                ObjectDataRepository clean = ConfigureTestRegistry(control).Get<ObjectDataRepository>();
                clean.Create(new TestRepoData { Name = name, Count = 31 });
                int expected = CountFiles(Path.Combine(control, "raw"));

                // Every pointer save fails, so every value's write is undone, and each undo's release sees a reference
                // appear right after it, as if another object had written the same value meanwhile.
                manager.FailingPointerSaves = 1000;
                manager.ReferenceAfterRelease = true;
                try
                {
                    repository.Create(new TestRepoData { Name = name, Count = 31 });
                }
                catch (Exception)
                {
                    // The failed create may throw or report failure; only what's stored matters here.
                }

                return new RacedUndoOutcome(expected, CountFiles(Path.Combine(root, "raw")));
            })
        .TheTest
        .ShouldPass<RacedUndoOutcome>((because, outcome) =>
        {
            because.ItsTrue($"every value the racing object refers to is still stored ({outcome.Stored} of {outcome.Expected})", outcome.Expected > 0 && outcome.Stored == outcome.Expected);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepTheEarlierRevisionWhenARewriteFails()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(KeepTheEarlierRevisionWhenARewriteFails));
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("fails to rewrite an object whose values haven't changed, then deletes it (#21 review r3)",
            () =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
                registry.For<IObjectDataStorageManager>().UseSingleton(manager);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string name = "rewrite-" + Guid.NewGuid().ToString("N");
                TestRepoData created = repository.Create(new TestRepoData { Name = name, Count = 37 });
                int rawBefore = CountFiles(Path.Combine(root, "raw"));
                int markersBefore = CountFiles(Path.Combine(root, "raw-refs"));

                // Every pointer save of the rewrite fails. The unchanged values are named by the first revision's
                // pointers, so their undo must keep both the marker and the value.
                manager.FailingPointerSaves = 1000;
                try
                {
                    repository.Update(created);
                }
                catch (Exception)
                {
                    // The failed update may throw or report failure; the first revision must still read back.
                }

                manager.FailingPointerSaves = 0;
                TestRepoData? read = repository.Retrieve<TestRepoData>(created.Id);
                bool readsBack = read is not null && read.Name == name && read.Count == 37;
                bool valuesKept = CountFiles(Path.Combine(root, "raw")) == rawBefore;
                bool markersKept = CountFiles(Path.Combine(root, "raw-refs")) == markersBefore;
                bool deleted = repository.Delete(read ?? created);
                return new FailedRewriteOutcome(readsBack, valuesKept, markersKept, deleted, CountFiles(Path.Combine(root, "raw")), CountDirectories(Path.Combine(root, "raw-refs")));
            })
        .TheTest
        .ShouldPass<FailedRewriteOutcome>((because, outcome) =>
        {
            because.ItsTrue("the first revision's name and count still read back", outcome.ReadsBack);
            because.ItsTrue("the unchanged values are still stored", outcome.ValuesKept);
            because.ItsTrue("their markers are still there", outcome.MarkersKept);
            because.ItsTrue("the delete succeeds", outcome.Deleted);
            because.ItsTrue($"and leaves no values ({outcome.RawLeft}) and no reference directories ({outcome.ReferenceDirectoriesLeft})", outcome.RawLeft == 0 && outcome.ReferenceDirectoriesLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static void FailedWriteShouldLeaveNothing(string root, string fault, Action<FaultingObjectDataStorageManager> arm)
    {
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>($"creates an object while {fault} fails, then deletes it (#21 review r2)",
            () =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
                registry.For<IObjectDataStorageManager>().UseSingleton(manager);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                TestRepoData data = new TestRepoData { Name = "undo-" + Guid.NewGuid().ToString("N"), Count = 29 };
                arm(manager);
                TestRepoData? created = null;
                try
                {
                    created = repository.Create(data);
                }
                catch (Exception)
                {
                    // A failed write may surface as an exception or as a partly written object; either way, delete it.
                }

                bool faultFired = manager.FailingRawSaves == 0 && manager.FailingPointerSaves == 0;
                bool deleted = repository.Delete(created ?? data);
                return new FailedWriteOutcome(faultFired, deleted, CountFiles(Path.Combine(root, "raw")), CountDirectories(Path.Combine(root, "raw-refs")));
            })
        .TheTest
        .ShouldPass<FailedWriteOutcome>((because, outcome) =>
        {
            because.ItsTrue("the fault fired", outcome.FaultFired);
            because.ItsTrue("the delete succeeds", outcome.Deleted);
            because.ItsTrue($"and leaves no values ({outcome.RawLeft}) and no reference directories ({outcome.ReferenceDirectoriesLeft})", outcome.RawLeft == 0 && outcome.ReferenceDirectoriesLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RestoreAValueAnotherObjectReferencedMeanwhile()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RestoreAValueAnotherObjectReferencedMeanwhile));
        CleanDirectory(root);
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("saves a value again when a reference appears between its release and its delete (#21 review)",
            () =>
            {
                ServiceRegistry registry = ConfigureTestRegistry(root);
                manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
                registry.For<IObjectDataStorageManager>().UseSingleton(manager);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                TestRepoData created = repository.Create(new TestRepoData { Name = "raced-" + Guid.NewGuid().ToString("N"), Count = 14 });
                int before = CountFiles(Path.Combine(root, "raw"));
                manager.ReferenceAfterRelease = true;
                bool deleted = repository.Delete(created);
                return new RestoreOutcome(deleted, before, CountFiles(Path.Combine(root, "raw")));
            })
        .TheTest
        .ShouldPass<RestoreOutcome>((because, outcome) =>
        {
            because.ItsTrue("the delete succeeds", outcome.Deleted);
            because.ItsTrue($"every value is back on disk ({outcome.Before} -> {outcome.After})", outcome.Before > 0 && outcome.After == outcome.Before);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepAnArchivedObjectsValues()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(KeepAnArchivedObjectsValues));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("keeps an archived object's values when objects sharing them are deleted (#21 review)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string sharedName = "archived-" + Guid.NewGuid().ToString("N");
                TestRepoData archived = repository.Create(new TestRepoData { Name = sharedName, Count = 15 });
                TestRepoData live = repository.Create(new TestRepoData { Name = sharedName, Count = 15 });
                IObjectDataArchiveResult archive = registry.Get<IObjectDataArchiver>().ArchiveAsync(archived).GetAwaiter().GetResult();

                // A later object at the archived key, deleted, must not release the archive's markers.
                TestRepoData successor = repository.Create(new TestRepoData { Uuid = archived.Uuid, Cuid = archived.Cuid, Name = sharedName, Count = 15 });
                bool successorDeleted = repository.Delete(successor);
                bool liveDeleted = repository.Delete(live);
                bool readableAfterDeletes = ArchivedValuesReadable(registry, archive.ArchivePath);

                // A store written before references were tracked: the rebuild finds the archive's pointers too.
                TestRepoData another = repository.Create(new TestRepoData { Name = sharedName, Count = 15 });
                Directory.Delete(Path.Combine(root, "raw-refs"), true);
                bool anotherDeleted = repository.Delete(another);
                return new ArchiveValuesOutcome(successorDeleted && liveDeleted && anotherDeleted, readableAfterDeletes, ArchivedValuesReadable(registry, archive.ArchivePath));
            })
        .TheTest
        .ShouldPass<ArchiveValuesOutcome>((because, outcome) =>
        {
            because.ItsTrue("the deletes succeed", outcome.Deleted);
            because.ItsTrue("the archived object's values still load after a successor at its key and a sharing object are deleted", outcome.ReadableAfterDeletes);
            because.ItsTrue("and after a rebuild of the references", outcome.ReadableAfterRebuild);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void SkipAPointerThatHoldsNoHash()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SkipAPointerThatHoldsNoHash));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("rebuilds and deletes past a pointer that holds no hash (#21 review)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                TestRepoData first = repository.Create(new TestRepoData { Name = "first-" + Guid.NewGuid().ToString("N"), Count = 16 });
                TestRepoData second = repository.Create(new TestRepoData { Name = "second-" + Guid.NewGuid().ToString("N"), Count = 17 });
                IObjectDataStorageManager storage = registry.Get<IObjectDataStorageManager>();
                string secondPath = storage.GetObjectStoragePath(registry.Get<IObjectDataFactory>().GetObjectData(second).GetObjectKey());
                string broken = Path.Combine(secondPath, "Name", "99", "dat");
                Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
                File.WriteAllBytes(broken, new byte[64]);
                Directory.Delete(Path.Combine(root, "raw-refs"), true);

                bool firstDeleted = repository.Delete(first);
                string report = File.ReadAllText(Path.Combine(root, "raw-refs", "complete"));
                bool secondDeleted = repository.Delete(second);
                return new BrokenPointerOutcome(firstDeleted, report.Contains("pointers that hold no hash: 1") && report.Contains(Path.Combine("Name", "99", "dat")), secondDeleted, CountFiles(Path.Combine(root, "raw")));
            })
        .TheTest
        .ShouldPass<BrokenPointerOutcome>((because, outcome) =>
        {
            because.ItsTrue("the rebuild completes and the delete succeeds", outcome.FirstDeleted);
            because.ItsTrue("the complete file names the pointer that held no hash", outcome.Reported);
            because.ItsTrue($"the object with the broken pointer still deletes, leaving no values ({outcome.RawLeft})", outcome.SecondDeleted && outcome.RawLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static bool ArchivedValuesReadable(ServiceRegistry registry, string archivePath)
    {
        IRawStorage raw = registry.Get<IObjectDataStorageManager>().GetRawStorage();
        HashSet<string> hashes = ObjectPointers.GetHashes(archivePath);
        if (hashes.Count == 0)
        {
            return false;
        }

        try
        {
            foreach (string hash in hashes)
            {
                raw.LoadHashHexString(hash);
            }

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static RawValueOutcome DeleteTwoSharingObjects(ObjectDataRepository repository, string root, bool forgetReferences)
    {
        string sharedName = "shared-" + Guid.NewGuid().ToString("N");
        TestRepoData first = repository.Create(new TestRepoData { Name = sharedName, Count = 7 });
        TestRepoData second = repository.Create(new TestRepoData { Name = sharedName, Count = 7 });
        string raw = Path.Combine(root, "raw");
        string references = Path.Combine(root, "raw-refs");
        if (forgetReferences && Directory.Exists(references))
        {
            Directory.Delete(references, true);
        }

        int beforeDelete = CountFiles(raw);
        bool firstDeleted = repository.Delete(first);
        int afterFirst = CountFiles(raw);
        TestRepoData? survivor = repository.Retrieve<TestRepoData>(second.Id);
        bool complete = File.Exists(Path.Combine(references, "complete"));
        bool secondDeleted = repository.Delete(second);
        return new RawValueOutcome(beforeDelete, firstDeleted, afterFirst, survivor?.Name == sharedName && survivor.Count == 7 && survivor.Uuid == second.Uuid,
            secondDeleted, CountFiles(raw), CountFiles(references) - (File.Exists(Path.Combine(references, "complete")) ? 1 : 0), complete,
            CountDirectories(raw) + CountDirectories(references));
    }

    private static void AssertRawValues(Because because, RawValueOutcome outcome)
    {
        because.ItsTrue("both deletes succeed", outcome.FirstDeleted && outcome.SecondDeleted);
        because.ItsTrue($"deleting the first object removes the values only it used ({outcome.BeforeDelete} -> {outcome.AfterFirst})", outcome.AfterFirst > 0 && outcome.AfterFirst < outcome.BeforeDelete);
        because.ItsTrue("the second object still reads its shared and own values", outcome.SurvivorIntact);
        because.ItsTrue($"deleting the second object leaves no values ({outcome.AfterSecond})", outcome.AfterSecond == 0);
        because.ItsTrue($"and no references ({outcome.ReferencesLeft})", outcome.ReferencesLeft == 0);
        because.ItsTrue($"and no directories named after a value's hash ({outcome.DirectoriesLeft})", outcome.DirectoriesLeft == 0);
    }

    private static int CountDirectories(string directory)
    {
        return Directory.Exists(directory) ? Directory.GetDirectories(directory, "*", SearchOption.AllDirectories).Length : 0;
    }

    private static int CountFiles(string directory)
    {
        return Directory.Exists(directory) ? Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length : 0;
    }

    private static void CleanDirectory(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    [UnitTest]
    public void NotDeadlockUnderASingleThreadedSynchronizationContext()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(NotDeadlockUnderASingleThreadedSynchronizationContext));
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("runs its synchronous methods on a thread with a single-threaded synchronization context",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            (repository) =>
            {
                IObjectDataSearchIndexer searchIndexer = registry.Get<IObjectDataSearchIndexer>();
                SynchronizationContextChecks checks = new SynchronizationContextChecks();
                using SingleThreadSynchronizationContext context = new SingleThreadSynchronizationContext();
                // Each call blocks on async work. With the continuations posted back to this
                // context's only thread, a missing ConfigureAwait(false) on any path hangs it.
                checks.Finished = context.Run(() =>
                {
                    TestRepoData created = repository.Create(new TestRepoData { Name = "on the context", Count = 1 });
                    checks.CreatedId = created.Id;
                    checks.Retrieved = repository.Retrieve<TestRepoData>(created.Id)?.Name == "on the context";
                    checks.RetrievedByUuid = repository.Retrieve<TestRepoData>(created.Uuid)?.Id == created.Id;
                    checks.RetrievedAll = repository.RetrieveAll<TestRepoData>().Any(item => item.Id == created.Id);
                    created.Count = 2;
                    checks.Updated = repository.Update(created).Count == 2;
                    checks.Queried = repository.Query<TestRepoData>(new Dictionary<string, object> { { nameof(TestRepoData.Name), "on the context" } }).Count();
                    searchIndexer.RebuildAsync<TestRepoData>().GetAwaiter().GetResult();
                    checks.Rebuilt = searchIndexer.HasIndex(typeof(TestRepoData));
                    // The scan fallback: a store with no search index.
                    Directory.Delete(Path.Combine(root, "search-index"), true);
                    checks.ScanQueried = repository.Query<TestRepoData>(new Dictionary<string, object> { { nameof(TestRepoData.Name), "on the context" } }).Count();
                    // IQueryFilter's scan path (only equality: other comparisons are bam.data.objects#15).
                    checks.FilterQueried = repository.Query<TestRepoData>((Bam.Data.QueryFilter)(Bam.Data.QueryFilter.Where(nameof(TestRepoData.Name)) == "on the context")).Count();
                    checks.Deleted = repository.Delete(created);
                }, TimeSpan.FromSeconds(30));
                return checks;
            })
        .TheTest
        .ShouldPass<SynchronizationContextChecks>((because, outcome) =>
        {
            because.ItsTrue("every call returned instead of hanging", outcome.Finished);
            because.ItsTrue("create assigned an id", outcome.CreatedId > 0);
            because.ItsTrue("retrieve by id found it", outcome.Retrieved);
            because.ItsTrue("retrieve by uuid found it", outcome.RetrievedByUuid);
            because.ItsTrue("retrieve all listed it", outcome.RetrievedAll);
            because.ItsTrue("update saved it", outcome.Updated);
            because.ItsTrue($"the dictionary query found it ({outcome.Queried})", outcome.Queried == 1);
            because.ItsTrue("the search index rebuilt", outcome.Rebuilt);
            because.ItsTrue($"the scan fallback found it ({outcome.ScanQueried})", outcome.ScanQueried == 1);
            because.ItsTrue($"the filter query's scan path found it ({outcome.FilterQueried})", outcome.FilterQueried == 1);
            because.ItsTrue("delete removed it", outcome.Deleted);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    // Written from the context's thread and read after Run returns.
    private sealed class SynchronizationContextChecks
    {
        public bool Finished { get; set; }
        public ulong CreatedId { get; set; }
        public bool Retrieved { get; set; }
        public bool RetrievedByUuid { get; set; }
        public bool RetrievedAll { get; set; }
        public bool Updated { get; set; }
        public int Queried { get; set; } = -1;
        public int FilterQueried { get; set; } = -1;
        public bool Rebuilt { get; set; }
        public int ScanQueried { get; set; } = -1;
        public bool Deleted { get; set; }
    }

    private static ServiceRegistry ConfigureTestRegistry(string root)
    {
        ServiceRegistry serviceRegistry = IntegrationTests.ConfigureDependencies(root);
        serviceRegistry
            .For<IObjectDecoder>().Use<JsonObjectDataEncoder>()
            .For<IPropertyWriter>().Use<PropertyWriter>()
            .For<IObjectDataStorageManager>().Use<FsObjectDataStorageManager>();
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

    private static ServiceRegistry ConfigureEncryptedTestRegistry(string root)
    {
        ServiceRegistry serviceRegistry = IntegrationTests.ConfigureDependencies(root);
        serviceRegistry
            .For<IAesKeySource>().Use(new AesKey())
            .For<IEncryptor>().Use<AesEncryptor>()
            .For<IDecryptor>().Use<AesDecryptor>();
        serviceRegistry
            .For<IObjectDecoder>().Use<JsonObjectDataEncoder>()
            .For<IPropertyWriter>().Use<PropertyWriter>()
            .For<IObjectDataStorageManager>().Use<EncryptedFsObjectDataStorageManager>();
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

    [UnitTest]
    public async Task SearchStartsWith()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchStartsWith));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("searches with StartsWith operator",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                repository.Create(new TestRepoData { Name = "JohnDoe" });
                repository.Create(new TestRepoData { Name = "JohnSmith" });
                repository.Create(new TestRepoData { Name = "JaneDoe" });

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Name", "John", SearchOperator.StartsWith);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found 2 entries starting with John", count == 2);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchEndsWith()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchEndsWith));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("searches with EndsWith operator",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                repository.Create(new TestRepoData { Name = "JohnDoe" });
                repository.Create(new TestRepoData { Name = "JohnSmith" });
                repository.Create(new TestRepoData { Name = "JaneDoe" });

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Name", "Smith", SearchOperator.EndsWith);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found 1 entry ending with Smith", count == 1);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchContains()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchContains));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("searches with Contains operator",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                repository.Create(new TestRepoData { Name = "JohnDoe" });
                repository.Create(new TestRepoData { Name = "JohnSmith" });
                repository.Create(new TestRepoData { Name = "JaneDoe" });

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Name", "Doe", SearchOperator.Contains);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found 2 entries containing Doe", count == 2);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchDoesntStartWith()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchDoesntStartWith));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("searches with DoesntStartWith operator",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                repository.Create(new TestRepoData { Name = "JohnDoe" });
                repository.Create(new TestRepoData { Name = "JohnSmith" });
                repository.Create(new TestRepoData { Name = "JaneDoe" });

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Name", "John", SearchOperator.DoesntStartWith);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found 1 entry not starting with John", count == 1);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchDoesntEndWith()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchDoesntEndWith));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("searches with DoesntEndWith operator",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                repository.Create(new TestRepoData { Name = "JohnDoe" });
                repository.Create(new TestRepoData { Name = "JohnSmith" });
                repository.Create(new TestRepoData { Name = "JaneDoe" });

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Name", "Doe", SearchOperator.DoesntEndWith);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found 1 entry not ending with Doe", count == 1);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task SearchDoesntContain()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(SearchDoesntContain));
        CleanDirectory(root);

        When.A<ObjectDataRepository>("searches with DoesntContain operator",
            () => ConfigureTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                repository.Create(new TestRepoData { Name = "JohnDoe" });
                repository.Create(new TestRepoData { Name = "JohnSmith" });
                repository.Create(new TestRepoData { Name = "JaneDoe" });

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Name", "Doe", SearchOperator.DoesntContain);

                IObjectDataSearcher searcher = ConfigureTestRegistry(root).Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found 1 entry not containing Doe", count == 1);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task EncryptedCreateAndRetrieve()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(EncryptedCreateAndRetrieve));
        CleanDirectory(root);
        TestRepoData data = new TestRepoData();

        When.A<ObjectDataRepository>("creates and retrieves via encrypted storage",
            () => ConfigureEncryptedTestRegistry(root).Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData created = repository.Create(data);
                TestRepoData retrieved = repository.Retrieve<TestRepoData>(created.Id);

                // Verify raw files on disk are not readable as plaintext JSON
                string rawDir = Path.Combine(root, "raw");
                bool rawFilesArePlaintext = false;
                if (Directory.Exists(rawDir))
                {
                    foreach (string file in Directory.GetFiles(rawDir, "dat", SearchOption.AllDirectories))
                    {
                        string content = File.ReadAllText(file);
                        if (content.Contains(data.Uuid))
                        {
                            rawFilesArePlaintext = true;
                            break;
                        }
                    }
                }

                return new object[] { created.Id, retrieved?.Id ?? 0UL, retrieved?.Uuid!, data.Uuid, rawFilesArePlaintext };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            ulong createdId = (ulong)results[0];
            ulong retrievedId = (ulong)results[1];
            string retrievedUuid = (string)results[2];
            string expectedUuid = (string)results[3];
            bool rawFilesArePlaintext = (bool)results[4];
            because.ItsTrue("created Id is greater than 0", createdId > 0);
            because.ItsTrue("retrieved Id equals created Id", retrievedId == createdId);
            because.ItsTrue("retrieved Uuid matches", expectedUuid.Equals(retrievedUuid));
            because.ItsTrue("raw files are NOT plaintext", !rawFilesArePlaintext);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task EncryptedSearchByProperty()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(EncryptedSearchByProperty));
        CleanDirectory(root);
        ServiceRegistry registry = ConfigureEncryptedTestRegistry(root);

        When.A<ObjectDataRepository>("creates entries and searches by Uuid via encrypted storage",
            () => registry.Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                TestRepoData data3 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);
                repository.Create(data3);

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Uuid", data2.Uuid);

                IObjectDataSearcher searcher = registry.Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                object? foundData = result.Results.FirstOrDefault()?.Data;
                string? foundUuid = (foundData as TestRepoData)?.Uuid;
                return new object[] { result.Success, result.TotalCount, foundUuid!, data2.Uuid };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            string foundUuid = (string)results[2];
            string expectedUuid = (string)results[3];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("found exactly 1 result", count == 1);
            because.ItsTrue("found correct entry by Uuid", expectedUuid.Equals(foundUuid));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public async Task EncryptedDeleteAndSearch()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(EncryptedDeleteAndSearch));
        CleanDirectory(root);
        ServiceRegistry registry = ConfigureEncryptedTestRegistry(root);

        When.A<ObjectDataRepository>("creates, deletes, then searches via encrypted storage",
            () => registry.Get<ObjectDataRepository>(),
            (repository) =>
            {
                TestRepoData data1 = new TestRepoData();
                TestRepoData data2 = new TestRepoData();
                repository.Create(data1);
                repository.Create(data2);

                string deletedUuid = data1.Uuid;
                repository.Delete(data1);

                ObjectDataSearch search = new ObjectDataSearch(typeof(TestRepoData))
                    .Where("Uuid", deletedUuid);

                IObjectDataSearcher searcher = registry.Get<IObjectDataSearcher>();
                IObjectDataSearchResult result = searcher.SearchAsync(search).GetAwaiter().GetResult();
                return new object[] { result.Success, result.TotalCount };
            })
        .TheTest
        .ShouldPass(because =>
        {
            object[] results = (object[])because.Result;
            bool success = (bool)results[0];
            int count = (int)results[1];
            because.ItsTrue("search succeeded", success);
            because.ItsTrue("deleted entry not found in search", count == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record ClearedPropertyOutcome(int NeverNamedRevisions, string? Retrieved, long RetrievedCount, DateTime? RetrievedModified, string? FromAll, string? FromQuery,
        int RevisionsAfterClear, int RevisionsAfterSecondUpdate, string? FirstRevision, string OldName, int OldNameMatches, int OldNameScanMatches);

    private sealed record UnreadableClearOutcome(int Revisions, bool Retrieved, string? Name);

    private sealed record StoredValuesOutcome(bool ClearedDeleted, int AfterCleared, bool KeyOnlyDeleted, int AfterKeyOnly, bool KeyOnlyGone);

    private sealed record RetryOutcome(bool FirstDeleted, bool StillThere, bool SecondDeleted, int RawLeft, int ReferenceDirectoriesLeft);

    private sealed record RestoreOutcome(bool Deleted, int Before, int After);

    private sealed record RacedUndoOutcome(int Expected, int Stored);

    private sealed record FailedRewriteOutcome(bool ReadsBack, bool ValuesKept, bool MarkersKept, bool Deleted, int RawLeft, int ReferenceDirectoriesLeft);

    private sealed record FailedWriteOutcome(bool FaultFired, bool Deleted, int RawLeft, int ReferenceDirectoriesLeft);

    private sealed record ArchiveValuesOutcome(bool Deleted, bool ReadableAfterDeletes, bool ReadableAfterRebuild);

    private sealed record BrokenPointerOutcome(bool FirstDeleted, bool Reported, bool SecondDeleted, int RawLeft);

    private sealed record RawValueOutcome(int BeforeDelete, bool FirstDeleted, int AfterFirst, bool SurvivorIntact, bool SecondDeleted, int AfterSecond, int ReferencesLeft, bool ReferencesComplete, int DirectoriesLeft);
}
