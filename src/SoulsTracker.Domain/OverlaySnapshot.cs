using System.Collections.ObjectModel;

namespace SoulsTracker.Domain;

/// <summary>
/// Identifies the source and availability of a Total Deaths display value.
/// </summary>
public enum TotalDeathsDisplaySource
{
    Unavailable,
    Manual,
    GameLifetimeReader,
    PersistentPlugin,
}

/// <summary>
/// Provides canonical selected-game metadata for an overlay snapshot.
/// </summary>
public sealed class OverlayGameMetadata
{
    /// <summary>
    /// Initializes metadata for one selectable game.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the game is unknown or disabled.</exception>
    public OverlayGameMetadata(GameId gameId)
    {
        ArgumentNullException.ThrowIfNull(gameId);

        GameDefinition definition = GameCatalog.GetRequired(gameId);
        if (!definition.IsSelectable)
        {
            throw new ArgumentException("A disabled SOON game cannot have overlay metadata.", nameof(gameId));
        }

        GameId = gameId;
        DisplayName = definition.DisplayName;
    }

    /// <summary>
    /// Gets the canonical selected game ID.
    /// </summary>
    public GameId GameId { get; }

    /// <summary>
    /// Gets the canonical display name for the selected game.
    /// </summary>
    public string DisplayName { get; }
}

/// <summary>
/// Represents a validated Total Deaths value suitable for read-only display.
/// </summary>
public sealed class TotalDeathsDisplayValue
{
    private TotalDeathsDisplayValue(TotalDeathsDisplaySource source, GameId? gameId, long? value)
    {
        Source = source;
        GameId = gameId;
        Value = value;
    }

    /// <summary>
    /// Gets the unavailable display value, which contains no numeric value or game ID.
    /// </summary>
    public static TotalDeathsDisplayValue Unavailable { get; } = new(
        TotalDeathsDisplaySource.Unavailable,
        gameId: null,
        value: null);

    /// <summary>Creates a numeric zero for a selected game whose reader has no value yet.</summary>
    public static TotalDeathsDisplayValue FromUnavailableSelectedGame(GameId gameId)
    {
        ArgumentNullException.ThrowIfNull(gameId);
        return new TotalDeathsDisplayValue(TotalDeathsDisplaySource.Unavailable, gameId, 0);
    }

    /// <summary>Creates a selected-game unavailable value without a numeric placeholder.</summary>
    public static TotalDeathsDisplayValue UnavailableForSelectedGame(GameId gameId)
    {
        ArgumentNullException.ThrowIfNull(gameId);
        return new TotalDeathsDisplayValue(TotalDeathsDisplaySource.Unavailable, gameId, null);
    }

    public static TotalDeathsDisplayValue FromPersistentPlugin(long total) => FromPersistentPlugin(GameId.HollowKnight, total);

    public static TotalDeathsDisplayValue FromPersistentPlugin(GameId gameId, long total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        if (GameCatalog.GetRequired(gameId).TrackingMode != GameTrackingMode.PersistentPlugin)
            throw new ArgumentException("The game does not use a persistent plugin.", nameof(gameId));
        return new(TotalDeathsDisplaySource.PersistentPlugin, gameId, total);
    }

    /// <summary>Creates a manual display value for Demon Souls.</summary>
    public static TotalDeathsDisplayValue FromManualCounter(
        GameId gameId,
        ManualDeathCounter manualDeathCounter)
    {
        ArgumentNullException.ThrowIfNull(gameId);
        ArgumentNullException.ThrowIfNull(manualDeathCounter);
        if (gameId != GameId.DemonsSouls)
        {
            throw new ArgumentException("Manual Total Deaths is available only for the supported manual profiles.", nameof(gameId));
        }

        return new TotalDeathsDisplayValue(
            TotalDeathsDisplaySource.Manual,
            gameId,
            manualDeathCounter.Value);
    }

    /// <summary>
    /// Creates a reader display value from a validated runtime observation.
    /// </summary>
    public static TotalDeathsDisplayValue FromRuntimeObservation(
        RuntimeGameObservation runtimeObservation)
    {
        ArgumentNullException.ThrowIfNull(runtimeObservation);

        return new TotalDeathsDisplayValue(
            TotalDeathsDisplaySource.GameLifetimeReader,
            runtimeObservation.GameId,
            runtimeObservation.TotalDeaths.Value);
    }

