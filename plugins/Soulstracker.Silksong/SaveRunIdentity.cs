using System;
using System.Buffers.Binary;
using System.IO;

namespace Soulstracker.Silksong;

/// <summary>Encodes a run ID inside four namespaced persistent scene integers.</summary>
internal static class SaveRunIdentity
{
    internal const string Scene = "__soulstracker_run_identity_v1__";
    private static readonly string[] Keys = ["run-0", "run-1", "run-2", "run-3"];

    internal static Guid Attach(Func<string, int?> read, Action<string, int> write)
    {
        if (Read(read) is { } existing) return existing;
        Guid created = Guid.NewGuid();
        Write(created, write);
        return created;
    }

    internal static Guid? Read(Func<string, int?> read)
    {
        Span<byte> bytes = stackalloc byte[16];
        int present = 0;
        for (int i = 0; i < Keys.Length; i++)
        {
            if (read(Keys[i]) is not { } value) continue;
            BinaryPrimitives.WriteInt32LittleEndian(bytes[(i * 4)..], value);
            present++;
        }
        if (present == Keys.Length)
        {
            Guid existing = new(bytes);
            if (existing != Guid.Empty) return existing;
        }
        if (present != 0) throw new InvalidDataException("Incomplete Silksong save-run identity.");
        return null;
    }

    internal static void Write(Guid run, Action<string, int> write)
    {
        Span<byte> bytes = stackalloc byte[16];
        run.TryWriteBytes(bytes);
        for (int i = 0; i < Keys.Length; i++) write(Keys[i], BinaryPrimitives.ReadInt32LittleEndian(bytes[(i * 4)..]));
    }
}
