using System.Security.Cryptography;
using System.Text;
using Soulstracker.Silksong;

namespace SoulsTracker.Infrastructure;

/// <summary>Installs tracking and provisions the loader when the supported game has none.</summary>
public sealed class SilksongPluginInstaller
{
    internal const string PluginDirectory = "SoulsTracker.Silksong";
    internal const string PayloadName = "Soulstracker.Silksong.dll";
    internal const string IdentityName = "installation.id";
    internal const string PendingLoaderDirectory = InstallationIdentityPath.PendingLoaderDirectory;
    private const string PayloadHashName = "payload.sha256";
    private const string ReleasedV230Digest = "FCA389E78E062FFD3B5FB702E70DC3A4A9BEB2A553D83609E47D6F7BB8F205E7";
    public const string PredecessorUpgradeMessage = "Update Silksong tracking: close the game, choose Uninstall Death Tracking, then Install Death Tracking in the same folder. Saved totals will be kept.";
    private static readonly string[] LoaderMoveOrder = ["BepInEx", "doorstop_config.ini", ".doorstop_version", "steam_appid.txt", "winhttp.dll"];
    private readonly string payload;
    private readonly string trustedDigest;
    private readonly string identities;
    private readonly Func<string, SilksongInstallation?> inspect;
    private readonly Func<bool> running;
    private readonly Func<byte[]> downloadLoader;

    /// <param name="payload">Path to the first-party plugin DLL.</param>
    /// <param name="trustedDigest">SHA-256 from the trusted build or package manifest, not computed from the install input.</param>
    public SilksongPluginInstaller(string payload, string trustedDigest) : this(payload, trustedDigest, SilksongInstallDiscovery.Inspect, SilksongInstallDiscovery.Running,
        InstallationIdentityPath.DefaultRoot)
    { }

    internal SilksongPluginInstaller(string payload, string trustedDigest, Func<string, SilksongInstallation?> inspect, Func<bool> running, string identities, Func<byte[]>? downloadLoader = null)
    {
        this.payload = Path.GetFullPath(payload);
        if (trustedDigest is not { Length: 64 } || !trustedDigest.All(Uri.IsHexDigit))
            throw new ArgumentException("A trusted SHA-256 digest is required.", nameof(trustedDigest));
        this.trustedDigest = trustedDigest.ToUpperInvariant();
        this.inspect = inspect;
        this.running = running;
        this.identities = Path.GetFullPath(identities);
        this.downloadLoader = downloadLoader ?? (() => SilksongLoaderPackage.DownloadAsync().GetAwaiter().GetResult());
    }