    /// <summary>Creates a display value with a locally combined numeric total.</summary>
    public static TotalDeathsDisplayValue WithNumericValue(TotalDeathsDisplayValue value, long numericValue)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(numericValue);
        return new TotalDeathsDisplayValue(value.Source, value.GameId, numericValue);
    }

    /// <summary>
    /// Gets the explicit availability and source status.
    /// </summary>
    public TotalDeathsDisplaySource Source { get; }

    /// <summary>
    /// Gets the game that supplied the value, or <see langword="null"/> when unavailable.
    /// </summary>
    public GameId? GameId { get; }

    /// <summary>
    /// Gets the non-negative numeric display value, or <see langword="null"/> when unavailable.
    /// </summary>
    public long? Value { get; }
}


/// <summary>
/// Contains the secret-free, validated presentation choices an overlay browser
/// needs. Endpoint credentials deliberately do not cross this boundary.
/// </summary>
public sealed class OverlayPresentationConfiguration
{
    /// <summary>
    /// Creates the browser-safe projection of persisted overlay configuration.
    /// </summary>
    public static OverlayPresentationConfiguration From(OverlayConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new OverlayPresentationConfiguration(
            configuration.TotalDeaths.IsEnabled,
            configuration.TotalDeaths.ShowGameName,
            configuration.TotalDeaths.CompactTitle,
            configuration.TotalDeaths.TitleIconMode,
            configuration.TotalDeaths.Appearance);
    }

    /// <summary>
    /// Initializes a validated browser-safe overlay presentation projection.
    /// </summary>
    public OverlayPresentationConfiguration(
        bool isTotalDeathsEnabled,
        bool showGameName,
        bool totalDeathsCompactTitle = false,
        OverlayTitleIconMode totalDeathsTitleIconMode = OverlayTitleIconMode.Off,
        OverlayAppearance? totalDeathsAppearance = null)
    {

        IsTotalDeathsEnabled = isTotalDeathsEnabled;
        ShowGameName = false;

        TotalDeathsCompactTitle = true;
        TotalDeathsTitleIconMode = Enum.IsDefined(totalDeathsTitleIconMode) ? totalDeathsTitleIconMode : OverlayTitleIconMode.Off;
        TotalDeathsAppearance = (totalDeathsAppearance ?? OverlayAppearance.Default).WithAlignment(OverlayTextAlignment.Left);

    }

    /// <summary>Gets whether the Total Deaths layout is visible.</summary>
    public bool IsTotalDeathsEnabled { get; }

    /// <summary>Gets whether the selected game name is visible with Total Deaths.</summary>
    public bool ShowGameName { get; }

    public bool TotalDeathsCompactTitle { get; }
    public OverlayTitleIconMode TotalDeathsTitleIconMode { get; }
    public OverlayAppearance TotalDeathsAppearance { get; }

}

/// <summary>
/// Holds an immutable, typed read-only overlay payload.
/// </summary>
public sealed class OverlaySnapshot
{
    /// <summary>
    /// Gets the only schema version supported by this contract.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Initializes a validated, read-only overlay snapshot.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when the selected game, death display, or timestamp conflicts.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the schema version or sequence number is unsupported.</exception>
    public OverlaySnapshot(
        int schemaVersion,
        long sequenceNumber,
        DateTimeOffset generatedAtUtc,
        OverlayGameMetadata? selectedGame,
        TotalDeathsDisplayValue totalDeaths)
        : this(
            schemaVersion,
            sequenceNumber,
            generatedAtUtc,
            selectedGame,
            totalDeaths,
            OverlayPresentationConfiguration.From(OverlayConfiguration.Default))
    {
    }

