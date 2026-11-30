using System;
using System.IO;
using Soulstracker.DeathTracking;

namespace Soulstracker.Silksong;

/// <summary>Connects an independently identified Silksong save to its local record.</summary>
internal sealed class SilksongRunTracking(RecordStore store, Guid installation)
{
    private readonly DeathSession session = new(store, installation);
    private DeathRecord? lastClosedRecord;

    internal bool Available => session.Available;
    internal DeathRecord? PublishedRecord => session.PublishedRecord;
    internal bool HasHistory(int slot) => store.HasSlot(slot);

    internal void Open(Guid run, int slot, bool enroll) => Open(slot, () => (run, enroll));

    internal void Open(int slot, Func<(Guid Run, bool Enroll)> identify)
    {
        BeginSelection();
        session.Close();
        store.InvalidateSilksongActiveRecord();
        (Guid run, bool enroll) = identify();
        session.Open(run, slot, enroll);
    }

    internal void AcceptedDeath() => session.AcceptedDeath();

    internal (Guid Run, bool Enroll) Resolve(Guid? marker, int slot, bool newGame, string? fingerprint)
    {
        var pending = store.ReadSilksongEnrollment(slot);
        if (newGame)
        {
            if (pending.HasValue) store.ClearSilksongEnrollment(slot);
            return (Guid.NewGuid(), true);
        }
        if (marker is { } existing) return (existing, false);

        // Once a run has a record, the exact pre-enrollment save could be an older restore.
        if (HasHistory(slot)) throw new IOException("This save is missing its tracking identity. Previous records were preserved.");
        if (pending is { } enrollment)
        {
            if (enrollment.Fingerprint == fingerprint) return (enrollment.Run, true);
            throw new IOException("This save differs from the pending Silksong enrollment. Previous records were preserved.");
        }
        Guid run = Guid.NewGuid();
        // The normal save menu can supply typed data without exposing the original JSON.
        // A slot with no binding or pending enrollment can safely start a new run.
        if (fingerprint is not null) store.WriteSilksongEnrollment(slot, run, fingerprint);
        return (run, true);
    }

    internal void ConfirmEnrollment(int slot, Guid run)
    {
        if (store.ReadSilksongEnrollment(slot)?.Run == run) store.ClearSilksongEnrollment(slot);
    }

    internal void Flush() => session.Flush();

    internal void BeginSelection() => lastClosedRecord = null;

    internal void Close(bool retainForShutdown = false)
    {
        try
        {
            if (retainForShutdown)
            {
                lastClosedRecord = null;
                session.Flush();
                lastClosedRecord = session.PublishedRecord;
            }
        }
        finally { session.Close(); }
    }

    internal void PublishShutdown(int pid, long started) =>
        store.WriteSilksongStatus(installation, pid, started, lastClosedRecord, closed: true);
}
