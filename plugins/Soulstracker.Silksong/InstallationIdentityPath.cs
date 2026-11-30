using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Soulstracker.Silksong;

internal static class InstallationIdentityPath
{
    internal const string PendingLoaderDirectory = ".soulstracker-loader-setup";

    internal static void RequireCompletedSetup(string gameDirectory)
    {
        string pending = Path.Combine(gameDirectory, PendingLoaderDirectory);
        try { _ = File.GetAttributes(pending); }
        catch (FileNotFoundException) { return; }
        catch (DirectoryNotFoundException) { return; }
        throw new IOException("Silksong tracking setup is incomplete. Finish it in SoulsTracker, then restart Silksong.");
    }

    internal static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SoulsTracker", "SilksongInstallations");

    internal static string ForDirectory(string identities, string directory)
    {
        string normalized = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
#if NETSTANDARD2_1
        using var hash = SHA256.Create();
        string key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(normalized))).Replace("-", "");
#else
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
#endif
        return Path.Combine(identities, key + ".id");
    }
}
