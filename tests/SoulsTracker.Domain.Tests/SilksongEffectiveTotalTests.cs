using SoulsTracker.Domain;
using Xunit;

namespace SoulsTracker.Domain.Tests;

public sealed class SilksongEffectiveTotalTests
{
    [Fact]
    public void AppliesOnlySilksongAdjustmentsToTheMatchingRun()
    {
        Guid installation = Guid.NewGuid();
        Guid run = Guid.NewGuid();
        var hollowKnight = new HollowKnightConfiguration("game", installation)
        {
            DeathAdjustments = HollowKnightDeathAdjustments.Empty.Change(installation, run, true).Change(installation, run, true),
        };
        var silksong = new SilksongConfiguration("game", installation)
        {
            DeathAdjustments = HollowKnightDeathAdjustments.Empty.Change(installation, run, true),
        };
        var state = new PersistentTrackerState(1, GameId.Silksong, OverlayConfiguration.Default, hollowKnight: hollowKnight, silksong: silksong);
        var observation = new PersistentPluginObservation(EffectiveDeathTotalResult.SilksongSourceIdentityFor(silksong), run, 1, 4, 5, DateTimeOffset.UtcNow);

        Assert.Equal(5, EffectiveDeathTotalResult.Resolve(state, null, observation).EffectiveDisplayedTotal);
        var foreign = observation with { SourceIdentity = EffectiveDeathTotalResult.HollowKnightSourceIdentityFor(hollowKnight) };
        Assert.Equal(EffectiveDeathTotalStatus.SourceMismatch, EffectiveDeathTotalResult.Resolve(state, null, foreign).Status);
    }
}
