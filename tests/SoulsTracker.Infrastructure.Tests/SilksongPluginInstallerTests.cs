using System.IO;
using System.Security.Cryptography;
using System.Text;
using Soulstracker.DeathTracking;
using Soulstracker.Silksong;
using SoulsTracker.Infrastructure;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongPluginInstallerTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private static readonly string TrustedDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("first-party payload")));

    [Fact]
    public void MissingLoaderPlansManagedSetupInsteadOfManualInstallation()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        var installer = new SilksongPluginInstaller(payload, TrustedDigest,
            static p => new(p, "1.0.30000", true, false), static () => false, Path.Combine(root, "identities"));

        IOException error = Assert.Throws<IOException>(() => installer.Install(root));

        Assert.DoesNotContain("first", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(root, "BepInEx")));
    }

    [Fact]
    public void VanillaSetupRejectsUnverifiedArchiveBeforeTouchingGameOrIdentity()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string game = Path.Combine(root, "game");
        Directory.CreateDirectory(game);
        string identityRoot = Path.Combine(root, "identities");
        int downloads = 0;
        var installer = new SilksongPluginInstaller(payload, TrustedDigest,
            static p => new(p, "1.0.30000", true, false) { CanInstallLoader = true }, static () => false, identityRoot,
            () => { downloads++; return [0, 1, 2]; });

        IOException error = Assert.Throws<IOException>(() => installer.Install(game));

        Assert.Contains("did not match", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, downloads);
        Assert.Empty(Directory.EnumerateFileSystemEntries(game));
        Assert.False(Directory.Exists(identityRoot));
    }

    [Fact]
    public void InterruptedSetupDoesNotExposeStagedPluginAsInstalled()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string game = Path.Combine(root, "game");
        var installer = CreateInstaller(payload);
        Guid id = installer.Install(game);
        File.WriteAllText(Path.Combine(game, "winhttp.dll"), "already moved proxy fixture");
        Directory.CreateDirectory(Path.Combine(game, ".soulstracker-loader-setup"));

        Assert.Null(SilksongPluginInstaller.ReadInstalledIdentity(game, Path.Combine(root, "identities")));
        Assert.Throws<IOException>(() => Soulstracker.Silksong.InstallationIdentityPath.RequireCompletedSetup(game));

        Directory.Delete(Path.Combine(game, ".soulstracker-loader-setup"));
        Soulstracker.Silksong.InstallationIdentityPath.RequireCompletedSetup(game);
        Assert.Equal(id, SilksongPluginInstaller.ReadInstalledIdentity(game, Path.Combine(root, "identities")));
    }

    [Fact]
    public void RemovalRefusesUnexpectedFilesAndLeavesOtherModsIntact()
    {
        string game = Path.Combine(root, "game");
        string mods = Path.Combine(game, "BepInEx", "plugins");
        Directory.CreateDirectory(mods);
        string payload = Path.Combine(root, "payload.dll");
        string otherMod = Path.Combine(mods, "other.dll");
        File.WriteAllText(payload, "first-party payload");
        File.WriteAllText(otherMod, "other mod");
        var installer = CreateInstaller(payload);
        Guid id = installer.Install(game);
        string installed = Path.Combine(mods, "SoulsTracker.Silksong");
        Assert.Equal(id.ToString("D"), File.ReadAllText(Path.Combine(installed, "installation.id")));
        string unknown = Path.Combine(installed, "another-mod.dll");
        File.WriteAllText(unknown, "user data");

        Assert.Throws<IOException>(() => installer.Remove(game, id));
        Assert.Equal("user data", File.ReadAllText(unknown));
        File.Delete(unknown);
        installer.Remove(game, id);
        Assert.False(Directory.Exists(installed));
        Assert.Equal("other mod", File.ReadAllText(otherMod));
    }

    [Fact]
    public void InstallationRefusesIfGameIsRunning()
    {
        var installer = CreateInstaller("unused", running: true);
        Assert.Throws<IOException>(() => { installer.Install(root); });
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void InstallationRejectsSubstitutedPayloadWithoutWritingGameFiles()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "substituted payload");
        string game = Path.Combine(root, "game");
        var installer = CreateInstaller(payload);
        Assert.Throws<IOException>(() => { installer.Install(game); });
        Assert.False(Directory.Exists(game));
    }

    [Fact]
    public void ReinstallRetainsOriginalDirectoryRegistration()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string first = Path.Combine(root, "game");
        string second = Path.Combine(root, "other-game");
        var installer = CreateInstaller(payload);
        Guid original = installer.Install(first);
        installer.Remove(first, original);
        var restarted = CreateInstaller(payload);
        Guid reinstalled = restarted.Install(first + Path.DirectorySeparatorChar);
        Assert.Equal(original, reinstalled);
        Assert.NotEqual(original, restarted.Install(second));
    }

    [Fact]
    public void OwnedReinstallAcrossBuildsRetainsInstallationAndRunHistory()
    {
        string game = Path.Combine(root, "game");
        string identities = Path.Combine(root, "identities");
        string payload = Path.Combine(root, "payload.dll");
        Directory.CreateDirectory(root);
        File.WriteAllText(payload, "first-party payload");
        string version = "1.0.30000";
        var installer = new SilksongPluginInstaller(payload, TrustedDigest, path => new(path, version, true, true), static () => false, identities);
        Guid id = installer.Install(game);
        string records = Path.Combine(root, "records", id.ToString("D"));
        var store = new RecordStore(records, DeathRecordGame.Silksong);
        var tracking = new SilksongRunTracking(store, id);
        Guid run = Guid.NewGuid();
        tracking.Open(run, 1, true);
        tracking.AcceptedDeath();
        tracking.Close();
        Assert.Equal(1, store.Load(run)?.Total);
        string history = Path.Combine(records, run.ToString("D") + ".record");
        byte[] before = File.ReadAllBytes(history);

        foreach (string nextVersion in new[] { "1.1.33404", "1.0.30000" })
        {
            installer.Remove(game, id);
            version = nextVersion;
            Assert.Null(SilksongPluginInstaller.ReadInstalledIdentity(game, identities));
            Assert.Equal(before, File.ReadAllBytes(history));
            Assert.Equal(id, installer.Install(game));
            Assert.Equal(id, SilksongPluginInstaller.ReadInstalledIdentity(game, identities));
            Assert.Equal(before, File.ReadAllBytes(history));
            var restarted = new SilksongRunTracking(store, id);
            restarted.Open(run, 1, false);
            Assert.Equal(1, restarted.PublishedRecord?.Total);
            restarted.Close();
        }
        installer.Remove(game, id);
        Assert.Equal(before, File.ReadAllBytes(history));
    }

    [Fact]
    public void NewBuildDoesNotPermitAnIncompatibleLoaderOrOverwriteDriftedPayload()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        string game = Path.Combine(root, "game");
        string identities = Path.Combine(root, "identities");
        bool loaderApproved = false;
        File.WriteAllText(payload, "first-party payload");
        var installer = new SilksongPluginInstaller(payload, TrustedDigest, path => new(path, "1.1.33404", true, loaderApproved), static () => false, identities);
        Assert.Throws<IOException>(() => installer.Install(game));
        Assert.False(Directory.Exists(identities));

        loaderApproved = true;
        Guid id = installer.Install(game);
        string managedPayload = Path.Combine(SilksongPluginInstaller.PluginPath(game), SilksongPluginInstaller.PayloadName);
        File.WriteAllText(managedPayload, "foreign or changed payload");
        Assert.Null(SilksongPluginInstaller.ReadInstalledIdentity(game, identities));
        Assert.Throws<IOException>(() => installer.Install(game));
        Assert.Throws<IOException>(() => installer.Remove(game, id));
        Assert.Equal("foreign or changed payload", File.ReadAllText(managedPayload));
    }

    private SilksongPluginInstaller CreateInstaller(string payload, bool running = false) =>
        new(payload, TrustedDigest, static p => new(p, "1.0.30000", true, true), () => running, Path.Combine(root, "identities"));

    [Fact]
    public void RemovingCopiedPluginPreservesTheUnregisteredDirectory()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string original = Path.Combine(root, "original");
        string copy = Path.Combine(root, "copy");
        var installer = CreateInstaller(payload);
        Guid id = installer.Install(original);
        string copiedPlugin = SilksongPluginInstaller.PluginPath(copy);
        Directory.CreateDirectory(copiedPlugin);
        foreach (string file in Directory.GetFiles(SilksongPluginInstaller.PluginPath(original)))
            File.Copy(file, Path.Combine(copiedPlugin, Path.GetFileName(file)));

        string identities = Path.Combine(root, "identities");
        Assert.Equal(id, SilksongPluginInstaller.ReadInstalledIdentity(original, identities));
        Assert.Null(SilksongPluginInstaller.ReadInstalledIdentity(copy, identities));

        Assert.Throws<IOException>(() => installer.Remove(copy, id));
        Assert.Equal("first-party payload", File.ReadAllText(Path.Combine(copiedPlugin, SilksongPluginInstaller.PayloadName)));
        Assert.Equal(id, SilksongPluginInstaller.ReadInstalledIdentity(original, identities));
    }

    [Fact]
    public void RemovalRechecksDirectoryRegistrationBeforeMovingThePlugin()
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string game = Path.Combine(root, "game");
        Guid id = CreateInstaller(payload).Install(game);
        string identities = Path.Combine(root, "identities");
        int checks = 0;
        var installer = new SilksongPluginInstaller(payload, TrustedDigest, static _ => null, () =>
        {
            if (++checks == 2) File.Delete(InstallationIdentityPath.ForDirectory(identities, game));
            return false;
        }, identities);

        Assert.Throws<IOException>(() => installer.Remove(game, id));
        Assert.Equal("first-party payload", File.ReadAllText(Path.Combine(SilksongPluginInstaller.PluginPath(game), SilksongPluginInstaller.PayloadName)));
    }

    [Theory]
    [InlineData("version.dll")]
    [InlineData("dinput8.dll")]
    [InlineData("MelonLoader")]
    public void ExistingSupportedLoaderDoesNotPermitInstallationAlongsideAlternateLoader(string alternate)
    {
        string game = Path.Combine(root, "game");
        Directory.CreateDirectory(game);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string foreign = Path.Combine(game, alternate);
        if (alternate == "MelonLoader") Directory.CreateDirectory(foreign);
        else File.WriteAllText(foreign, "foreign loader");

        Assert.Throws<IOException>(() => CreateInstaller(payload).Install(game));
        Assert.Equal(foreign, Assert.Single(Directory.GetFileSystemEntries(game)));
        Assert.False(Directory.Exists(Path.Combine(root, "identities")));
    }

    [ReleasedSetupTheory]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(5, null)]
    [InlineData(0, "proxy")]
    [InlineData(1, "proxy")]
    [InlineData(0, "late config")]
    [InlineData(1, "registration")]
    [InlineData(1, "unrecognized payload")]
    public void ReleasedPendingSetupResumesOnlyWithoutConflicts(int moves, string? conflict)
    {
        string oldPayload = Environment.GetEnvironmentVariable("SOULSTRACKER_TEST_SILKSONG_V230_PAYLOAD")!;
        string archive = Environment.GetEnvironmentVariable("SOULSTRACKER_TEST_SILKSONG_LOADER_ZIP")!;
        const string oldDigest = "FCA389E78E062FFD3B5FB702E70DC3A4A9BEB2A553D83609E47D6F7BB8F205E7";
        string game = Path.Combine(root, "game");
        Directory.CreateDirectory(game);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string identities = Path.Combine(root, "identities");
        string pending = Path.Combine(game, ".soulstracker-loader-setup");
        var released = new SilksongPluginInstaller(oldPayload, oldDigest,
            static p => new(p, "1.0.30000", true, true), static () => false, identities);
        Guid id = released.Install(game);
        Directory.CreateDirectory(pending);
        Directory.Move(Path.Combine(game, "BepInEx"), Path.Combine(pending, "BepInEx"));
        foreach (var (name, bytes) in SilksongLoaderPackage.Read(File.ReadAllBytes(archive)))
        {
            string path = Path.Combine(pending, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        string[] moveOrder = ["BepInEx", "doorstop_config.ini", ".doorstop_version", "steam_appid.txt", "winhttp.dll"];
        foreach (string name in moveOrder.Take(moves))
        {
            string source = Path.Combine(pending, name);
            string target = Path.Combine(game, name);
            if (name == "BepInEx") Directory.Move(source, target);
            else File.Move(source, target);
        }
        string foreign = Path.Combine(game, conflict == "late config" ? "doorstop_config.ini" : "winhttp.dll");
        int closedChecks = 0;
        var candidate = new SilksongPluginInstaller(payload, TrustedDigest, static p => new(p, "1.1.33404", true, true), () =>
        {
            if (++closedChecks == 3 && conflict == "late config") File.WriteAllText(foreign, "foreign loader file");
            return false;
        }, identities);
        if (conflict is not null)
        {
            if (conflict == "proxy") File.WriteAllText(foreign, "foreign loader file");
            if (conflict == "registration") File.Delete(InstallationIdentityPath.ForDirectory(identities, game));
            if (conflict == "unrecognized payload")
            {
                string plugin = SilksongPluginInstaller.PluginPath(game);
                byte[] contents = Encoding.UTF8.GetBytes("unknown payload with a matching receipt");
                File.WriteAllBytes(Path.Combine(plugin, SilksongPluginInstaller.PayloadName), contents);
                File.WriteAllText(Path.Combine(plugin, "payload.sha256"), Convert.ToHexString(SHA256.HashData(contents)));
            }
            Assert.Throws<IOException>(() => candidate.Install(game));
            if (conflict is "proxy" or "late config") Assert.Equal("foreign loader file", File.ReadAllText(foreign));
            else Assert.False(File.Exists(foreign));
            Assert.True(Directory.Exists(pending));
            Assert.Equal(moves != 0, Directory.Exists(Path.Combine(game, "BepInEx")));
            return;
        }

        Assert.Equal(id, candidate.Install(game));
        Assert.False(Directory.Exists(pending));
        Assert.Equal(File.ReadAllBytes(oldPayload), File.ReadAllBytes(Path.Combine(SilksongPluginInstaller.PluginPath(game), SilksongPluginInstaller.PayloadName)));
        Assert.Equal(id, SilksongPluginInstaller.ReadInstalledIdentity(game, identities, out bool predecessor));
        Assert.True(predecessor);
        IOException duplicate = Assert.Throws<IOException>(() => candidate.Install(game));
        Assert.Contains("Uninstall Death Tracking", duplicate.Message, StringComparison.Ordinal);
        candidate.Remove(game, id);
        Assert.Equal(id, candidate.Install(game));
        Assert.Equal(id, SilksongPluginInstaller.ReadInstalledIdentity(game, identities, out predecessor));
        Assert.False(predecessor);
        Assert.Equal("first-party payload", File.ReadAllText(Path.Combine(SilksongPluginInstaller.PluginPath(game), SilksongPluginInstaller.PayloadName)));
    }

    public sealed class ReleasedSetupTheoryAttribute : TheoryAttribute
    {
        public ReleasedSetupTheoryAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SOULSTRACKER_TEST_SILKSONG_V230_PAYLOAD")) ||
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SOULSTRACKER_TEST_SILKSONG_LOADER_ZIP")))
                Skip = "Requires the released v2.3.0 Silksong DLL and pinned BepInExPack archive (see docs/DEVELOPMENT.md).";
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
