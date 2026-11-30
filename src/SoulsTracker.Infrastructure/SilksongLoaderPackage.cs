using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace SoulsTracker.Infrastructure;

internal static class SilksongLoaderPackage
{
    internal const string SteamAppIdHash = "F287AD725389D70370C351B84A82169C4CF9E1D9FD9C010439B7DE2C283159C7";
    internal const string ArchiveHash = "A343275C6953FF12233E059D6D406FBDB9FAF795FA695F12D5E7AD5C70FB6DA7";
    private static readonly Uri PackageUri = new("https://gcdn.thunderstore.io/live/repository/packages/silksong_modding-BepInExPack_Silksong-1.0.3.zip");
    private const string Prefix = "BepInExPack/";
    private const int MaximumArchiveBytes = 1024 * 1024;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });

    internal static IReadOnlyDictionary<string, string> ComponentHashes { get; } = SilksongInstallDiscovery.LoaderCore
        .Select(file => ($"BepInEx/core/{file.Name}", file.Sha256)).Concat([
            ("winhttp.dll", SilksongInstallDiscovery.LoaderProxyHash),
            ("doorstop_config.ini", "4D5C6DFA0F771C6A5B1B0C559ACA0BD0ECE7D08B08FFF894708DC3B73CE73CFC"),
            ("BepInEx/config/BepInEx.cfg", "354870C99365F7FD03332C6B1825623F2397894B854304E287943C616EDF9501"),
            (".doorstop_version", "C4650C1208019130CF87A65C435054F668AB023CB208FAA439DB2E1ABD864071"),
            ("steam_appid.txt", SteamAppIdHash),
        ]).ToDictionary(pair => pair.Item1, pair => pair.Item2, StringComparer.Ordinal);

    internal static IReadOnlyDictionary<string, byte[]> Load(string cache, Func<byte[]> download)
    {
        HollowKnightInstallDiscovery.EnsureSafePath(cache);
        if (new FileInfo(cache) is { Exists: true, Length: > 0 and <= MaximumArchiveBytes })
        {
            try
            {
                using FileStream stream = File.OpenRead(cache);
                if (stream.Length is > 0 and <= MaximumArchiveBytes)
                {
                    byte[] cached = new byte[checked((int)stream.Length)];
                    stream.ReadExactly(cached);
                    if (stream.ReadByte() == -1) return Read(cached);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } // An unusable cache never authorizes installation.
        }
        byte[] bytes = download();
        var files = Read(bytes);
        string staging = cache + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            HollowKnightInstallDiscovery.EnsureSafePath(cache);
            File.Move(staging, cache, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        finally
        {
            try { File.Delete(staging); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return files;
    }

    internal static async Task<byte[]> DownloadAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            using HttpResponseMessage response = await Client.GetAsync(PackageUri, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using Stream source = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            using var result = new MemoryStream();
            byte[] buffer = new byte[8192];
            int read;
            while ((read = await source.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) != 0)
            {
                if (result.Length + read > MaximumArchiveBytes) throw new IOException("The Silksong loader download exceeded its size limit.");
                result.Write(buffer, 0, read);
            }
            return result.ToArray();
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or IOException)
        {
            throw new IOException("Could not download the Silksong loader. Check your internet connection and retry Install Death Tracking.", error);
        }
    }

    // The complete archive digest pins the publisher's manifest and every entry,
    // including the metadata and non-Windows files we never write to disk.
    internal static IReadOnlyDictionary<string, byte[]> Read(byte[] bytes)
    {
        if (bytes.Length > MaximumArchiveBytes || Convert.ToHexString(SHA256.HashData(bytes)) != ArchiveHash)
            throw new IOException("The downloaded Silksong loader did not match the expected package. Nothing was installed. Try again later.");
        using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        if (archive.Entries.Count != 35 || archive.GetEntry("manifest.json") is not { Length: 337 })
            throw new IOException("The Silksong loader package inventory changed.");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach ((string path, string hash) in ComponentHashes)
        {
            ZipArchiveEntry entry = archive.GetEntry(Prefix + path) ?? throw new IOException("The Silksong loader package is incomplete.");
            if (entry.Length is <= 0 or > MaximumArchiveBytes) throw new IOException("The Silksong loader package entry is invalid.");
            using Stream source = entry.Open();
            byte[] file = new byte[checked((int)entry.Length)];
            source.ReadExactly(file);
            if (source.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(file)) != hash)
                throw new IOException("A Silksong loader component did not match its expected digest.");
            files.Add(path, file);
        }
        return files;
    }
}
