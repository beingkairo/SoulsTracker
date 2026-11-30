using System.Collections;
using Soulstracker.Silksong;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongDeathObservationTests
{
    [Fact]
    public void ObservesAcceptedTransitionOnFirstExecutionOnly()
    {
        bool dead = false;
        int notifications = 0;
        var observed = new DeathObservation(Death().GetEnumerator(), () => dead, () => notifications++);

        Assert.Equal(0, notifications);
        Assert.True(observed.MoveNext());
        Assert.Equal(1, notifications);
        Assert.Equal("first", observed.Current);
        Assert.True(observed.MoveNext());
        Assert.Equal("second", observed.Current);
        Assert.False(observed.MoveNext());
        Assert.Equal(1, notifications);

        IEnumerable Death()
        {
            dead = true;
            yield return "first";
            yield return "second";
        }
    }

    [Fact]
    public void RejectedDuplicateDoesNotNotify()
    {
        int notifications = 0;
        var observed = new DeathObservation(Array.Empty<object>().GetEnumerator(), () => true, () => notifications++);

        Assert.False(observed.MoveNext());
        Assert.Equal(0, notifications);
    }

    [Fact]
    public void DisposeForwardsToGameIteratorWithoutObservingItsCleanup()
    {
        bool disposed = false;
        int notifications = 0;
        using (var observed = new DeathObservation(Sequence().GetEnumerator(), () => false, () => notifications++))
            Assert.True(observed.MoveNext());

        Assert.True(disposed);
        Assert.Equal(0, notifications);

        IEnumerable Sequence()
        {
            try { yield return null!; }
            finally { disposed = true; }
        }
    }
}
