using System.Globalization;
using System.IO;
using SoulsTracker.Application;
using SoulsTracker.Domain;
using SoulsTracker.Infrastructure;

namespace SoulsTracker.Desktop;

public sealed partial class DesktopTrackerViewModel
{
    private long silksongInspectionVersion;
    private bool silksongSetupPending;
    private SilksongInstallation? inspectedSilksong;
    private string? silksongSetupMessage;
    private Guid? silksongPredecessorId;

    public bool IsSilksongSelected => state?.SelectedGameId == GameId.Silksong;
    public string? SilksongGameDirectory => state?.Silksong.GameDirectory;
    public string SilksongDirectoryText => SilksongGameDirectory ?? "No directory selected";
    public bool CanConfigureSilksong => ControlsEnabled && !silksongSetupPending;
    public bool IsSilksongInstalled => IsSilksongSelected && state?.Silksong.InstallationId is not null;
    public bool IsSilksongInstallVisible => !IsSilksongInstalled;
    public bool CanInstallSilksong => CanConfigureSilksong && !IsSilksongInstalled && inspectedSilksong is { Supported: true } game &&
        (game.HasSupportedLoader || game.CanInstallLoader || game.HasPendingLoaderSetup) &&
        PathsEqual(game.Directory, SilksongGameDirectory);
    public bool CanRemoveSilksong => CanConfigureSilksong && IsSilksongInstalled;
    private bool SilksongUpgradeNeeded => IsSilksongInstalled && silksongPredecessorId == state?.Silksong.InstallationId &&
        inspectedSilksong is { Supported: true, HasSupportedLoader: true } game && PathsEqual(game.Directory, SilksongGameDirectory);
    public string SilksongSetupStatus => silksongSetupMessage ?? (silksongSetupPending ? "Checking Silksong setup..." :
        SilksongGameDirectory is null ? "Choose the Silksong game folder." :
        inspectedSilksong is null ? "The selected folder is unavailable." :
        !inspectedSilksong.Supported ? $"This Silksong build ({inspectedSilksong.Version}) is unsupported." :
        inspectedSilksong.HasPendingLoaderSetup ? "Setup was interrupted. Close Silksong and choose Install Death Tracking to resume." :
        !inspectedSilksong.HasSupportedLoader && !inspectedSilksong.CanInstallLoader ? "Existing Silksong loader files are incompatible, incomplete, or disabled. They were left unchanged." :
        SilksongUpgradeNeeded ? SilksongPluginInstaller.PredecessorUpgradeMessage :
        IsSilksongInstalled ? pluginStatus ?? "Open a save in Silksong to start tracking." : "Death tracking is not installed.");

    private PersistentPluginObservation? CurrentSilksongObservation => IsSilksongInstalled && state is not null && pluginObservation is { } value &&
        EffectiveDeathTotalResult.Resolve(state, null, value).EffectiveDisplayedTotal.HasValue ? value : null;
    public long SilksongAddedDeaths => CurrentSilksongObservation is { } value && state?.Silksong.InstallationId is { } id
        ? state.Silksong.DeathAdjustments.Get(id, value.RunId) : 0;
    public string SilksongSavedDeathsText => CurrentSilksongObservation?.Total.ToString(CultureInfo.InvariantCulture) ?? "Unavailable";
    public bool CanIncrementSilksongDeaths => ControlsEnabled && CurrentSilksongObservation is { } value && value.Total < long.MaxValue - SilksongAddedDeaths;
    public bool CanDecrementSilksongDeaths => ControlsEnabled && SilksongAddedDeaths > 0;

    internal Task AdjustSilksongAsync(bool increment, CancellationToken token = default)
    {
        if (!(increment ? CanIncrementSilksongDeaths : CanDecrementSilksongDeaths) || CurrentSilksongObservation is not { } value ||
            state?.Silksong.InstallationId is not { } installation) return Task.CompletedTask;
        return SubmitCounterAsync(new AdjustSilksongDeathsCommand(installation, value.RunId, increment),
            () => SilksongAddedDeaths, nameof(SilksongAddedDeaths), () => CanDecrementSilksongDeaths,
            nameof(CanDecrementSilksongDeaths), token, () => CanIncrementSilksongDeaths, nameof(CanIncrementSilksongDeaths));
    }

    internal Task DiscoverSilksongAsync(Func<string, SilksongInstallation?>? inspect = null, Func<string, Guid?>? readIdentity = null) =>
        InspectSilksongAsync(SilksongGameDirectory, allowDiscovery: true, inspect, readIdentity);
    internal Task ChooseSilksongDirectoryAsync(string directory) => InspectSilksongAsync(directory, allowDiscovery: false);

