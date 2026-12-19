using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Soulstracker.Silksong;

#pragma warning disable CA1051, CA1822 // The fixtures reproduce reflected instance fields and methods.

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongHookContractTests
{
    [Theory]
    [InlineData(typeof(LegacyHero), false, typeof(bool))]
    [InlineData(typeof(TypedHero), true, typeof(TypedHero.DeathTypes))]
    public void ResolvesAllHooksIncludingTheProfileSpecificDeathOverload(Type hero, bool typed, Type secondArgument)
    {
        var contract = Resolve(hero, typed);
        var targets = new Dictionary<MethodInfo, SilksongHook>();
        contract.Register(targets.Add, () => Assert.Fail("Valid contract rolled back."));

        Assert.Equal(12, targets.Count);
        Assert.Equal(secondArgument, Assert.Single(targets, target => target.Value == SilksongHook.Observe).Key.GetParameters()[1].ParameterType);
        Assert.Equal(SilksongHook.Selection, targets[typeof(SaveSlot).GetMethod(nameof(SaveSlot.OnSubmit))!]);
        Assert.Equal(SilksongHook.Selection, targets[typeof(RestoreButton).GetMethod(nameof(RestoreButton.RestoreSaveConfirmYes))!]);
        Assert.Equal(SilksongHook.NativeLoad, targets[typeof(Manager).GetMethod(nameof(Manager.SetLoadedGameData), [typeof(string), typeof(int)])!]);
        Assert.Equal(SilksongHook.Loaded, targets[typeof(Manager).GetMethod(nameof(Manager.SetLoadedGameData), [typeof(SaveData), typeof(int)])!]);
    }

    [Theory]
    [InlineData(typeof(TypedHero), false, typeof(Manager))]
    [InlineData(typeof(LegacyHero), true, typeof(Manager))]
    [InlineData(typeof(WrongEnumHero), true, typeof(Manager))]
    [InlineData(typeof(WrongDeathReturnHero), false, typeof(Manager))]
    [InlineData(typeof(LegacyHero), false, typeof(ManagerMissingSaveHook))]
    [InlineData(typeof(MissingDeadHero), false, typeof(Manager))]
    public void InvalidContractCannotRegisterAnyHooks(Type hero, bool typed, Type manager)
    {
        int patched = 0;
        Assert.ThrowsAny<MissingMemberException>(() => Resolve(hero, typed, manager).Register((_, _) => patched++, () => { }));
        Assert.Equal(0, patched);
    }

    [Fact]
    public void ParameterIdenticalClrMethodsCannotBeDisambiguatedByReturnType()
    {
        var builder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SilksongAmbiguous"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Fixture").DefineType("AmbiguousHero", TypeAttributes.Public);
        builder.DefineField("cState", typeof(HeroState), FieldAttributes.Public);
        foreach (Type result in new[] { typeof(IEnumerator), typeof(object) })
        {
            var method = builder.DefineMethod("Die", MethodAttributes.Public, result, [typeof(bool), typeof(bool)]);
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
        }
        Assert.Throws<AmbiguousMatchException>(() => Resolve(builder.CreateType()!, false));
    }

    [Fact]
    public void RegistrationFailureRollsBackOwnPartialPatches()
    {
        var own = new List<MethodInfo>();
        var otherMod = new List<MethodInfo> { typeof(LegacyHero).GetMethod(nameof(LegacyHero.Die))! };
        var error = new InvalidOperationException("patch failed after applying");
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => Resolve(typeof(LegacyHero), false).Register((method, _) =>
        {
            own.Add(method);
            if (own.Count == 4) throw error;
        }, own.Clear)));
        Assert.Empty(own);
        Assert.Single(otherMod);
    }

    [Theory]
    [InlineData(TypedHero.DeathTypes.Normal, false, false, 1)]
    [InlineData(TypedHero.DeathTypes.Frost, false, false, 1)]
    [InlineData(TypedHero.DeathTypes.Salt, false, false, 1)]
    [InlineData(TypedHero.DeathTypes.Normal, true, false, 0)]
    [InlineData(TypedHero.DeathTypes.Normal, false, true, 0)]
    public void OnlyLethalTransitionsOutsideMemoryCount(TypedHero.DeathTypes kind, bool nonLethal, bool memory, int expected)
    {
        var hero = new TypedHero();
        var manager = new Manager { InMemory = memory };
        var contract = Resolve(typeof(TypedHero), true);
        int observed = 0;
        IEnumerator Track(IEnumerator death) => SilksongHookContract.ObserveDeath(death, nonLethal,
            () => contract.Dead.GetValue(contract.HeroState.GetValue(hero)) as bool?,
            () => { if (contract.OutsideMemory(manager)) observed++; })!;

        IEnumerator first = Track(hero.Die(nonLethal, kind));
        Assert.Equal(0, observed);
        Assert.True(first.MoveNext());
        Assert.Equal(expected, observed);
        Assert.False(Track(hero.Die(nonLethal, kind)).MoveNext());
        Assert.Equal(expected, observed);
        hero.cState.dead = false; // Independent recovery before the next accepted death.
        Assert.True(Track(hero.Die(nonLethal, kind)).MoveNext());
        Assert.Equal(2 * expected, observed);
    }

    private static SilksongHookContract Resolve(Type hero, bool typed, Type? manager = null) =>
        SilksongHookContract.Resolve(typed ? SilksongDeathSignature.Typed : SilksongDeathSignature.Legacy,
            hero, hero == typeof(MissingDeadHero) ? typeof(MissingDeadState) : typeof(HeroState),
            manager ?? typeof(Manager), typeof(SaveSlot), typeof(RestoreButton), typeof(EventData), typeof(SaveData), typeof(RestoreData));

    [Theory]
    [InlineData(false, 2, true, true, false)] // Suppressed, even when the old state already matches.
    [InlineData(true, 3, true, true, false)]
    [InlineData(true, 2, false, true, false)]
    [InlineData(true, 2, true, false, false)]
    [InlineData(true, 2, true, true, true)]
    public void SyntheticLoadedPostfixRequiresOriginalAndAppliedSlotAndData(bool ranOriginal, int currentSlot,
        bool samePlayer, bool sameScene, bool accepted)
    {
        object player = new();
        object scene = new();
        Assert.Equal(accepted, SilksongHookContract.AppliedLoad(ranOriginal, 2, currentSlot, player, scene,
            samePlayer ? player : new object(), sameScene ? scene : new object()));
    }

    [Theory]
    [InlineData(false, 2, true, false)] // Suppressed with an existing player in a valid slot.
    [InlineData(true, 0, true, false)]
    [InlineData(true, 2, false, false)]
    [InlineData(true, 2, true, true)]
    public void SyntheticNewGamePostfixRequiresOriginalAndUsablePlayerInSlot(bool ranOriginal, int slot,
        bool hasPlayer, bool accepted) =>
        Assert.Equal(accepted, SilksongHookContract.AppliedNewGame(ranOriginal, slot, hasPlayer ? new object() : null));

    public sealed class HeroState { public bool dead; }
    public sealed class MissingDeadState;
    public sealed class LegacyHero
    {
        public HeroState cState = new();
        public IEnumerator Die(bool nonLethal, bool frostDeath) { yield break; }
    }
    public sealed class TypedHero
    {
        public enum DeathTypes { Normal, Frost, Salt }
        public HeroState cState = new();
        public IEnumerator Die(bool nonLethal, DeathTypes deathTypes)
        {
            if (cState.dead) yield break;
            cState.dead = true; // A nonlethal path can also set this field.
            yield return deathTypes;
        }
    }
    public sealed class WrongEnumHero
    {
        public enum DeathTypes { Normal, Frost, Salt = 4 }
        public HeroState cState = new();
        public IEnumerator Die(bool nonLethal, DeathTypes deathTypes) { yield break; }
    }
    public sealed class WrongDeathReturnHero
    {
        public HeroState cState = new();
        public object Die(bool nonLethal, bool frostDeath) => new();
    }
    public sealed class MissingDeadHero
    {
        public MissingDeadState cState = new();
        public IEnumerator Die(bool nonLethal, bool frostDeath) { yield break; }
    }
    public sealed class ManagerMissingSaveHook;
    public sealed class Manager
    {
        public bool InMemory { get; init; }
        public bool IsMemoryScene() => InMemory;
        public void LoadGame(int slot, Action<bool> done) { }
        public void LoadGameFromUI(int slot, SaveData save) { }
        public void ClearSaveFile(int slot, Action<bool> done) { }
        public void SetLoadedGameData(string json, int slot) { }
        public void SetLoadedGameData(SaveData save, int slot) { }
        public void StartNewGame(bool permaDeath, bool skipIntro) { }
        public SaveData GetSaveGameData(int slot) => new();
        public void PreparePlayerDataForSave(int slot) { }
    }
    public sealed class SaveSlot
    {
        public void OnSubmit(EventData data) { }
        public void OverrideSaveData(RestoreData data) { }
    }
    public sealed class RestoreButton { public void RestoreSaveConfirmYes() { } }
    public sealed class EventData;
    public sealed class SaveData;
    public sealed class RestoreData;
}
