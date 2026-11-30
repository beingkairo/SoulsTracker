namespace SoulsTracker.Domain;

/// <summary>Local installation selection and per-run additions for Silksong.</summary>
public sealed record SilksongConfiguration(string? GameDirectory = null, Guid? InstallationId = null)
{
    public static SilksongConfiguration Default { get; } = new();
    public HollowKnightDeathAdjustments DeathAdjustments { get; init; } = HollowKnightDeathAdjustments.Empty;
}
