using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SoulsTracker.Infrastructure;

public sealed record SilksongInstallation(string Directory, string Version, bool Supported, bool HasSupportedLoader)
{
    public bool CanInstallLoader { get; init; }
    public bool HasPendingLoaderSetup { get; init; }
}

/// <summary>Identifies the verified Windows Steam build without loading game code.</summary>
public static partial class SilksongInstallDiscovery
{
    internal const string ProcessName = "Hollow Knight Silksong";
    internal const string Executable = ProcessName + ".exe";
    internal const string Version = "1.0.30000";
    private const string GameHash = "70713BB2B1F1B0C4C6B7007FA6A8446CF79818CB5E308C48C094C4D1DE7114BB";
    private const string ExeHash = "5957B04989DE6E242938F5EE0FC745A5B1AF42DA8CCA44B0E6F8DAF30D836496";
    private const string SteamApiHash = "1ADD7F151FA644870A735AE86E68D1F019F296130D8E7C0A7ED3ECC7482DCCBC";
    internal const string LoaderProxyHash = "C8D4F45CA81979ACDA889AAA1B4334E010B70E4C3960B15D323D2829AB424257";
    internal static readonly (string Name, string Sha256)[] LoaderCore =
    [
        ("0Harmony.dll", "1A21CC03424FC82C3DD1346905D16494536B9595AE4162228D99FB7C285C1031"),
        ("0Harmony20.dll", "BBF97A2DCA0298D9E27C1F0E2D5C2F96ECC1AE30AAA821DDEC7B948A9F878AE3"),
        ("BepInEx.dll", "A64AC503266928D4A939821FBA912B0510BA4AF50A9649072F0C408146ABAD63"),
        ("BepInEx.Harmony.dll", "76DFE3BD2959AD12E5EF68BBB95B408F14EB5C54BDBBD56802DC681DEDFC7BD7"),
        ("BepInEx.Preloader.dll", "24EA4F141EB34631FD3A978ABBA1C6B4519A4C257B5F0716E09241DDF48A8628"),
        ("HarmonyXInterop.dll", "48718FCB19F31F8A4549CB699BA890BF228B690983BA0C61FEE81A1C76E4F851"),
        ("Mono.Cecil.dll", "7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6"),
        ("Mono.Cecil.Mdb.dll", "5896D1898F616701FFF18F3B2C71E6B844D2390EF9F41E1C5FCCCE8CB27C698E"),
        ("Mono.Cecil.Pdb.dll", "174DB44A067F58561510AF746F3CAEB032037762C57A31C8D9EE32DB25174984"),
        ("Mono.Cecil.Rocks.dll", "54AC539FB5DDC8B44C0E9ACD0FCB7324F89D1A072EDF8EBC1B06DD691E3D3927"),
        ("MonoMod.RuntimeDetour.dll", "40E49BB314391CD7BDDC2644F8553EEBA92C194B940836B103DF16955C464E0C"),
        ("MonoMod.Utils.dll", "9D1495F147AC93C4F81F84538C1A326E8F8A6AEFC78D6289D798F3CE1162C5E9"),
    ];

    public static string? Discover()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        string? steam = key?.GetValue("SteamPath") as string;
        return DiscoverFromSteamRoots([steam ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")],
            static path => Inspect(path) is not null);
    }

