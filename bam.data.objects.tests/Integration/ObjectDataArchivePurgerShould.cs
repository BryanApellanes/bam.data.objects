using Bam.Console;
using Bam.Data.Dynamic.Objects;
using Bam.Data.Dynamic.TestClasses;
using Bam.Data.Objects.Tests.TestClasses;
using Bam.Data.Repositories;
using Bam.DependencyInjection;
using Bam.Services;
using Bam.Storage;
using Bam.Test;

namespace Bam.Data.Objects.Tests.Integration;

[UnitTestMenu("ObjectDataArchivePurgerShould")]
public class ObjectDataArchivePurgerShould : UnitTestMenuContainer
{
    public ObjectDataArchivePurgerShould() : base()
    {
        Configure(svcRegistry => svcRegistry.CopyFrom(BamConsoleContext.GetDefaultServiceRegistry()));
    }

    [UnitTest]
    public void PurgeMatchingArchivedObjectsAndOnlyTheirValues()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(PurgeMatchingArchivedObjectsAndOnlyTheirValues));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("purges the archived objects a predicate matches (bam.data.objects#24)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string tag = Guid.NewGuid().ToString("N");
                IObjectDataArchiver archiver = registry.Get<IObjectDataArchiver>();

                // The purged object shares its Count with a live object and with a kept archived object, and has a
                // Name of its own.
                TestRepoData doomed = repository.Create(new TestRepoData { Name = "doomed-" + tag, Count = 41 });
                TestRepoData live = repository.Create(new TestRepoData { Name = "live-" + tag, Count = 41 });
                TestRepoData kept = repository.Create(new TestRepoData { Name = "kept-" + tag, Count = 41 });
                IObjectDataArchiveResult doomedArchive = archiver.ArchiveAsync(doomed).GetAwaiter().GetResult();
                IObjectDataArchiveResult keptArchive = archiver.ArchiveAsync(kept).GetAwaiter().GetResult();
                int rawBefore = CountFiles(Path.Combine(root, "raw"));

                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(data => data.Name == "doomed-" + tag).GetAwaiter().GetResult();

                TestRepoData? liveRead = repository.Retrieve<TestRepoData>(live.Id);
                IObjectDataArchivePurgeResult rerun = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(data => data.Name == "doomed-" + tag).GetAwaiter().GetResult();
                return new PurgeOutcome(
                    purge.Success,
                    purge.Purged,
                    Directory.Exists(doomedArchive.ArchivePath),
                    Directory.Exists(keptArchive.ArchivePath) && ArchivedValuesReadable(registry, keptArchive.ArchivePath),
                    liveRead is not null && liveRead.Name == "live-" + tag && liveRead.Count == 41,
                    rawBefore - CountFiles(Path.Combine(root, "raw")),
                    rerun.Success && rerun.Purged == 0);
            })
        .TheTest
        .ShouldPass<PurgeOutcome>((because, outcome) =>
        {
            because.ItsTrue("the purge succeeded and purged one object", outcome.Success && outcome.Purged == 1);
            because.ItsTrue("the purged object's archive directory is gone", !outcome.DoomedArchiveExists);
            because.ItsTrue("the non-matching archived object stays, with its values", outcome.KeptArchiveReadable);
            because.ItsTrue("the live object sharing a value still reads back", outcome.LiveReadsBack);
            because.ItsTrue($"values only the purged object used are deleted ({outcome.RawRemoved} removed)", outcome.RawRemoved > 0);
            because.ItsTrue("a rerun finds nothing more", outcome.RerunFindsNothing);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveNothingWhenTheLastHolderIsPurged()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(LeaveNothingWhenTheLastHolderIsPurged));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("purges every archived object of a type when nothing live remains (bam.data.objects#24)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                IObjectDataArchiver archiver = registry.Get<IObjectDataArchiver>();
                TestRepoData first = repository.Create(new TestRepoData { Name = "only-" + Guid.NewGuid().ToString("N"), Count = 43 });
                archiver.ArchiveAsync(first).GetAwaiter().GetResult();
                TestRepoData second = repository.Create(new TestRepoData { Name = first.Name, Count = 43 });
                archiver.ArchiveAsync(second).GetAwaiter().GetResult();

                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(data => data.Name == first.Name).GetAwaiter().GetResult();
                return new EmptiedOutcome(purge.Success, purge.Purged, CountFiles(Path.Combine(root, "raw")),
                    CountDirectories(Path.Combine(root, "raw-refs")), Directory.Exists(Path.Combine(root, "archive", "objects")) ? Directory.GetFileSystemEntries(Path.Combine(root, "archive", "objects")).Length : 0);
            })
        .TheTest
        .ShouldPass<EmptiedOutcome>((because, outcome) =>
        {
            because.ItsTrue("both archived objects are purged", outcome.Success && outcome.Purged == 2);
            because.ItsTrue($"no values ({outcome.RawLeft}) and no reference directories ({outcome.ReferenceDirectoriesLeft}) remain", outcome.RawLeft == 0 && outcome.ReferenceDirectoriesLeft == 0);
            because.ItsTrue($"the archive's empty type directories are pruned ({outcome.ArchiveEntriesLeft} left)", outcome.ArchiveEntriesLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishAFailedPurgeOnRetry()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(FinishAFailedPurgeOnRetry));
        CleanDirectory(root);
        ServiceRegistry registry = null!;
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("finishes a purge that failed part way when it's run again (bam.data.objects#24)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
                registry.For<IObjectDataStorageManager>().UseSingleton(manager);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                TestRepoData doomed = repository.Create(new TestRepoData { Name = "retry-" + Guid.NewGuid().ToString("N"), Count = 47 });
                IObjectDataArchiveResult archive = registry.Get<IObjectDataArchiver>().ArchiveAsync(doomed).GetAwaiter().GetResult();
                IObjectDataArchivePurger purger = registry.Get<IObjectDataArchivePurger>();

                manager.FailingDeletes = 1;
                IObjectDataArchivePurgeResult first = purger.PurgeAsync<TestRepoData>(data => data.Name == doomed.Name).GetAwaiter().GetResult();
                bool stillThere = Directory.Exists(archive.ArchivePath);
                IObjectDataArchivePurgeResult second = purger.PurgeAsync<TestRepoData>(data => data.Name == doomed.Name).GetAwaiter().GetResult();
                return new RetryPurgeOutcome(first.Success, first.Failures.Count, stillThere, second.Success, second.Purged,
                    CountFiles(Path.Combine(root, "raw")), CountDirectories(Path.Combine(root, "raw-refs")));
            })
        .TheTest
        .ShouldPass<RetryPurgeOutcome>((because, outcome) =>
        {
            because.ItsTrue("the first purge reports the failure", !outcome.FirstSuccess && outcome.FirstFailures == 1);
            because.ItsTrue("the archived pointers are still there to retry from", outcome.StillThere);
            because.ItsTrue("the rerun purges it", outcome.SecondSuccess && outcome.SecondPurged == 1);
            because.ItsTrue($"and leaves no values ({outcome.RawLeft}) and no reference directories ({outcome.ReferenceDirectoriesLeft})", outcome.RawLeft == 0 && outcome.ReferenceDirectoriesLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FinishAPurgeThatAlreadyDeletedSomeValues()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(FinishAPurgeThatAlreadyDeletedSomeValues));
        CleanDirectory(root);
        ServiceRegistry registry = null!;
        FaultingObjectDataStorageManager manager = null!;

        When.A<ObjectDataRepository>("finishes a purge whose first value delete went through and second failed (bam.data.objects#28 review)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                manager = new FaultingObjectDataStorageManager(registry.Get<IRootStorageHolder>(), registry.Get<IObjectDataFactory>());
                registry.For<IObjectDataStorageManager>().UseSingleton(manager);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                TestRepoData doomed = repository.Create(new TestRepoData { Name = "half-" + Guid.NewGuid().ToString("N"), Count = 53 });
                IObjectDataArchiveResult archive = registry.Get<IObjectDataArchiver>().ArchiveAsync(doomed).GetAwaiter().GetResult();
                IObjectDataArchivePurger purger = registry.Get<IObjectDataArchivePurger>();

                manager.DeletesBeforeFailing = 1;
                manager.FailingDeletes = 1;
                IObjectDataArchivePurgeResult first = purger.PurgeAsync<TestRepoData>(data => data.Name == doomed.Name).GetAwaiter().GetResult();
                bool marked = File.Exists(Path.Combine(archive.ArchivePath, ObjectDataArchivePurger.PurgeMark));
                IObjectDataArchivePurgeResult second = purger.PurgeAsync<TestRepoData>(data => data.Name == doomed.Name).GetAwaiter().GetResult();
                return new HalfPurgeOutcome(first.Failures.Count, marked, second.Success, second.Purged, second.Unreadable.Count,
                    Directory.Exists(archive.ArchivePath), CountFiles(Path.Combine(root, "raw")), CountDirectories(Path.Combine(root, "raw-refs")));
            })
        .TheTest
        .ShouldPass<HalfPurgeOutcome>((because, outcome) =>
        {
            because.ItsTrue("the first purge reports one failure and leaves the purge mark", outcome.FirstFailures == 1 && outcome.Marked);
            because.ItsTrue($"the rerun purges it without reading it ({outcome.SecondUnreadable} unreadable)", outcome.SecondSuccess && outcome.SecondPurged == 1 && outcome.SecondUnreadable == 0);
            because.ItsTrue("the archive directory is gone", !outcome.ArchiveExists);
            because.ItsTrue($"and no values ({outcome.RawLeft}) and no reference directories ({outcome.ReferenceDirectoriesLeft}) remain", outcome.RawLeft == 0 && outcome.ReferenceDirectoriesLeft == 0);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReportARowWhoseMatchKeyPointerIsDamagedAndKeepIt()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReportARowWhoseMatchKeyPointerIsDamagedAndKeepIt));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("purges by Name when the archived row's Name pointer is empty (bam.data.objects#31)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string name = "deleted-" + Guid.NewGuid().ToString("N");
                TestRepoData row = repository.Create(new TestRepoData { Name = name, Count = 71 });
                IObjectDataArchiveResult archive = registry.Get<IObjectDataArchiver>().ArchiveAsync(row).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(archive.ArchivePath, "Name", "1", "dat"), string.Empty);

                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(data => data.Name == name).GetAwaiter().GetResult();
                return new DamagedPointerOutcome(purge.Success, purge.Purged, purge.Unreadable.Count,
                    purge.Unreadable.Count == 1 && purge.Unreadable[0].Contains("Name", StringComparison.Ordinal),
                    Directory.Exists(archive.ArchivePath));
            })
        .TheTest
        .ShouldPass<DamagedPointerOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the row is reported unreadable, naming the property ({outcome.Unreadable} unreadable)", outcome.Unreadable == 1 && outcome.NamesProperty);
            because.ItsTrue("nothing is purged and the archive is kept", outcome.Purged == 0 && outcome.ArchiveKept);
            because.ItsTrue("so the purge doesn't report success, and the caller can't report the delete done", !outcome.Success);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReportAMatchingRowWithAnotherDamagedPointerAndKeepIt()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReportAMatchingRowWithAnotherDamagedPointerAndKeepIt));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("purges a row that matches by Name when its Count pointer isn't a hash (bam.data.objects#31)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string name = "matching-" + Guid.NewGuid().ToString("N");
                TestRepoData row = repository.Create(new TestRepoData { Name = name, Count = 73 });
                IObjectDataArchiveResult archive = registry.Get<IObjectDataArchiver>().ArchiveAsync(row).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(archive.ArchivePath, "Count", "1", "dat"), "not a hash");

                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(data => data.Name == name).GetAwaiter().GetResult();
                return new DamagedPointerOutcome(purge.Success, purge.Purged, purge.Unreadable.Count,
                    purge.Unreadable.Count == 1 && purge.Unreadable[0].Contains("Count", StringComparison.Ordinal),
                    Directory.Exists(archive.ArchivePath));
            })
        .TheTest
        .ShouldPass<DamagedPointerOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the row is reported unreadable, naming the property ({outcome.Unreadable} unreadable)", outcome.Unreadable == 1 && outcome.NamesProperty);
            because.ItsTrue("it isn't purged with the damaged value left unretired: the archive is kept", outcome.Purged == 0 && outcome.ArchiveKept);
            because.ItsTrue("so the purge doesn't report success", !outcome.Success);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReportAMatchingRowWithADamagedOlderRevisionAndKeepIt()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(ReportAMatchingRowWithADamagedOlderRevisionAndKeepIt));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("purges by the current Name when the row's first Name revision pointer is empty (bam.data.objects#36 review)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string name = "renamed-" + Guid.NewGuid().ToString("N");
                TestRepoData row = repository.Create(new TestRepoData { Name = "first-" + Guid.NewGuid().ToString("N"), Count = 79 });
                row.Name = name;
                repository.Update(row);
                IObjectDataArchiveResult archive = registry.Get<IObjectDataArchiver>().ArchiveAsync(row).GetAwaiter().GetResult();
                bool twoRevisions = File.Exists(Path.Combine(archive.ArchivePath, "Name", "2", "dat"));
                File.WriteAllText(Path.Combine(archive.ArchivePath, "Name", "1", "dat"), string.Empty);

                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(data => data.Name == name).GetAwaiter().GetResult();
                return new OlderRevisionOutcome(twoRevisions, purge.Success, purge.Purged, purge.Unreadable.Count,
                    purge.Unreadable.Count == 1 && purge.Unreadable[0].Contains(Path.Combine("Name", "1", "dat"), StringComparison.Ordinal),
                    Directory.Exists(archive.ArchivePath) && !File.Exists(Path.Combine(archive.ArchivePath, ".purging")));
            })
        .TheTest
        .ShouldPass<OlderRevisionOutcome>((because, outcome) =>
        {
            because.ItsTrue("the archived row has two Name revisions", outcome.TwoRevisions);
            because.ItsTrue($"the row is reported unreadable, naming the damaged pointer ({outcome.Unreadable} unreadable)", outcome.Unreadable == 1 && outcome.NamesPointer);
            because.ItsTrue("nothing is purged and the archive is kept, unmarked", outcome.Purged == 0 && outcome.ArchiveKeptUnmarked);
            because.ItsTrue("so the purge doesn't report success", !outcome.Success);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private sealed record OlderRevisionOutcome(bool TwoRevisions, bool Success, int Purged, int Unreadable, bool NamesPointer, bool ArchiveKeptUnmarked);

    private sealed record DamagedPointerOutcome(bool Success, int Purged, int Unreadable, bool NamesProperty, bool ArchiveKept);

    [UnitTest]
    public void LeaveDirectoriesItCanNotReadOrThatHoldNoArchivedObject()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(LeaveDirectoriesItCanNotReadOrThatHoldNoArchivedObject));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("leaves a nested type directory and an unreadable archive alone, even when everything matches (bam.data.objects#28 review)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                IObjectDataArchiver archiver = registry.Get<IObjectDataArchiver>();
                string typeDirectory = ArchivePaths.GetTypeDirectory(root, typeof(TestRepoData));
                string nested = Path.Combine(typeDirectory, "Nested", "some-key", "Value", "1");
                Directory.CreateDirectory(nested);
                File.WriteAllText(Path.Combine(nested, "dat"), new string('a', 64));

                TestRepoData broken = repository.Create(new TestRepoData { Name = "broken-" + Guid.NewGuid().ToString("N"), Count = 59 });
                IObjectDataArchiveResult brokenArchive = archiver.ArchiveAsync(broken).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(brokenArchive.ArchivePath, "Name", "1", "dat"), new string('0', 64));
                TestRepoData doomed = repository.Create(new TestRepoData { Name = "fine-" + Guid.NewGuid().ToString("N"), Count = 61 });
                archiver.ArchiveAsync(doomed).GetAwaiter().GetResult();

                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(_ => true).GetAwaiter().GetResult();
                return new LeftAloneOutcome(purge.Success, purge.Purged, purge.Unreadable.Count, purge.Failures.Count,
                    File.Exists(Path.Combine(nested, "dat")), Directory.Exists(brokenArchive.ArchivePath));
            })
        .TheTest
        .ShouldPass<LeftAloneOutcome>((because, outcome) =>
        {
            because.ItsTrue($"only the readable archived object is purged ({outcome.Purged})", outcome.Purged == 1);
            because.ItsTrue("the nested directory isn't touched or counted", outcome.NestedKept);
            because.ItsTrue($"the unreadable archive is reported ({outcome.Unreadable} unreadable, {outcome.Failures} failed) and kept",
                outcome.Unreadable == 1 && outcome.Failures == 0 && outcome.BrokenKept);
            because.ItsTrue("so the purge doesn't report success", !outcome.Success);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void GoOnWhenThePredicateThrows()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(GoOnWhenThePredicateThrows));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("reports an archived object whose predicate call throws and purges the rest (bam.data.objects#28 review)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                IObjectDataArchiver archiver = registry.Get<IObjectDataArchiver>();
                string tag = Guid.NewGuid().ToString("N");
                TestRepoData throwing = repository.Create(new TestRepoData { Name = "throws-" + tag, Count = 67 });
                IObjectDataArchiveResult throwingArchive = archiver.ArchiveAsync(throwing).GetAwaiter().GetResult();
                TestRepoData doomed = repository.Create(new TestRepoData { Name = "goes-" + tag, Count = 71 });
                IObjectDataArchiveResult doomedArchive = archiver.ArchiveAsync(doomed).GetAwaiter().GetResult();

                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(data => data.Name == throwing.Name ? throw new InvalidOperationException("no") : true)
                    .GetAwaiter().GetResult();
                return new ThrowingPredicateOutcome(purge.Success, purge.Purged, purge.Unreadable.Count,
                    purge.Unreadable.Count == 1 && purge.Unreadable[0].Contains("predicate"),
                    Directory.Exists(throwingArchive.ArchivePath), Directory.Exists(doomedArchive.ArchivePath));
            })
        .TheTest
        .ShouldPass<ThrowingPredicateOutcome>((because, outcome) =>
        {
            because.ItsTrue($"the other archived object is purged ({outcome.Purged})", outcome.Purged == 1 && !outcome.DoomedExists);
            because.ItsTrue("the throwing one is reported unreadable, naming the predicate, and kept", outcome.Unreadable == 1 && outcome.NamesPredicate && outcome.ThrowingKept);
            because.ItsTrue("so the purge doesn't report success", !outcome.Success);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RemoveAnEmptyDirectoryAPurgeLeftBehind()
    {
        string root = Path.Combine(Environment.CurrentDirectory, nameof(RemoveAnEmptyDirectoryAPurgeLeftBehind));
        CleanDirectory(root);
        ServiceRegistry registry = null!;

        When.A<ObjectDataRepository>("removes an empty archive directory left by an interrupted purge (bam.data.objects#28 review)",
            () =>
            {
                registry = ConfigureTestRegistry(root);
                return registry.Get<ObjectDataRepository>();
            },
            repository =>
            {
                string leftover = Path.Combine(ArchivePaths.GetTypeDirectory(root, typeof(TestRepoData)), "left-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(leftover);
                IObjectDataArchivePurgeResult purge = registry.Get<IObjectDataArchivePurger>()
                    .PurgeAsync<TestRepoData>(_ => false).GetAwaiter().GetResult();
                return new LeftoverOutcome(purge.Success, purge.Purged, Directory.Exists(leftover),
                    Directory.Exists(Path.Combine(root, "archive", "objects")) ? Directory.GetFileSystemEntries(Path.Combine(root, "archive", "objects")).Length : 0);
            })
        .TheTest
        .ShouldPass<LeftoverOutcome>((because, outcome) =>
        {
            because.ItsTrue("the purge succeeds without counting it", outcome.Success && outcome.Purged == 0);
            because.ItsTrue($"the empty directory and its empty parents are gone ({outcome.ArchiveEntriesLeft} left)", !outcome.LeftoverExists && outcome.ArchiveEntriesLeft == 0);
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
            .For<IObjectDataArchivePurger>().Use<ObjectDataArchivePurger>()
            .For<IObjectDataSearchIndexer>().Use<ObjectDataSearchIndexer>()
            .For<IObjectDataSearcher>().Use<ObjectDataSearcher>();
        return serviceRegistry;
    }

    private sealed record PurgeOutcome(bool Success, int Purged, bool DoomedArchiveExists, bool KeptArchiveReadable, bool LiveReadsBack, int RawRemoved, bool RerunFindsNothing);

    private sealed record EmptiedOutcome(bool Success, int Purged, int RawLeft, int ReferenceDirectoriesLeft, int ArchiveEntriesLeft);

    private sealed record ThrowingPredicateOutcome(bool Success, int Purged, int Unreadable, bool NamesPredicate, bool ThrowingKept, bool DoomedExists);

    private sealed record LeftoverOutcome(bool Success, int Purged, bool LeftoverExists, int ArchiveEntriesLeft);

    private sealed record HalfPurgeOutcome(int FirstFailures, bool Marked, bool SecondSuccess, int SecondPurged, int SecondUnreadable, bool ArchiveExists, int RawLeft, int ReferenceDirectoriesLeft);

    private sealed record LeftAloneOutcome(bool Success, int Purged, int Unreadable, int Failures, bool NestedKept, bool BrokenKept);

    private sealed record RetryPurgeOutcome(bool FirstSuccess, int FirstFailures, bool StillThere, bool SecondSuccess, int SecondPurged, int RawLeft, int ReferenceDirectoriesLeft);
}
