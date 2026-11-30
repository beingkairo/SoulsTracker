using System.IO;
using System.Security.Cryptography;
using System.Text;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReinstallOnlyRetainsIdentityWithOriginalDirectoryRegistration(bool missingRegistration)
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string first = Path.Combine(root, "game");
        string second = Path.Combine(root, "other-game");
        var installer = CreateInstaller(payload);
        Guid original = installer.Install(first);
        if (missingRegistration) Directory.Delete(Path.Combine(root, "identities"), recursive: true);
        installer.Remove(first, original);
        var restarted = CreateInstaller(payload);
        Guid reinstalled = restarted.Install(first + Path.DirectorySeparatorChar);
        if (missingRegistration) Assert.NotEqual(original, reinstalled);
        else Assert.Equal(original, reinstalled);
        Assert.NotEqual(original, restarted.Install(second));
    }

    private SilksongPluginInstaller CreateInstaller(string payload, bool running = false) =>
        new(payload, TrustedDigest, static p => new(p, "1.0.30000", true, true), () => running, Path.Combine(root, "identities"));

    [Fact]
    public void RemovingCopiedPluginDoesNotRegisterItsOriginalIdentity()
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

        installer.Remove(copy, id);
        Assert.NotEqual(id, installer.Install(copy));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
