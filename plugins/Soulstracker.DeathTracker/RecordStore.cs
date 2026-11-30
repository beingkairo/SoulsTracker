using System;
using System.IO;
using System.Text;

namespace Soulstracker.DeathTracking;

/// <summary>Plugin-owned durable records. Invalid existing state never silently becomes zero.</summary>
public sealed class RecordStore
{
    private readonly string root;
    public RecordStore(string directory, DeathRecordGame game = DeathRecordGame.HollowKnight)
    {
        root = Path.GetFullPath(directory);
        Game = game;
    }

    internal DeathRecordGame Game { get; }

    public DeathRecord? Load(Guid run)
    {
        string path = Path.Combine(root, run.ToString("D") + ".record");
        if (!File.Exists(path)) return null;
        SafePath(path);
        var info = new FileInfo(path);
        if (info.Length > 2048) throw new IOException("Death record is too large.");
        DeathRecord? record = DeathRecord.Decode(File.ReadAllText(path, Encoding.UTF8), Game);
        if (record == null || record.Run != run) throw new IOException("Death record is corrupt; tracking stopped.");
        return record;
    }

    public void Commit(DeathRecord record)
    {
        RequireGame(record);
        AtomicWrite(Path.Combine(root, record.Run.ToString("D") + ".record"), record.Encode());
        Publish(record);
    }

    public void Publish(DeathRecord record)
    {
        RequireGame(record);
        AtomicWrite(Path.Combine(root, "active.record"), record.Encode());
    }

    internal void InvalidateSilksongActiveRecord()
    {
        if (Game != DeathRecordGame.Silksong) throw new IOException("Tracking game mismatch.");
        AtomicWrite(Path.Combine(root, "active.record"), "SOULSTRACKER-SS-UNAVAILABLE\n");
    }

    public bool HasSlot(int slot) => File.Exists(Path.Combine(root, "slot-" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".binding"));
    public void Bind(DeathRecord record)
    {
        RequireGame(record);
        AtomicWrite(Path.Combine(root, "slot-" + record.Slot.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".binding"), record.Run.ToString("D"));
    }

    public void WriteStatus(Guid installation, int processId, long startedTicks, bool available)
    {
        AtomicWrite(Path.Combine(root, "tracking.status"), string.Join("\n", "SOULSTRACKER-" + DeathRecord.GameTag(Game) + "-STATUS-1", installation.ToString("D"),
            processId.ToString(System.Globalization.CultureInfo.InvariantCulture), startedTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture), available ? "active" : "unavailable") + "\n");
    }

    internal void WriteSilksongStatus(Guid installation, int processId, long startedTicks, DeathRecord? active, bool closed = false)
    {
        if (Game != DeathRecordGame.Silksong || (active is not null && (active.Game != Game || active.Installation != installation)))
            throw new IOException("Tracking heartbeat ownership mismatch.");
        var format = System.Globalization.CultureInfo.InvariantCulture;
        AtomicWrite(Path.Combine(root, "tracking.status"), string.Join("\n", "SOULSTRACKER-SS-STATUS-2", installation.ToString("D"),
            processId.ToString(format), startedTicks.ToString(format), DateTime.UtcNow.Ticks.ToString(format),
            active is null ? "unavailable" : (closed ? "saved:" : "") + active.Run.ToString("D"),
            active?.Revision.ToString(format) ?? "0") + "\n");
    }

    internal (Guid Run, string Fingerprint)? ReadSilksongEnrollment(int slot)
    {
        string path = SilksongEnrollmentPath(slot);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 128) throw new IOException("Invalid pending Silksong enrollment.");
        string[] fields = File.ReadAllText(path, Encoding.UTF8).Split('\n');
        if (fields.Length == 1 && fields[0].Length == 0) return null;
        if (fields.Length != 3 || fields[2].Length != 0 || !Guid.TryParseExact(fields[0], "D", out Guid run) ||
            run == Guid.Empty || !IsFingerprint(fields[1])) throw new IOException("Invalid pending Silksong enrollment.");
        return (run, fields[1]);
    }

    internal void WriteSilksongEnrollment(int slot, Guid run, string fingerprint)
    {
        if (run == Guid.Empty || !IsFingerprint(fingerprint)) throw new IOException("Invalid Silksong save fingerprint.");
        AtomicWrite(SilksongEnrollmentPath(slot), run.ToString("D") + "\n" + fingerprint + "\n");
    }

    internal void ClearSilksongEnrollment(int slot) => AtomicWrite(SilksongEnrollmentPath(slot), "");

    private string SilksongEnrollmentPath(int slot)
    {
        if (Game != DeathRecordGame.Silksong || slot is < 1 or > 4) throw new IOException("Invalid Silksong enrollment slot.");
        string path = Path.Combine(root, "slot-" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".enrollment");
        SafePath(path);
        return path;
    }

    private static bool IsFingerprint(string text)
    {
        if (text.Length != 64) return false;
        foreach (char digit in text)
            if (digit is not (>= '0' and <= '9' or >= 'A' and <= 'F')) return false;
        return true;
    }

    private void RequireGame(DeathRecord record)
    {
        if (record.Game != Game) throw new IOException("Tracking game mismatch.");
    }

    private void AtomicWrite(string path, string text)
    {
        SafePath(path);
        Directory.CreateDirectory(root);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(text);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void SafePath(string path)
    {
        string? cursor = path;
        while (cursor != null)
        {
            if ((File.Exists(cursor) || Directory.Exists(cursor)) && (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked record locations are unsupported.");
            cursor = Path.GetDirectoryName(cursor);
        }
    }
}
