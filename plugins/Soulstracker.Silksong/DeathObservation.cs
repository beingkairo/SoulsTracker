using System;
using System.Collections;

namespace Soulstracker.Silksong;

/// <summary>Observes an accepted death without changing the game's coroutine.</summary>
internal sealed class DeathObservation(IEnumerator game, Func<bool?> isDead, Action accepted) : IEnumerator, IDisposable
{
    private bool first = true;

    public object Current => game.Current;

    public bool MoveNext()
    {
        if (!first) return game.MoveNext();
        first = false;
        bool? wasDead = isDead();
        bool yielded = game.MoveNext();
        if (yielded && wasDead == false && isDead() == true) accepted();
        return yielded;
    }

    public void Reset()
    {
        game.Reset();
        first = true;
    }

    public void Dispose() => (game as IDisposable)?.Dispose();
}
