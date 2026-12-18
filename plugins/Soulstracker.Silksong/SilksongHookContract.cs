using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Soulstracker.DeathTracking;

namespace Soulstracker.Silksong;

internal enum SilksongHook { Observe, Selection, NativeLoad, Loaded, NewGame, SaveSnapshot, PrepareSave }

/// <summary>Resolves the entire native contract before registering patches.</summary>
internal sealed class SilksongHookContract
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    private static readonly string[] DeathNames = ["Normal", "Frost", "Salt"];
    private static readonly int[] DeathValues = [0, 1, 2];
    private readonly (MethodInfo Target, SilksongHook Hook)[] targets;
    internal FieldInfo HeroState { get; }
    internal FieldInfo Dead { get; }
    private MethodInfo IsMemory { get; }

    private SilksongHookContract(FieldInfo heroState, FieldInfo dead, MethodInfo isMemory, (MethodInfo, SilksongHook)[] targets)
    {
        HeroState = heroState;
        Dead = dead;
        IsMemory = isMemory;
        this.targets = targets;
    }

    internal static SilksongHookContract Resolve(SilksongDeathSignature signature, Type hero, Type heroState, Type manager,
        Type saveSlot, Type restoreButton, Type eventData, Type save, Type restore)
    {
        Type deathArgument = signature switch
        {
            SilksongDeathSignature.Legacy => typeof(bool),
            SilksongDeathSignature.Typed => DeathTypes(hero),
            _ => throw new NotSupportedException("Unknown Silksong death signature."),
        };
        Type noResult = typeof(void);
        Type boolean = typeof(bool);
        Type slot = typeof(int);
        Type completed = typeof(Action<bool>);
        return new SilksongHookContract(Field(hero, "cState", heroState), Field(heroState, "dead", boolean), Method(manager, "IsMemoryScene", boolean),
        [
            (Method(hero, "Die", typeof(IEnumerator), boolean, deathArgument), SilksongHook.Observe),
            (Method(manager, "LoadGame", noResult, slot, completed), SilksongHook.Selection),
            (Method(manager, "LoadGameFromUI", noResult, slot, save), SilksongHook.Selection),
            // Both synchronous menu entries can precede a later rejection or deferred slot write.
            (Method(saveSlot, "OnSubmit", noResult, eventData), SilksongHook.Selection),
            (Method(restoreButton, "RestoreSaveConfirmYes", noResult), SilksongHook.Selection),
            (Method(saveSlot, "OverrideSaveData", noResult, restore), SilksongHook.Selection),
            (Method(manager, "ClearSaveFile", noResult, slot, completed), SilksongHook.Selection),
            (Method(manager, "SetLoadedGameData", noResult, typeof(string), slot), SilksongHook.NativeLoad),
            (Method(manager, "SetLoadedGameData", noResult, save, slot), SilksongHook.Loaded),
            (Method(manager, "StartNewGame", noResult, boolean, boolean), SilksongHook.NewGame),
            (Method(manager, "GetSaveGameData", save, slot), SilksongHook.SaveSnapshot),
            (Method(manager, "PreparePlayerDataForSave", noResult, slot), SilksongHook.PrepareSave),
        ]);
    }

    internal void Register(Action<MethodInfo, SilksongHook> patch, Action rollback)
    {
        try
        {
            foreach ((MethodInfo target, SilksongHook hook) in targets) patch(target, hook);
        }
        catch (Exception failure)
        {
            try { rollback(); }
            catch (Exception cleanup) { throw new AggregateException("Silksong hook registration and rollback failed.", failure, cleanup); }
            throw;
        }
    }

    internal bool OutsideMemory(object manager) => IsMemory.Invoke(manager, null) is false;

    internal static IEnumerator? ObserveDeath(IEnumerator? original, bool nonLethal, Func<bool?> isDead, Action count) =>
        original is null || nonLethal ? original : new DeathObservation(original, isDead, count);

    internal static bool AppliedLoad(bool ranOriginal, int requestedSlot, int appliedSlot, object? player, object? scene,
        object? appliedPlayer, object? appliedScene) =>
        ranOriginal && requestedSlot is >= 1 and <= 4 && appliedSlot == requestedSlot &&
        player is not null && scene is not null && ReferenceEquals(player, appliedPlayer) && ReferenceEquals(scene, appliedScene);

    internal static bool AppliedNewGame(bool ranOriginal, int slot, object? player) =>
        ranOriginal && slot is >= 1 and <= 4 && player is not null;

    private static Type DeathTypes(Type hero)
    {
        Type? type = hero.GetNestedType("DeathTypes", BindingFlags.Public | BindingFlags.NonPublic);
        if (type is null || !type.IsEnum || Enum.GetUnderlyingType(type) != typeof(int) ||
            !Enum.GetNames(type).SequenceEqual(DeathNames) ||
            !Enum.GetValues(type).Cast<object>().Select(value => Convert.ToInt32(value, CultureInfo.InvariantCulture)).SequenceEqual(DeathValues))
            throw new MissingMemberException(hero.FullName, "DeathTypes");
        return type;
    }

    private static FieldInfo Field(Type type, string name, Type fieldType)
    {
        FieldInfo? field = type.GetField(name, Declared);
        if (field is null || field.IsStatic || field.FieldType != fieldType) throw new MissingFieldException(type.FullName, name);
        return field;
    }

    private static MethodInfo Method(Type type, string name, Type result, params Type[] arguments)
    {
        MethodInfo[] matches = type.GetMethods(Declared).Where(method => method.Name == name &&
            method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(arguments)).ToArray();
        if (matches.Length > 1) throw new AmbiguousMatchException(type.FullName + "." + name);
        if (matches.Length != 1 || matches[0].IsStatic || matches[0].IsGenericMethod || matches[0].IsAbstract || matches[0].ReturnType != result)
            throw new MissingMethodException(type.FullName, name);
        return matches[0];
    }
}

internal static class SilksongOwnedStartup
{
    // Call only after the plugin installation ID and game directory binding have been validated.
    internal static (FileStream Lease, RecordStore Store) Initialize(string records, Guid installation, int pid, long started,
        Action validateAndRegister)
    {
        string leasePath = Path.Combine(records, "writer.lock");
        SilksongCompatibility.RequireUnlinked(leasePath);
        Directory.CreateDirectory(records);
        var writer = new FileStream(leasePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var store = new RecordStore(records, DeathRecordGame.Silksong);
            SilksongCompatibility.RequireUnlinked(Path.Combine(records, "tracking.status"));
            store.WriteSilksongStatus(installation, pid, started, null);
            validateAndRegister();
            return (writer, store);
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }
}