    /// <summary>
    /// Initializes a validated, read-only snapshot with its secret-free
    /// presentation projection.
    /// </summary>
    public OverlaySnapshot(
        int schemaVersion,
        long sequenceNumber,
        DateTimeOffset generatedAtUtc,
        OverlayGameMetadata? selectedGame,
        TotalDeathsDisplayValue totalDeaths,
        OverlayPresentationConfiguration presentation)
    {
        if (schemaVersion != CurrentSchemaVersion)
        {
            throw new ArgumentOutOfRangeException(
                nameof(schemaVersion),
                schemaVersion,
                "The overlay snapshot schema version is unsupported.");
        }

        if (sequenceNumber < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sequenceNumber),
                sequenceNumber,
                "The overlay snapshot sequence number cannot be negative.");
        }

        if (generatedAtUtc.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("The overlay snapshot timestamp must be UTC.", nameof(generatedAtUtc));
        }

        ArgumentNullException.ThrowIfNull(totalDeaths);
        ArgumentNullException.ThrowIfNull(presentation);

        ValidateSelectionAndDisplay(selectedGame, totalDeaths);

        SchemaVersion = schemaVersion;
        SequenceNumber = sequenceNumber;
        GeneratedAtUtc = generatedAtUtc;
        SelectedGame = selectedGame;
        TotalDeaths = totalDeaths;

        Presentation = presentation;
    }

    /// <summary>
    /// Gets the snapshot schema version.
    /// </summary>
    public int SchemaVersion { get; }

    /// <summary>
    /// Gets the non-negative monotonically increasing snapshot sequence number.
    /// </summary>
    public long SequenceNumber { get; }

    /// <summary>
    /// Gets the UTC time at which this snapshot was generated.
    /// </summary>
    public DateTimeOffset GeneratedAtUtc { get; }

    /// <summary>
    /// Gets selected-game metadata, or <see langword="null"/> before selection.
    /// </summary>
    public OverlayGameMetadata? SelectedGame { get; }

    /// <summary>
    /// Gets the typed Total Deaths display value.
    /// </summary>
    public TotalDeathsDisplayValue TotalDeaths { get; }


    /// <summary>
    /// Gets the secret-free, validated presentation choices for this snapshot.
    /// </summary>
    public OverlayPresentationConfiguration Presentation { get; }

    private static void ValidateSelectionAndDisplay(
        OverlayGameMetadata? selectedGame,
        TotalDeathsDisplayValue totalDeaths)
    {
        if (selectedGame is null)
        {
            if (totalDeaths.Source != TotalDeathsDisplaySource.Unavailable ||
                totalDeaths.GameId is not null ||
                totalDeaths.Value is not null)
            {
                throw new ArgumentException(
                    "An overlay snapshot without a selected game must have unavailable Total Deaths.",
                    nameof(totalDeaths));
            }

            return;
        }

        GameDefinition definition = GameCatalog.GetRequired(selectedGame.GameId);
        if (!definition.IsSelectable)
        {
            throw new ArgumentException("A disabled SOON game cannot be assigned an overlay state.", nameof(selectedGame));
        }

        ValidateTotalDeathsDisplay(definition, totalDeaths);

    }

    private static void ValidateTotalDeathsDisplay(
        GameDefinition selectedDefinition,
        TotalDeathsDisplayValue totalDeaths)
    {
        switch (totalDeaths.Source)
        {
            case TotalDeathsDisplaySource.PersistentPlugin:
                if (selectedDefinition.TrackingMode != GameTrackingMode.PersistentPlugin || totalDeaths.GameId != selectedDefinition.Id || totalDeaths.Value is null or < 0)
                    throw new ArgumentException("Persistent plugin totals require the selected plugin-tracked game.", nameof(totalDeaths));
                return;
            case TotalDeathsDisplaySource.Unavailable:
                if (totalDeaths.GameId != selectedDefinition.Id ||
                    totalDeaths.Value is < 0 ||
                    (selectedDefinition.Id != GameId.EldenRing && totalDeaths.Value is not null && totalDeaths.Value != 0))
                {
                    throw new ArgumentException(
                        "Unavailable Total Deaths for a selected game must use its numeric placeholder.",
                        nameof(totalDeaths));
                }

                return;

            case TotalDeathsDisplaySource.Manual:
                if (selectedDefinition.Id != GameId.DemonsSouls ||
                    totalDeaths.GameId != selectedDefinition.Id ||
                    totalDeaths.Value is null ||
                    totalDeaths.Value < 0)
                {
                    throw new ArgumentException(
                        "Manual Total Deaths must match the selected manual profile.",
                        nameof(totalDeaths));
                }

                return;

            case TotalDeathsDisplaySource.GameLifetimeReader:
                if (selectedDefinition.TrackingMode != GameTrackingMode.GameLifetimeReadOnly ||
                    totalDeaths.GameId != selectedDefinition.Id ||
                    totalDeaths.Value is null ||
                    totalDeaths.Value < 0)
                {
                    throw new ArgumentException(
                        "Reader Total Deaths must match the selected automatic game.",
                        nameof(totalDeaths));
                }

                return;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(totalDeaths),
                    totalDeaths.Source,
                    "The Total Deaths display source is not supported.");
        }
    }

}
