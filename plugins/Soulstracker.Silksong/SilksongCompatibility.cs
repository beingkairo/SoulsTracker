using System;
using System.IO;
using System.Security.Cryptography;

namespace Soulstracker.Silksong;

internal enum SilksongDeathSignature { Legacy, Typed }

internal sealed class SilksongCompatibility(string version, string exeSha256, string managedSha256, string mvid, SilksongDeathSignature deathSignature)
{
    internal const string ProcessName = "Hollow Knight Silksong";
    internal const string Executable = ProcessName + ".exe";
    private const string DataDirectory = ProcessName + "_Data";
    private const string SteamApiSha256 = "1ADD7F151FA644870A735AE86E68D1F019F296130D8E7C0A7ED3ECC7482DCCBC";

    // The Steam build ID is distribution metadata. A different build ID may contain the same qualified files.
    private static readonly SilksongCompatibility[] Profiles =
    [
        new("1.0.30000", "5957B04989DE6E242938F5EE0FC745A5B1AF42DA8CCA44B0E6F8DAF30D836496",
            "70713BB2B1F1B0C4C6B7007FA6A8446CF79818CB5E308C48C094C4D1DE7114BB",
            "d16b7df8-836a-4f56-9471-1c32983a4eee", SilksongDeathSignature.Legacy),
        new("1.1.33404", "8CCDA7D9009D457F8F62FBE77A7853B82D8F2EA499C0AE84218EBF8ECAA69F8D",
            "FA5ED2CDBA017D457C745A4181EAF6573165EAF6A2B1D4BA2C80F6F9318A13D4",
            "0f04ab70-e438-45ea-a360-a5dc129ea0d7", SilksongDeathSignature.Typed),
    ];

    internal string Version { get; } = version;
    internal Guid ModuleId { get; } = new(mvid);
    internal SilksongDeathSignature DeathSignature { get; } = deathSignature;
    private string ExeSha256 { get; } = exeSha256;
    private string ManagedSha256 { get; } = managedSha256;

    internal static string ManagedPath(string directory) => Path.Combine(directory, DataDirectory, "Managed", "Assembly-CSharp.dll");

    internal static SilksongCompatibility? Inspect(string executable, string version)
    {
        if (!string.Equals(Path.GetFileName(executable), Executable, StringComparison.OrdinalIgnoreCase) ||
            !Array.Exists(Profiles, profile => profile.Version == version)) return null;
        string directory = Path.GetDirectoryName(executable)!;
        return Match(version, Hash(executable), Hash(ManagedPath(directory)),
            Hash(Path.Combine(directory, DataDirectory, "Plugins", "x86_64", "steam_api64.dll")));
    }

    internal static SilksongCompatibility? Match(string version, string? exeHash, string? managedHash, string? steamApiHash) =>
        steamApiHash == SteamApiSha256 ? Array.Find(Profiles, profile =>
            profile.Version == version && profile.ExeSha256 == exeHash && profile.ManagedSha256 == managedHash) : null;

    internal static void RequireUnlinked(string path)
    {
        for (string? cursor = path; cursor != null; cursor = Path.GetDirectoryName(cursor))
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(cursor); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked tracking paths are unsupported.");
        }
    }

    private static string? Hash(string path)
    {
        RequireUnlinked(path);
        if (new FileInfo(path) is not { Exists: true, Length: > 0 and <= 33554432 }) return null;
        using FileStream stream = File.OpenRead(path);
#if NETSTANDARD2_1
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
#else
        return Convert.ToHexString(SHA256.HashData(stream));
#endif
    }
}
