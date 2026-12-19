using System.IO;
using Soulstracker.DeathTracking;
using SoulsTracker.Infrastructure;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongRecordReaderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    [Fact]
    public void OnlineRecordRequiresHeartbeatForExactRunRevisionAndProcess()
    {
        var now = DateTimeOffset.UtcNow;
        long processStart = now.UtcTicks;
        Guid installation = Guid.NewGuid();
        Guid run = Guid.NewGuid();
        string game = Path.Combine(root, "game");
        string records = Path.Combine(root, installation.ToString("D"));
        var store = new RecordStore(records, DeathRecordGame.Silksong);
        var record = new DeathRecord(installation, run, 1, 4, 5, now.UtcTicks, DeathRecordGame.Silksong);
        store.Commit(record);
        var reader = new SilksongRecordReader(root, () => true,
            (path, pid, start) => path == Path.Combine(game, "Hollow Knight Silksong.exe") && pid == 42 && start == processStart,
            () => now);
        store.WriteSilksongStatus(installation, 42, now.UtcTicks, new DeathRecord(installation, run, 1, 3, 4, now.UtcTicks, DeathRecordGame.Silksong));
        Assert.Null(reader.Read(game, installation).Record);
        store.WriteSilksongStatus(installation, 43, now.UtcTicks, record);
        Assert.Null(reader.Read(game, installation).Record);
        store.WriteSilksongStatus(installation, 42, now.UtcTicks,
            new DeathRecord(installation, Guid.NewGuid(), 1, 4, 5, now.UtcTicks, DeathRecordGame.Silksong));
        Assert.Null(reader.Read(game, installation).Record);
        store.WriteSilksongStatus(installation, 42, now.UtcTicks, record);
        now = DateTimeOffset.UtcNow;
        Assert.Equal(4, reader.Read(game, installation).Record?.Total);
        now = now.AddSeconds(20);
        Assert.Null(reader.Read(game, installation).Record);
    }

    [Fact]
    public void OfflineReadRejectsInconsistentAndForeignRecords()
    {
        Guid installation = Guid.NewGuid();
        Guid run = Guid.NewGuid();
        string records = Path.Combine(root, installation.ToString("D"));
        var store = new RecordStore(records, DeathRecordGame.Silksong);
        var record = new DeathRecord(installation, run, 1, 1, 2, DateTime.UtcNow.Ticks, DeathRecordGame.Silksong);
        var reader = new SilksongRecordReader(root, () => false, (_, _, _) => false, () => DateTimeOffset.UtcNow);
        store.Publish(record);
        Assert.Null(reader.Read(root, installation).Record);
        store.Commit(record);
        store.WriteSilksongStatus(installation, 42, DateTime.UtcNow.Ticks, record);
        Assert.Null(reader.Read(root, installation).Record);
        store.WriteSilksongStatus(installation, 42, DateTime.UtcNow.Ticks, null);
        Assert.Null(reader.Read(root, installation).Record);

        store.WriteSilksongStatus(installation, 42, DateTime.UtcNow.Ticks, record, closed: true);
        Assert.Equal(1, reader.Read(root, installation).Record?.Total);
        File.WriteAllText(Path.Combine(records, "active.record"), record.Encode().Replace("\n1\n1\n2\n", "\n1\n0\n2\n", StringComparison.Ordinal));
        Assert.Null(reader.Read(root, installation).Record);
        Assert.Equal(1, store.Load(run)?.Total);
        new RecordStore(records).Commit(new DeathRecord(installation, run, 1, 1, 2, DateTime.UtcNow.Ticks));
        Assert.Null(reader.Read(root, installation).Record);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
