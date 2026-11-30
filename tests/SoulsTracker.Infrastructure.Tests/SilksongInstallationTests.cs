using System.IO;
using SoulsTracker.Infrastructure;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongInstallationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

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

    private static string CreateCandidate(string root, bool manifest)
    {
        string apps = Path.Combine(root, "steamapps");
        string path = Path.Combine(apps, "common", "Hollow Knight Silksong");
        Directory.CreateDirectory(path);
        if (manifest) File.WriteAllText(Path.Combine(apps, "appmanifest_1030300.acf"), "\"AppState\"\n{\n\"appid\" \"1030300\"\n\"installdir\" \"Hollow Knight Silksong\"\n}");
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
