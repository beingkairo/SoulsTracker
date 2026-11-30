using System.Diagnostics;
using System.Globalization;
using Soulstracker.DeathTracking;
using SoulsTracker.Domain;

namespace SoulsTracker.Infrastructure;

/// <summary>Reads an installation-scoped total without inferring game events.</summary>
public sealed class SilksongRecordReader : IRuntimeGameDeathReader
{
    private readonly string root;
    private readonly Func<bool> running;
    private readonly Func<string, int, long, bool> matchesProcess;
    private readonly Func<DateTimeOffset> now;
    private SilksongConfiguration configuration = SilksongConfiguration.Default;

    public SilksongRecordReader() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SoulsTracker", "SilksongRecords"), SilksongInstallDiscovery.Running, MatchesProcess, () => DateTimeOffset.UtcNow)
    { }

    internal SilksongRecordReader(string root, Func<bool> running, Func<string, int, long, bool> matchesProcess, Func<DateTimeOffset> now)
    {
        this.root = root;
        this.running = running;
        this.matchesProcess = matchesProcess;
        this.now = now;
    }

    public GameId GameId => GameId.Silksong;

    public void Configure(SilksongConfiguration value) => Volatile.Write(ref configuration, value);

    public ValueTask<RuntimeGameReadResult?> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SilksongConfiguration current = Volatile.Read(ref configuration);
        if (current.GameDirectory is not { } directory || current.InstallationId is not { } id || id == Guid.Empty ||
            SilksongPluginInstaller.ReadInstalledIdentity(directory) != id)
            return ValueTask.FromResult<RuntimeGameReadResult?>(RuntimeGameReadResult.FromSilksong(null, "Tracking not installed"));
        (DeathRecord? record, string status) = Read(directory, id);
        PersistentPluginObservation? observation = record is null ? null :
            new(EffectiveDeathTotalResult.SilksongSourceIdentityFor(current), record.Run, record.Slot, record.Total, record.Revision, now());
        return ValueTask.FromResult<RuntimeGameReadResult?>(RuntimeGameReadResult.FromSilksong(observation, status));
    }

    internal (DeathRecord? Record, string Status) Read(string directory, Guid installation)
    {
        if (installation == Guid.Empty) return (null, "Not installed");
        try
        {
            string installationRoot = Path.Combine(root, installation.ToString("D"));
            string activeFile = Path.Combine(installationRoot, "active.record");
            string active = ReadBounded(activeFile);
            DeathRecord? record = DeathRecord.Decode(active, DeathRecordGame.Silksong);
            if (record is null || record.Installation != installation) return (null, "Tracking unavailable");
            string runFile = Path.Combine(installationRoot, record.Run.ToString("D") + ".record");
            if (ReadBounded(runFile) != active) return (null, "Tracking unavailable");

            bool online = running();
            string statusFile = Path.Combine(installationRoot, "tracking.status");
            string status = ReadBounded(statusFile);
            string executable = Path.Combine(Path.GetFullPath(directory), SilksongInstallDiscovery.Executable);
            if (!MatchesStatus(status, executable, record, online)) return (null, "Tracking unavailable");
            if (ReadBounded(activeFile) != active || ReadBounded(runFile) != active ||
                ReadBounded(statusFile) != status || running() != online) return (null, "Tracking unavailable");
            return (record, online ? "Tracking active" : "Saved total (game closed)");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return (null, "Tracking unavailable"); }
    }

    private bool MatchesStatus(string status, string executable, DeathRecord record, bool online)
    {
        string[] fields = status.Split('\n');
        return fields.Length == 8 && fields[0] == "SOULSTRACKER-SS-STATUS-2" && fields[1] == record.Installation.ToString("D") &&
            int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int pid) && pid > 0 &&
            long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out long started) && started > 0 &&
            long.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out long ticks) && ticks >= started && ticks <= DateTime.MaxValue.Ticks &&
            fields[5] == (online ? "" : "saved:") + record.Run.ToString("D") &&
            fields[6] == record.Revision.ToString(CultureInfo.InvariantCulture) && fields[7].Length == 0 &&
            (!online || (now().UtcTicks - ticks is >= 0 and <= TimeSpan.TicksPerSecond * 10 && matchesProcess(executable, pid, started)));
    }

    private static string ReadBounded(string file)
    {
        HollowKnightInstallDiscovery.EnsureSafePath(file);
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > 2048) throw new IOException("Tracking record exceeds the size limit.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static bool MatchesProcess(string executable, int pid, long ticks)
    {
        using Process process = Process.GetProcessById(pid);
        return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == ticks &&
            string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase);
    }
}
