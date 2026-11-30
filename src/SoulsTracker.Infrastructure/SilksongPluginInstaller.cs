using System.Security.Cryptography;
using System.Text;

namespace SoulsTracker.Infrastructure;

/// <summary>Installs only the first-party plugin into an existing, supported loader.</summary>
public sealed class SilksongPluginInstaller
{
    internal const string PluginDirectory = "SoulsTracker.Silksong";
    internal const string PayloadName = "Soulstracker.Silksong.dll";
    internal const string IdentityName = "installation.id";
    private const string PayloadHashName = "payload.sha256";
    private readonly string payload;
    private readonly string trustedDigest;
    private readonly string identities;
    private readonly Func<string, SilksongInstallation?> inspect;
    private readonly Func<bool> running;

    /// <param name="payload">Path to the first-party plugin DLL.</param>
    /// <param name="trustedDigest">SHA-256 from the trusted build or package manifest, not computed from the install input.</param>
    public SilksongPluginInstaller(string payload, string trustedDigest) : this(payload, trustedDigest, SilksongInstallDiscovery.Inspect, SilksongInstallDiscovery.Running,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SoulsTracker", "SilksongInstallations"))
    { }

    internal SilksongPluginInstaller(string payload, string trustedDigest, Func<string, SilksongInstallation?> inspect, Func<bool> running, string identities)
    {
        this.payload = Path.GetFullPath(payload);
        if (trustedDigest is not { Length: 64 } || !trustedDigest.All(Uri.IsHexDigit))
            throw new ArgumentException("A trusted SHA-256 digest is required.", nameof(trustedDigest));
        this.trustedDigest = trustedDigest.ToUpperInvariant();
        this.inspect = inspect;
        this.running = running;
        this.identities = Path.GetFullPath(identities);
    }

    public Guid Install(string directory)
    {
        RequireClosed();
        if (inspect(directory) is not { Supported: true, HasSupportedLoader: true } game)
            throw new IOException("Install the supported BepInEx loader in Silksong 1.0.30000 first.");
        string final = PluginPath(game.Directory);
        if (Directory.Exists(final) || File.Exists(final)) throw new IOException("A Silksong tracking installation already exists.");
        HollowKnightInstallDiscovery.EnsureSafePath(payload);
        if (HashPayload(payload) != trustedDigest) throw new IOException("The Silksong plugin does not match the bundled payload digest.");
        Guid id = ResolveIdentity(game.Directory);
        string stage = StagePath(game.Directory);
        Directory.CreateDirectory(stage);
        try
        {
            File.Copy(payload, Path.Combine(stage, PayloadName));
            File.WriteAllText(Path.Combine(stage, IdentityName), id.ToString("D"));
            File.WriteAllText(Path.Combine(stage, PayloadHashName), trustedDigest);
            CheckOwned(stage, id);
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            RequireClosed();
            Directory.Move(stage, final);
            CheckOwned(final, id);
            return id;
        }
        finally
        {
            if (Directory.Exists(stage)) DeleteKnownFiles(stage);
        }
    }

    public void Remove(string directory, Guid installation)
    {
        RequireClosed();
        string final = PluginPath(directory);
        CheckOwned(final, installation);
        if (ResolveIdentity(directory, installation) != installation)
            throw new IOException("The installed plugin does not match this folder's saved installation identity.");
        string stage = StagePath(directory);
        RequireClosed();
        Directory.Move(final, stage);
        try { CheckOwned(stage, installation); }
        catch (IOException)
        {
            Directory.Move(stage, final);
            throw;
        }
        DeleteKnownFiles(stage);
        if (Directory.Exists(final)) throw new IOException("The tracking directory reappeared during removal.");
    }

    internal static string PluginPath(string directory)
    {
        string path = Path.Combine(Path.GetFullPath(directory), "BepInEx", "plugins", PluginDirectory);
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        return path;
    }

    public static Guid? ReadInstalledIdentity(string directory)
    {
        try
        {
            string path = PluginPath(directory);
            Guid id = ReadIdentity(Path.Combine(path, IdentityName));
            CheckOwned(path, id);
            return id;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }

    private Guid ResolveIdentity(string directory, Guid? verifiedExisting = null)
    {
        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant();
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        string path = Path.Combine(identities, key + ".id");
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        if (File.Exists(path)) return ReadIdentity(path);
        Directory.CreateDirectory(identities);
        Guid created = verifiedExisting ?? Guid.NewGuid();
        string staging = Path.Combine(identities, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(Encoding.ASCII.GetBytes(created.ToString("D")));
                file.Flush(flushToDisk: true);
            }
            try { File.Move(staging, path); }
            catch (IOException) when (File.Exists(path)) { }
            return ReadIdentity(path);
        }
        finally { File.Delete(staging); }
    }

    private static Guid ReadIdentity(string path) => Guid.TryParseExact(ReadSmall(path, 36), "D", out Guid id) && id != Guid.Empty
        ? id : throw new IOException("The saved Silksong installation identity is invalid.");

    private static string StagePath(string directory)
    {
        string path = Path.Combine(Path.GetFullPath(directory), "BepInEx", ".soulstracker-" + Guid.NewGuid().ToString("N"));
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        return path;
    }

    private static void CheckOwned(string directory, Guid installation)
    {
        if (installation == Guid.Empty) throw new IOException("The tracking installation has no ownership ID.");
        var entries = Directory.EnumerateFileSystemEntries(directory).Take(4).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        if (!entries.SetEquals([IdentityName, PayloadName, PayloadHashName]))
            throw new IOException("The tracking folder contains missing or unexpected entries; it was preserved.");
        string identity = ReadSmall(Path.Combine(directory, IdentityName), 36);
        string hash = ReadSmall(Path.Combine(directory, PayloadHashName), 64);
        if (identity != installation.ToString("D") || hash != HashPayload(Path.Combine(directory, PayloadName)))
            throw new IOException("The tracking installation no longer matches its ownership receipt.");
    }

    private static string ReadSmall(string path, int length)
    {
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        if (new FileInfo(path).Length != length) throw new IOException("Invalid tracking receipt.");
        return File.ReadAllText(path);
    }

    private static string HashPayload(string path)
    {
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        if (new FileInfo(path) is not { Exists: true, Length: > 0 and <= 8388608 }) throw new IOException("Silksong tracking payload unavailable.");
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void DeleteKnownFiles(string directory)
    {
        foreach (string file in new[] { PayloadName, IdentityName, PayloadHashName })
        {
            string path = Path.Combine(directory, file);
            HollowKnightInstallDiscovery.EnsureSafePath(path);
            File.Delete(path);
        }
        Directory.Delete(directory);
    }

    private void RequireClosed()
    {
        if (running()) throw new IOException("Close Silksong before changing tracking setup.");
    }
}