    internal static string? DiscoverFromSteamRoots(IEnumerable<string> roots, Func<string, bool> inspect)
    {
        string? result = null;
        foreach (string root in HollowKnightInstallDiscovery.SteamLibraryRoots(roots))
        {
            try
            {
                string steamApps = Path.Combine(root, "steamapps");
                string manifest = Path.Combine(steamApps, "appmanifest_1030300.acf");
                HollowKnightInstallDiscovery.EnsureSafePath(manifest);
                if (new FileInfo(manifest) is not { Exists: true, Length: <= 65536 }) continue;
                string text = File.ReadAllText(manifest);
                if (!SteamApp().IsMatch(text) || !SteamDirectory().IsMatch(text)) continue;
                string directory = Path.Combine(steamApps, "common", ProcessName);
                if (!inspect(directory)) continue;
                if (result is not null) return null;
                result = directory;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return result;
    }

    public static SilksongInstallation? Inspect(string directory)
    {
        try
        {
            directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            string exe = Path.Combine(directory, Executable);
            string assembly = Path.Combine(directory, ProcessName + "_Data", "Managed", "Assembly-CSharp.dll");
            HollowKnightInstallDiscovery.EnsureSafePath(exe);
            HollowKnightInstallDiscovery.EnsureSafePath(assembly);
            if (!File.Exists(exe) || new FileInfo(assembly) is not { Exists: true, Length: <= 33554432 }) return null;
            string? version = ReadVersion(assembly);
            if (version is null) return null;
            string steamLibrary = Path.Combine(directory, ProcessName + "_Data", "Plugins", "x86_64", "steam_api64.dll");
            bool supported = version == Version && MatchesHash(exe, ExeHash) && MatchesHash(assembly, GameHash) && MatchesHash(steamLibrary, SteamApiHash);
            string pending = Path.Combine(directory, SilksongPluginInstaller.PendingLoaderDirectory);
            HollowKnightInstallDiscovery.EnsureSafePath(pending);
            return new(directory, version, supported, supported && HasLoader(directory))
            {
                CanInstallLoader = supported && HasNoLoaderFiles(directory),
                HasPendingLoaderSetup = supported && System.IO.Directory.Exists(pending),
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or BadImageFormatException or InvalidOperationException or NotSupportedException)
        { return null; }
    }

    private static string? ReadVersion(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
        {
            TypeDefinition type = metadata.GetTypeDefinition(handle);
            if (!metadata.StringComparer.Equals(type.Name, "Constants") || !type.Namespace.IsNil) continue;
            foreach (FieldDefinitionHandle fieldHandle in type.GetFields())
            {
                FieldDefinition field = metadata.GetFieldDefinition(fieldHandle);
                if (!metadata.StringComparer.Equals(field.Name, "GAME_VERSION") || field.GetDefaultValue().IsNil) continue;
                Constant constant = metadata.GetConstant(field.GetDefaultValue());
                if (constant.TypeCode != ConstantTypeCode.String) return null;
                BlobReader blob = metadata.GetBlobReader(constant.Value);
                return blob.Length <= 64 ? blob.ReadUTF16(blob.Length) : null;
            }
        }
        return null;
    }

    private static bool HasLoader(string path)
    {
        string config = Path.Combine(path, "doorstop_config.ini");
        HollowKnightInstallDiscovery.EnsureSafePath(config);
        return new FileInfo(config) is { Exists: true, Length: <= 16384 } && DoorstopEnabled(File.ReadAllText(config)) &&
            MatchesHash(Path.Combine(path, "winhttp.dll"), LoaderProxyHash) &&
            LoaderCore.All(file => MatchesHash(Path.Combine(path, "BepInEx", "core", file.Name), file.Sha256));
    }

    internal static bool HasNoLoaderFiles(string directory)
    {
        string appId = Path.Combine(directory, "steam_appid.txt");
        HollowKnightInstallDiscovery.EnsureSafePath(appId);
        if (System.IO.Directory.Exists(appId) || (File.Exists(appId) && !MatchesHash(appId, SilksongLoaderPackage.SteamAppIdHash))) return false;
        foreach (string name in new[] { "BepInEx", "winhttp.dll", "doorstop_config.ini", ".doorstop_version" })
        {
            string path = Path.Combine(directory, name);
            HollowKnightInstallDiscovery.EnsureSafePath(path);
            if (File.Exists(path) || System.IO.Directory.Exists(path)) return false;
        }
        return !HasAlternateLoader(directory);
    }

    internal static bool HasAlternateLoader(string directory)
    {
        foreach (string name in new[] { "version.dll", "dinput8.dll", "MelonLoader" })
        {
            string path = Path.Combine(directory, name);
            HollowKnightInstallDiscovery.EnsureSafePath(path);
            if (File.Exists(path) || System.IO.Directory.Exists(path)) return true;
        }
        return false;
    }

    internal static bool DoorstopEnabled(string configuration)
    {
        var general = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool inGeneral = false;
        foreach (string raw in configuration.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line.StartsWith('['))
            {
                inGeneral = line.Equals("[General]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            int separator = line.IndexOf('=');
            if (inGeneral && separator > 0 && !general.TryAdd(line[..separator].Trim(), line[(separator + 1)..].Trim())) return false;
        }
        return general.TryGetValue("enabled", out string? enabled) && enabled.Equals("true", StringComparison.OrdinalIgnoreCase) &&
            general.TryGetValue("target_assembly", out string? target) &&
            target.Replace('/', '\\').Equals(@"BepInEx\core\BepInEx.Preloader.dll", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool MatchesHash(string path, string hash)
    {
        HollowKnightInstallDiscovery.EnsureSafePath(path);
        if (new FileInfo(path) is not { Exists: true, Length: <= 33554432 }) return false;
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)) == hash;
    }

    internal static bool Running()
    {
        Process[] processes = Process.GetProcessesByName(ProcessName);
        try { return processes.Length > 0; }
        finally { foreach (Process process in processes) process.Dispose(); }
    }

    [GeneratedRegex("^\\s*\"appid\"\\s*\"1030300\"\\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex SteamApp();

    [GeneratedRegex("^\\s*\"installdir\"\\s*\"Hollow Knight Silksong\"\\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.NonBacktracking)]
    private static partial Regex SteamDirectory();
}
