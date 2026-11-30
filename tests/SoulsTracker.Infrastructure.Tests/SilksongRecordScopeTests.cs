using System.IO;
using Soulstracker.DeathTracking;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongRecordScopeTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public void SilksongTotalsSurviveReopenAndRejectHollowKnightRecords()
    {
        Guid installation = Guid.NewGuid();
        Guid run = Guid.NewGuid();
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var session = new DeathSession(store, installation);
        session.Open(run, 1, true);
        session.AcceptedDeath();
        session.AcceptedDeath();
        session.Close();
        new DeathSession(store, installation).Open(run, 1, false);

        Assert.Equal(2, store.Load(run)?.Total);
        Assert.Throws<IOException>(() => new RecordStore(root).Load(run));
    }

    [Fact]
    public void ReusedSlotDoesNotReadThePreviousRun()
    {
        Guid installation = Guid.NewGuid();
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        var store = new RecordStore(root, DeathRecordGame.Silksong);
        var session = new DeathSession(store, installation);
        session.Open(first, 1, true);
        session.AcceptedDeath();
        session.Open(second, 1, true);

        Assert.Equal(1, store.Load(first)?.Total);
        Assert.Equal(0, store.Load(second)?.Total);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
