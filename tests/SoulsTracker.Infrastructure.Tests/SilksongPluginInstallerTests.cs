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
    public void ReinstallRetainsInstallationIdentityAndSeparatesOtherDirectories(bool legacyReceipt)
    {
        Directory.CreateDirectory(root);
        string payload = Path.Combine(root, "payload.dll");
        File.WriteAllText(payload, "first-party payload");
        string first = Path.Combine(root, "game");
        string second = Path.Combine(root, "other-game");
        var installer = CreateInstaller(payload);
        Guid original = installer.Install(first);
        if (legacyReceipt) Directory.Delete(Path.Combine(root, "identities"), recursive: true);
        installer.Remove(first, original);
        var restarted = CreateInstaller(payload);
        Assert.Equal(original, restarted.Install(first + Path.DirectorySeparatorChar));
        Assert.NotEqual(original, restarted.Install(second));
    }

    private SilksongPluginInstaller CreateInstaller(string payload, bool running = false) =>
        new(payload, TrustedDigest, static p => new(p, "1.0.30000", true, true), () => running, Path.Combine(root, "identities"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
