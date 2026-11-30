using System.Text;
using System.IO;
using System.Threading.Channels;
using SoulsTracker.Application;
using SoulsTracker.Domain;
using SoulsTracker.Infrastructure;

namespace SoulsTracker.Desktop;

/// <summary>Best-effort local OBS Text-source writer; tracker commits never wait for file I/O.</summary>
internal sealed class TextExportStatePublisher : ITrackerStateChangePublisher, IAsyncDisposable
{
    private RuntimeGameObservation? runtimeObservation;
    private PersistentPluginObservation? pluginObservation;
    private readonly Channel<(PersistentTrackerState State, long? Total, bool GameChanged)> writes =
        Channel.CreateUnbounded<(PersistentTrackerState, long?, bool)>();
    private readonly Task worker;

    internal TextExportStatePublisher() => worker = ProcessWritesAsync();

    internal event EventHandler<bool>? WriteCompleted;

    public async Task PublishAsync(TrackerStateChanged notification, CancellationToken cancellationToken = default)
    {
        if (notification.CommandType is TrackerCommandType.UpdateEldenRingSaveConfiguration or TrackerCommandType.UpdateLiesOfPSaveConfiguration)
        {
            Volatile.Write(ref runtimeObservation, null);
        }
        RuntimeGameObservation? observation = RuntimeObservationFor(notification.State, Volatile.Read(ref runtimeObservation));
        if (observation is null) Volatile.Write(ref runtimeObservation, null);
        PersistentPluginObservation? plugin = Volatile.Read(ref pluginObservation);
        if (GameCatalog.GetRequired(notification.State.SelectedGameId).TrackingMode != GameTrackingMode.PersistentPlugin || plugin?.SourceIdentity != EffectiveDeathTotalResult.SourceIdentityFor(notification.State))
            Volatile.Write(ref pluginObservation, null);
        long? displayedTotal = EffectiveDeathTotalResult.Resolve(notification.State, observation, Volatile.Read(ref pluginObservation)).EffectiveDisplayedTotal;
        await QueueWrite(notification.State, displayedTotal, notification.CommandType == TrackerCommandType.SelectGame).ConfigureAwait(false);
    }

    internal async void PublishRuntimeObservation(PersistentTrackerState state, RuntimeGameReadResult? result)
    {
        if (result?.Status is RuntimeGameReaderStatus.Cached) return;
        RuntimeGameObservation? observation = result is { Observation: { } candidate }
            ? RuntimeObservationFor(state, candidate)
            : null;
        Volatile.Write(ref runtimeObservation, observation);
        Volatile.Write(ref pluginObservation, result?.PluginObservation);
        await QueueWrite(state, EffectiveDeathTotalResult.Resolve(state, observation, result?.PluginObservation).EffectiveDisplayedTotal).ConfigureAwait(false);
    }

    private static RuntimeGameObservation? RuntimeObservationFor(PersistentTrackerState state, RuntimeGameObservation? observation) =>
        observation?.GameId == state.SelectedGameId &&
        EffectiveDeathTotalResult.Resolve(state, observation).Status is not EffectiveDeathTotalStatus.SourceMismatch &&
        (state.SelectedGameId != GameId.BlackMythWukong || state.BlackMythWukongSave.LocalPath is not null) &&
        (state.SelectedGameId != GameId.LiesOfP || state.LiesOfPSave.LocalPath is not null)
            ? observation
            : null;

    private ValueTask QueueWrite(PersistentTrackerState state, long? displayedTotal, bool gameChanged = false) =>
        writes.Writer.WriteAsync((state, displayedTotal, gameChanged));

    private async Task ProcessWritesAsync()
    {
        await foreach (var write in writes.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            bool succeeded = await WriteAsync(write.State, write.Total, write.GameChanged).ConfigureAwait(false);
            WriteCompleted?.Invoke(this, succeeded);
        }
    }

    public async ValueTask DisposeAsync()
    {
        writes.Writer.TryComplete();
        await worker.ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    internal static Task<bool> WriteAsync(PersistentTrackerState state) => WriteAsync(state, displayedTotal: null);

    internal static async Task<bool> WriteAsync(PersistentTrackerState state, long? displayedTotal, bool gameChanged = false)
    {
        displayedTotal ??= EffectiveDeathTotalResult.Resolve(state, observation: null).EffectiveDisplayedTotal;
        TextExportConfiguration config = state.TextExports;
        bool succeeded = true;
        bool hasDisplayedDeathTotal = GameCatalog.GetRequired(state.SelectedGameId).TrackingMode == GameTrackingMode.ManualOnly || displayedTotal.HasValue;
        if (config.DeathsEnabled && config.DeathsPath is not null && hasDisplayedDeathTotal)
        {
            long total = displayedTotal ?? state.GetManualDeathCounter(state.SelectedGameId).Value;
            succeeded &= await AtomicWriteAsync(config.DeathsPath, $"Total Deaths: {total}").ConfigureAwait(false);
        }
        else if (config.DeathsEnabled && config.DeathsPath is not null &&
            (gameChanged || state.SelectedGameId == GameId.BlackMythWukong || state.SelectedGameId == GameId.LiesOfP || GameCatalog.GetRequired(state.SelectedGameId).TrackingMode == GameTrackingMode.PersistentPlugin))
        {
            succeeded &= await AtomicWriteAsync(config.DeathsPath, string.Empty).ConfigureAwait(false);
        }
        return succeeded;
    }

    internal static async Task<bool> AtomicWriteAsync(string selectedPath, string content)
    {
        string? temporary = null;
        try
        {
            string? directory = Path.GetDirectoryName(selectedPath);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return false;
            temporary = Path.Combine(directory, $".{Path.GetFileName(selectedPath)}.{Guid.NewGuid():N}.tmp");
            await File.WriteAllTextAsync(temporary, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)).ConfigureAwait(false);
            File.Move(temporary, selectedPath, overwrite: true);
            return true;
        }
        catch { return false; }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); } catch { }
            }
        }
    }
}
