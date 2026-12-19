using System.IO;
using Soulstracker.Silksong;
using SoulsTracker.Infrastructure;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongInstallationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private const string OldGame = "70713BB2B1F1B0C4C6B7007FA6A8446CF79818CB5E308C48C094C4D1DE7114BB";
    private const string OldExe = "5957B04989DE6E242938F5EE0FC745A5B1AF42DA8CCA44B0E6F8DAF30D836496";
    private const string NewGame = "FA5ED2CDBA017D457C745A4181EAF6573165EAF6A2B1D4BA2C80F6F9318A13D4";
    private const string NewExe = "8CCDA7D9009D457F8F62FBE77A7853B82D8F2EA499C0AE84218EBF8ECAA69F8D";
    private const string SteamApi = "1ADD7F151FA644870A735AE86E68D1F019F296130D8E7C0A7ED3ECC7482DCCBC";

    [Theory]
    [InlineData("1.0.30000", OldExe, OldGame, SteamApi, "Legacy")]
    [InlineData("1.1.33404", NewExe, NewGame, SteamApi, "Typed")]
    [InlineData("1.1.33404", OldExe, NewGame, SteamApi, null)]
    [InlineData("1.1.33404", NewExe, OldGame, SteamApi, null)]
    [InlineData("1.0.30000", NewExe, NewGame, SteamApi, null)]
    [InlineData("1.1.33404", NewExe, "changed", SteamApi, null)]
    [InlineData("1.1.33404", NewExe, NewGame, "changed", null)]
    [InlineData("1.1.99999", NewExe, NewGame, SteamApi, null)]
    public void VersionAndAllBinaryPinsMustBelongToOneProfile(string version, string exe, string game, string steam, string? expected) =>
        Assert.Equal(expected, SilksongCompatibility.Match(version, exe, game, steam)?.DeathSignature.ToString());

    [Theory]
    [InlineData("[General]\nenabled=true\ntarget_assembly=BepInEx\\core\\BepInEx.Preloader.dll", true)]
    [InlineData("[General]\nenabled=false\ntarget_assembly=BepInEx\\core\\BepInEx.Preloader.dll", false)]
    [InlineData("[General]\nenabled=true\ntarget_assembly=BepInEx\\core\\BepInEx.Preloader.dll\ntarget_assembly=other.dll", false)]
    [InlineData("[Other]\nenabled=true\ntarget_assembly=BepInEx\\core\\BepInEx.Preloader.dll", false)]
    public void ValidatesTheActualDoorstopStartupSettings(string text, bool expected) =>
        Assert.Equal(expected, SilksongInstallDiscovery.DoorstopEnabled(text));

    [Fact]
    public void DiscoveryRequiresSteamManifestAndRejectsAmbiguousLibraries()
    {
        string first = Path.Combine(root, "first");
        string second = Path.Combine(root, "second");
        string firstGame = CreateCandidate(first, manifest: true);
        CreateCandidate(second, manifest: false);
        Assert.Equal(firstGame, SilksongInstallDiscovery.DiscoverFromSteamRoots([first, second], Directory.Exists));

        CreateCandidate(second, manifest: true);
        Assert.Null(SilksongInstallDiscovery.DiscoverFromSteamRoots([first, second], Directory.Exists));
    }

    [Fact]
    public void SteamDiscoveryDoesNotTreatAnUnrecognizedBuildIdAsAnIdentityPin()
    {
        string game = CreateCandidate(root, manifest: true, buildId: "99999999");
        Assert.Null(SilksongInstallDiscovery.DiscoverFromSteamRoots([root], static _ => false));
        Assert.Equal(game, SilksongInstallDiscovery.DiscoverFromSteamRoots([root], path => path == game));
    }

    private static string CreateCandidate(string root, bool manifest, string buildId = "22479045")
    {
        string apps = Path.Combine(root, "steamapps");
        string path = Path.Combine(apps, "common", "Hollow Knight Silksong");
        Directory.CreateDirectory(path);
        if (manifest) File.WriteAllText(Path.Combine(apps, "appmanifest_1030300.acf"), $"\"AppState\"\n{{\n\"appid\" \"1030300\"\n\"installdir\" \"Hollow Knight Silksong\"\n\"buildid\" \"{buildId}\"\n}}");
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