    private async Task InspectSilksongAsync(string? directory, bool allowDiscovery,
        Func<string, SilksongInstallation?>? inspect = null, Func<string, Guid?>? readIdentity = null)
    {
        if (!IsSilksongSelected || IsBusy || silksongSetupPending) return;
        long version = ++silksongInspectionVersion;
        silksongSetupPending = true;
        silksongSetupMessage = null;
        NotifySilksong();
        try
        {
            var result = await Task.Run(() =>
            {
                string? path = directory ?? (allowDiscovery ? SilksongInstallDiscovery.Discover() : null);
                SilksongInstallation? game = path is null ? null : (inspect ?? SilksongInstallDiscovery.Inspect)(path);
                string? ownedPath = game?.Directory ?? path;
                bool predecessor = false;
                Guid? id = ownedPath is null ? null : readIdentity is not null ? readIdentity(ownedPath) :
                    SilksongPluginInstaller.ReadInstalledIdentity(ownedPath, out predecessor);
                return (Game: game, Id: id, Predecessor: predecessor);
            });
            if (!IsSilksongSelected || version != silksongInspectionVersion) return;
            if (result.Game is null && result.Id is null && !allowDiscovery)
            {
                silksongSetupMessage = "Choose the folder containing Hollow Knight Silksong.exe.";
                return;
            }
            inspectedSilksong = result.Game;
            silksongPredecessorId = result.Predecessor ? result.Id : null;
            if (result.Game is { } found)
                await SubmitAsync(new UpdateSilksongConfigurationCommand(new(found.Directory, result.Id)), CancellationToken.None);
            else if ((directory ?? SilksongGameDirectory) is { } missing)
                await SubmitAsync(new UpdateSilksongConfigurationCommand(new(missing, result.Id)), CancellationToken.None);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        { silksongSetupMessage = "The Silksong installation could not be inspected."; }
        finally
        {
            silksongSetupPending = false;
            NotifySilksong();
        }
    }

    internal async Task ChangeSilksongSetupAsync(bool install)
    {
        if (!(install ? CanInstallSilksong : CanRemoveSilksong) || SilksongGameDirectory is not { } directory) return;
        Guid? previous = state?.Silksong.InstallationId;
        silksongSetupPending = true;
        silksongSetupMessage = install ? "Installing Silksong death tracking..." : "Removing Silksong death tracking...";
        NotifySilksong();
        try
        {
            var installer = CreateSilksongInstaller();
            var change = await Task.Run(() =>
            {
                if (install)
                {
                    Guid installed = installer.Install(directory);
                    Guid? owned = SilksongPluginInstaller.ReadInstalledIdentity(directory, out bool predecessor);
                    if (owned != installed) throw new IOException("Silksong setup changed before it could be verified. Refresh and try again.");
                    return (Id: owned, Predecessor: predecessor);
                }
                if (previous is { } id) installer.Remove(directory, id);
                return (Id: (Guid?)null, Predecessor: false);
            });
            Guid? result = change.Id;
            await SubmitAsync(new UpdateSilksongConfigurationCommand(new(directory, result)), CancellationToken.None);
            inspectedSilksong = await Task.Run(() => SilksongInstallDiscovery.Inspect(directory));
            silksongPredecessorId = change.Predecessor ? result : null;
            if (state?.Silksong.InstallationId == result)
                silksongSetupMessage = change.Predecessor ? SilksongPluginInstaller.PredecessorUpgradeMessage :
                    install ? "Installed. Restart Silksong and open a save." : "Death tracking removed. Saved totals were retained.";
            else
                silksongSetupMessage = "The game folder changed, but SoulsTracker could not save the setup. Refresh to read the installation again.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            inspectedSilksong = await Task.Run(() => SilksongInstallDiscovery.Inspect(directory));
            silksongSetupMessage = error.Message;
        }
        finally
        {
            silksongSetupPending = false;
            NotifySilksong();
        }
    }

    private static SilksongPluginInstaller CreateSilksongInstaller()
    {
        using Stream stream = typeof(DesktopTrackerViewModel).Assembly.GetManifestResourceStream("SoulsTracker.Silksong.sha256")
            ?? throw new IOException("This build does not include the Silksong tracking payload.");
        using var reader = new StreamReader(stream);
        return new(Path.Combine(AppContext.BaseDirectory, "Silksong", "Soulstracker.Silksong.dll"), reader.ReadToEnd().Trim());
    }

    private void NotifySilksong()
    {
        OnPropertyChanged(nameof(IsSilksongSelected));
        OnPropertyChanged(nameof(SilksongGameDirectory));
        OnPropertyChanged(nameof(SilksongDirectoryText));
        OnPropertyChanged(nameof(CanConfigureSilksong));
        OnPropertyChanged(nameof(IsSilksongInstalled));
        OnPropertyChanged(nameof(IsSilksongInstallVisible));
        OnPropertyChanged(nameof(CanInstallSilksong));
        OnPropertyChanged(nameof(CanRemoveSilksong));
        OnPropertyChanged(nameof(SilksongSetupStatus));
        OnPropertyChanged(nameof(SilksongAddedDeaths));
        OnPropertyChanged(nameof(SilksongSavedDeathsText));
        OnPropertyChanged(nameof(CanIncrementSilksongDeaths));
        OnPropertyChanged(nameof(CanDecrementSilksongDeaths));
        OnPropertyChanged(nameof(RuntimeReaderStatusText));
    }
}