    public Guid Install(string directory)
    {
        RequireClosed();
        if (inspect(directory) is not { Supported: true } game)
            throw new IOException("Choose a supported Windows Steam Silksong installation.");
        HollowKnightInstallDiscovery.EnsureSafePath(payload);
        if (HashPayload(payload) != trustedDigest) throw new IOException("The Silksong plugin does not match the bundled payload digest.");
        string pending = Path.Combine(game.Directory, PendingLoaderDirectory);
        HollowKnightInstallDiscovery.EnsureSafePath(pending);
        if (Directory.Exists(pending)) return CompleteLoaderSetup(game.Directory, pending, ReadDirectoryRegistration(game.Directory));
        if (File.Exists(pending)) throw new IOException("A file conflicts with Silksong setup. It was left unchanged.");
        string final = PluginPath(game.Directory);
        if (Directory.Exists(final) || File.Exists(final))
        {
            ReadInstalledIdentity(game.Directory, identities, out bool predecessor);
            throw new IOException(predecessor ? PredecessorUpgradeMessage : "A Silksong tracking installation already exists.");
        }
        RequireNoAlternateLoader(game.Directory);
        if (!game.HasSupportedLoader)
        {
            if (!game.CanInstallLoader)
                throw new IOException("Existing Silksong loader files are incompatible, incomplete, or disabled. They were left unchanged.");
            return InstallWithLoader(game.Directory);
        }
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
            RequireNoAlternateLoader(game.Directory);
            HollowKnightInstallDiscovery.EnsureSafePath(final);
            Directory.Move(stage, final);
            CheckOwned(final, id);
            return id;
        }
        finally
        {
            if (Directory.Exists(stage)) DeleteKnownFiles(stage);
        }
    }

    private Guid InstallWithLoader(string directory)
    {
        string cache = Path.Combine(identities, "loader-" + SilksongLoaderPackage.ArchiveHash + ".zip");
        var files = SilksongLoaderPackage.Load(cache, downloadLoader);
        RequireClosed();
        if (inspect(directory) is not { Supported: true, CanInstallLoader: true } || !SilksongInstallDiscovery.HasNoLoaderFiles(directory))
            throw new IOException("The game folder changed during setup. Refresh and try again.");
        Guid id = ResolveIdentity(directory);
        string stage = Path.Combine(directory, ".soulstracker-setup-" + Guid.NewGuid().ToString("N"));
        HollowKnightInstallDiscovery.EnsureSafePath(stage);
        Directory.CreateDirectory(stage);
        string pending = Path.Combine(directory, PendingLoaderDirectory);
        try
        {
            foreach ((string name, byte[] bytes) in files)
            {
                string path = Path.Combine(stage, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            string plugin = PluginPath(stage);
            Directory.CreateDirectory(plugin);
            File.Copy(payload, Path.Combine(plugin, PayloadName));
            File.WriteAllText(Path.Combine(plugin, IdentityName), id.ToString("D"));
            File.WriteAllText(Path.Combine(plugin, PayloadHashName), trustedDigest);
            CheckOwned(plugin, id);
            RequireClosed();
            if (!SilksongInstallDiscovery.HasNoLoaderFiles(directory)) throw new IOException("Loader files appeared during setup and were preserved.");
            Directory.Move(stage, pending);
            return CompleteLoaderSetup(directory, pending, id);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); }
    }

    private Guid CompleteLoaderSetup(string directory, string pending, Guid id)
    {
        using var mutex = new Mutex(false, "SoulsTracker.Silksong.LoaderSetup." + id.ToString("N"));
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new IOException("Silksong setup is already running. Wait for it to finish, then refresh.");
        try { return CompleteLoaderSetupCore(directory, pending, id); }
        finally { mutex.ReleaseMutex(); }
    }

    private Guid CompleteLoaderSetupCore(string directory, string pending, Guid id)
    {
        RequireDirectoryRegistration(directory, id);
        RequireNoAlternateLoader(directory);
        // A published pending directory contains a complete validated transaction before the first move.
        // Each atomic, non-overwriting move can be detected after a restart. The proxy goes last.
        var remaining = Directory.EnumerateFileSystemEntries(pending).Take(6).Select(Path.GetFileName).ToArray();
        if (remaining.Any(name => !LoaderMoveOrder.Contains(name, StringComparer.Ordinal)))
            throw new IOException("Interrupted Silksong setup contains unexpected files. No files were replaced.");
        string stagedTree = Path.Combine(pending, "BepInEx");
        string liveTree = Path.Combine(directory, "BepInEx");
        HollowKnightInstallDiscovery.EnsureSafePath(stagedTree);
        HollowKnightInstallDiscovery.EnsureSafePath(liveTree);
        bool moveTree = Directory.Exists(stagedTree);
        if (File.Exists(stagedTree) || (moveTree && (Directory.Exists(liveTree) || File.Exists(liveTree))))
            throw new IOException("Existing BepInEx files conflict with interrupted Silksong setup and were preserved.");
        string treeRoot = moveTree ? pending : directory;
        string pendingDigest = CheckOwned(PluginPath(treeRoot), id);
        // Finish the released transaction as written. Updating the plugin is a separate operation.
        if (pendingDigest != trustedDigest && pendingDigest != ReleasedV230Digest)
            throw new IOException("Interrupted Silksong setup contains a different tracking plugin.");
        foreach ((string name, string digest) in SilksongLoaderPackage.ComponentHashes)
        {
            string from = Path.Combine(pending, name);
            string to = Path.Combine(directory, name);
            if (name.StartsWith("BepInEx/", StringComparison.Ordinal))
            {
                if (!SilksongInstallDiscovery.MatchesHash(Path.Combine(treeRoot, name), digest))
                    throw new IOException("Interrupted Silksong setup contains changed loader files. No files were replaced.");
                continue;
            }
            HollowKnightInstallDiscovery.EnsureSafePath(from);
            HollowKnightInstallDiscovery.EnsureSafePath(to);
            bool staged = File.Exists(from);
            bool exists = File.Exists(to) || Directory.Exists(to);
            if (Directory.Exists(from) || !SilksongInstallDiscovery.MatchesHash(staged ? from : to, digest) ||
                (staged && exists && (name != "steam_appid.txt" || !SilksongInstallDiscovery.MatchesHash(to, digest))))
                throw new IOException("Interrupted Silksong setup conflicts with existing loader files. No files were replaced.");
        }
        if (moveTree) ValidateStagedLoaderTree(pending);
        var moved = new List<string>();
        foreach (string name in LoaderMoveOrder)
        {
            RequireClosed();
            if (name == "winhttp.dll")
            {
                RequireNoAlternateLoader(directory);
                RequireDirectoryRegistration(directory, id);
                if (CheckOwned(PluginPath(directory), id) != pendingDigest)
                    throw new IOException("Tracking payload changed during setup. Existing files were preserved.");
            }
            string from = Path.Combine(pending, name);
            string to = Path.Combine(directory, name);
            HollowKnightInstallDiscovery.EnsureSafePath(from);
            HollowKnightInstallDiscovery.EnsureSafePath(to);
            try
            {
                if (name == "BepInEx")
                {
                    if (!moveTree) continue;
                    RequireDirectoryRegistration(directory, id);
                    if (CheckOwned(PluginPath(pending), id) != pendingDigest)
                        throw new IOException("Tracking payload changed during setup. Existing files were preserved.");
                    Directory.Move(from, to);
                }
                else if (File.Exists(from))
                {
                    if (name == "steam_appid.txt" && SilksongInstallDiscovery.MatchesHash(to, SilksongLoaderPackage.SteamAppIdHash))
                    {
                        File.Delete(from);
                        continue;
                    }
                    File.Move(from, to);
                }
                else continue;
                moved.Add(name);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Roll back only moves made in this attempt, without touching conflicting files.
                // If rollback cannot safely finish, the same durable transaction remains resumable.
                try { RestoreStagedMoves(directory, pending, moved, id, pendingDigest); }
                catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException)
                {
                    throw new IOException("Silksong setup stopped. Existing files were preserved. Close the game, resolve folder access or conflicts, then retry Install Death Tracking.", new AggregateException(error, rollbackError));
                }
                throw new IOException("Silksong setup could not finish. Check game folder access and retry Install Death Tracking.", error);
            }
        }
        Directory.Delete(pending);
        return id;
    }

    private static void RequireNoAlternateLoader(string directory)
    {
        if (SilksongInstallDiscovery.HasAlternateLoader(directory))
            throw new IOException("An alternate loader was found. Its files were left unchanged. Silksong tracking setup cannot proceed alongside it.");
    }

    private void RestoreStagedMoves(string directory, string pending, List<string> moved, Guid id, string pendingDigest)
    {
        foreach (string name in moved.AsEnumerable().Reverse())
        {
            RequireClosed();
            string from = Path.Combine(directory, name);
            string to = Path.Combine(pending, name);
            HollowKnightInstallDiscovery.EnsureSafePath(from);
            HollowKnightInstallDiscovery.EnsureSafePath(to);
            if (name == "BepInEx")
            {
                ValidateStagedLoaderTree(directory);
                foreach ((string component, string digest) in SilksongLoaderPackage.ComponentHashes)
                    if (component.StartsWith("BepInEx/", StringComparison.Ordinal) && !SilksongInstallDiscovery.MatchesHash(Path.Combine(directory, component), digest))
                        throw new IOException("A loader file changed after setup started.");
                RequireDirectoryRegistration(directory, id);
                if (CheckOwned(PluginPath(directory), id) != pendingDigest) throw new IOException("Tracking payload changed after setup started.");
                Directory.Move(from, to);
            }
            else if (SilksongInstallDiscovery.MatchesHash(from, SilksongLoaderPackage.ComponentHashes[name])) File.Move(from, to);
            else throw new IOException("A loader file changed after setup started.");
        }
    }

    private static void ValidateStagedLoaderTree(string root)
    {
        var allowed = SilksongLoaderPackage.ComponentHashes.Keys.Where(name => name.StartsWith("BepInEx/", StringComparison.Ordinal))
            .Select(name => Path.GetFullPath(Path.Combine(root, name))).Concat(
                new[] { PayloadName, IdentityName, PayloadHashName }.Select(name => Path.Combine(PluginPath(root), name)));
        var files = allowed.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in files)
            for (string? parent = Path.GetDirectoryName(file); parent is not null && !string.Equals(parent, root, StringComparison.OrdinalIgnoreCase); parent = Path.GetDirectoryName(parent))
                directories.Add(parent);
        Check(Path.Combine(root, "BepInEx"));
        void Check(string path)
        {
            HollowKnightInstallDiscovery.EnsureSafePath(path);
            if (directories.Contains(path) && Directory.Exists(path))
            {
                foreach (string child in Directory.EnumerateFileSystemEntries(path)) Check(child);
            }
            else if (!files.Contains(path) || !File.Exists(path))
                throw new IOException("Interrupted Silksong setup contains unexpected loader files. No files were replaced.");
        }
    }

    public void Remove(string directory, Guid installation)
    {
        RequireClosed();
        directory = Path.GetFullPath(directory);
        InstallationIdentityPath.RequireCompletedSetup(directory);
        RequireDirectoryRegistration(directory, installation);
        string final = PluginPath(directory);
        string digest = CheckOwned(final, installation);

        string stage = StagePath(directory);
        RequireClosed();
        InstallationIdentityPath.RequireCompletedSetup(directory);
        RequireDirectoryRegistration(directory, installation);
        if (CheckOwned(final, installation) != digest) throw new IOException("The tracking payload changed during removal. It was preserved.");
        Directory.Move(final, stage);
        try
        {
            RequireDirectoryRegistration(directory, installation);
            if (CheckOwned(stage, installation) != digest) throw new IOException("The tracking payload changed during removal. It was preserved.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            HollowKnightInstallDiscovery.EnsureSafePath(stage);
            HollowKnightInstallDiscovery.EnsureSafePath(final);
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

    public static Guid? ReadInstalledIdentity(string directory) => ReadInstalledIdentity(directory, InstallationIdentityPath.DefaultRoot);

    public static Guid? ReadInstalledIdentity(string directory, out bool predecessor) =>
        ReadInstalledIdentity(directory, InstallationIdentityPath.DefaultRoot, out predecessor);

    internal static Guid? ReadInstalledIdentity(string directory, string identities) => ReadInstalledIdentity(directory, identities, out _);

    internal static Guid? ReadInstalledIdentity(string directory, string identities, out bool predecessor)
    {
        predecessor = false;
        try
        {
            InstallationIdentityPath.RequireCompletedSetup(Path.GetFullPath(directory));
            string path = PluginPath(directory);
            Guid id = ReadIdentity(Path.Combine(path, IdentityName));
            if (ReadIdentity(InstallationIdentityPath.ForDirectory(identities, directory)) != id) return null;
            predecessor = CheckOwned(path, id) == ReleasedV230Digest;
            return id;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }

    private void RequireDirectoryRegistration(string directory, Guid installation)
    {
        if (ReadDirectoryRegistration(directory) != installation)
            throw new IOException("This Silksong folder has no matching tracking registration. The plugin was left unchanged.");
    }

    private Guid ReadDirectoryRegistration(string directory)
    {
        string path = InstallationIdentityPath.ForDirectory(identities, directory);
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        if (!File.Exists(path)) throw new IOException("This Silksong folder has no tracking registration. The plugin was left unchanged.");
        return ReadIdentity(path);
    }

    private Guid ResolveIdentity(string directory)
    {
        string path = InstallationIdentityPath.ForDirectory(identities, directory);
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        if (File.Exists(path)) return ReadIdentity(path);
        Directory.CreateDirectory(identities);
        Guid created = Guid.NewGuid();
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

    private static string CheckOwned(string directory, Guid installation)
    {
        if (installation == Guid.Empty) throw new IOException("The tracking installation has no ownership ID.");
        HollowKnightInstallDiscovery.EnsureSafePath(directory);
        var entries = Directory.EnumerateFileSystemEntries(directory).Take(4).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        if (!entries.SetEquals([IdentityName, PayloadName, PayloadHashName]))
            throw new IOException("The tracking folder contains missing or unexpected entries; it was preserved.");
        string identity = ReadSmall(Path.Combine(directory, IdentityName), 36);
        string hash = ReadSmall(Path.Combine(directory, PayloadHashName), 64);
        if (identity != installation.ToString("D") || hash != HashPayload(Path.Combine(directory, PayloadName)))
            throw new IOException("The tracking installation no longer matches its ownership receipt.");
        return hash;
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
