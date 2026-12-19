using System.IO;
using Soulstracker.DeathTracking;
using Soulstracker.Silksong;
using SoulsTracker.Infrastructure;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongRunTrackingTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public void OwnedStartupInvalidatesSavedReceiptBeforeARegistrationFailureAndReleasesLease()
    {
        Guid installation = Guid.NewGuid();
        Guid run = Guid.NewGuid();
        string records = Path.Combine(root, installation.ToString("D"));
        string writer = Path.Combine(records, "writer.lock");
        var store = new RecordStore(records, DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, installation);
        var reader = new SilksongRecordReader(root, () => false, (_, _, _) => false, () => DateTimeOffset.UtcNow);
        long started = DateTime.UtcNow.Ticks;
        tracking.Open(run, 1, true);
        tracking.AcceptedDeath();
        tracking.Close(retainForShutdown: true);
        tracking.PublishShutdown(42, started);
        Assert.Equal(run, reader.Read(root, installation).Record?.Run);

        // A competing startup cannot invalidate another writer's receipt.
        using (File.Open(writer, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => SilksongOwnedStartup.Initialize(records, installation, 43, started,
                () => Assert.Fail("Startup ran without the writer lease.")));
            Assert.Equal(run, reader.Read(root, installation).Record?.Run);
        }

        // Synthetic registration failure; the lease and saved-receipt readback are real.
        var failure = new InvalidOperationException("synthetic registration failure");
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            SilksongOwnedStartup.Initialize(records, installation, 43, started, () =>
            {
                Assert.Null(reader.Read(root, installation).Record);
                Assert.ThrowsAny<IOException>(() => File.Open(writer, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose());
                throw failure;
            })));

        using var reacquired = File.Open(writer, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.Null(reader.Read(root, installation).Record);
        Assert.Equal(1, store.Load(run)?.Total);
    }

    [Fact]
    public void FailedNativeLoadDoesNotPublishPreviousRunOnOrderlyQuit()
    {
        Guid installation = Guid.NewGuid();
        Guid run = Guid.NewGuid();
        var store = new RecordStore(Path.Combine(root, installation.ToString("D")), DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, installation);
        var reader = new SilksongRecordReader(root, () => false, (_, _, _) => false, () => DateTimeOffset.UtcNow);
        long started = DateTime.UtcNow.Ticks;
        tracking.Open(run, 1, true);
        tracking.AcceptedDeath();
        tracking.Close(retainForShutdown: true);
        tracking.PublishShutdown(42, started);
        Assert.Equal(run, reader.Read(root, installation).Record?.Run);

        tracking.BeginSelection(); // No successful-load callback follows this attempt.
        tracking.PublishShutdown(42, started);
        Assert.Null(reader.Read(root, installation).Record);
        Assert.Equal(1, store.Load(run)?.Total);
    }

    [Fact]
    public void LoadWithoutKnownIdentityCannotReplaceAnExistingBinding()
    {
        Guid installation = Guid.NewGuid();
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, installation);
        Guid original = Guid.NewGuid();
        tracking.Open(original, 1, true);
        tracking.AcceptedDeath();

        Assert.Throws<IOException>(() => tracking.Open(Guid.NewGuid(), 1, false));
        Assert.False(tracking.Available);
        Assert.Null(DeathRecord.Decode(File.ReadAllText(Path.Combine(root, "active.record")), DeathRecordGame.Silksong));
        Assert.Equal(1, store.Load(original)?.Total);
        tracking.AcceptedDeath();
        tracking.Open(original, 1, false);
        Assert.True(tracking.Available);
        Assert.Equal(1, store.Load(original)?.Total);
    }

    [Fact]
    public void MarkedSaveWithMissingHistoryCannotSilentlyStartAtZero()
    {
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, Guid.NewGuid());
        Guid imported = Guid.NewGuid();

        Assert.Throws<IOException>(() => tracking.Open(imported, 1, false));
        Assert.False(tracking.Available);
        Assert.Null(store.Load(imported));
    }

    [Fact]
    public void PreloadedUnmarkedSaveCanEnrollOnlyInSlotWithoutHistory()
    {
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, Guid.NewGuid());

        tracking.Open(1, () => tracking.Resolve(null, 1, false, null));
        Guid run = tracking.PublishedRecord!.Run;
        Assert.NotEqual(Guid.Empty, run);
        Assert.Equal(0, tracking.PublishedRecord?.Total);
        tracking.AcceptedDeath();
        tracking.Close();

        Assert.Throws<IOException>(() => tracking.Open(1, () => tracking.Resolve(null, 1, false, null)));
        Assert.Equal(1, store.Load(run)?.Total);
        tracking.Open(1, () => tracking.Resolve(run, 1, false, null));
        Assert.Equal(1, tracking.PublishedRecord?.Total);
    }

    [Fact]
    public void PendingEnrollmentBeforeRecordCreationRecoversOnlyTheSameUnmarkedSave()
    {
        Guid installation = Guid.NewGuid();
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var first = new SilksongRunTracking(store, installation);
        (Guid run, _) = first.Resolve(null, 1, false, new string('A', 64));

        var restarted = new SilksongRunTracking(store, installation);
        Assert.Throws<IOException>(() => restarted.Open(1, () => restarted.Resolve(null, 1, false, null)));
        Assert.Throws<IOException>(() => restarted.Open(1, () => restarted.Resolve(null, 1, false, new string('B', 64))));
        restarted.Open(1, () => restarted.Resolve(null, 1, false, new string('A', 64)));
        Assert.Equal(run, restarted.PublishedRecord?.Run);
        Assert.Equal(0, restarted.PublishedRecord?.Total);
        restarted.AcceptedDeath();

        restarted.ConfirmEnrollment(1, run);
        Assert.Throws<IOException>(() => restarted.Open(1, () => restarted.Resolve(null, 1, false, new string('A', 64))));
        restarted.Open(1, () => restarted.Resolve(run, 1, false, null));
        Assert.Equal(1, restarted.PublishedRecord?.Total);
    }

    [Fact]
    public void UnmarkedRestoreCannotRecoverPublishedRunEvenBeforeMarkedReload()
    {
        Guid installation = Guid.NewGuid();
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, installation);
        string fingerprint = new('A', 64);
        tracking.Open(1, () => tracking.Resolve(null, 1, false, fingerprint));
        Guid run = tracking.PublishedRecord!.Run;
        tracking.AcceptedDeath();
        tracking.Close();

        Assert.Throws<IOException>(() => tracking.Open(1, () => tracking.Resolve(null, 1, false, fingerprint)));
        tracking.Open(1, () => tracking.Resolve(run, 1, false, null));
        Assert.Equal(1, tracking.PublishedRecord?.Total);
    }

    [Fact]
    public void NewGameMayReplaceBindingAndRestoringMarkedOriginalKeepsItsTotal()
    {
        Guid installation = Guid.NewGuid();
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, installation);
        Guid original = Guid.NewGuid();
        Guid replacement = Guid.NewGuid();
        tracking.Open(original, 1, true);
        tracking.AcceptedDeath();
        tracking.Open(replacement, 1, true);
        tracking.AcceptedDeath();
        tracking.AcceptedDeath();
        tracking.Close();
        tracking.Open(original, 1, false);
        Assert.Equal(1, store.Load(original)?.Total);
        Assert.Equal(2, store.Load(replacement)?.Total);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
