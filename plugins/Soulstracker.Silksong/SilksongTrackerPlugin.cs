using System;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using HarmonyLib;
using Soulstracker.DeathTracking;
using UnityEngine.SceneManagement;

namespace Soulstracker.Silksong;

[BepInPlugin(PluginId, "SoulsTracker Silksong", "2.3.0")]
[BepInProcess("Hollow Knight Silksong.exe")]
[SuppressMessage("Design", "CA1001", Justification = "Unity owns the component and invokes OnDestroy to release its resources.")]
public sealed class SilksongTrackerPlugin : BaseUnityPlugin
{
    internal const string PluginId = "com.soulstracker.silksong";
    private static SilksongTrackerPlugin? instance;
    [ThreadStatic]
    private static (string Json, int Slot)? nativeLoad;
    private readonly object gate = new();
    private SilksongHookContract contract = null!;
    private Harmony? patches;
    private bool sceneSubscribed;
    private SilksongRunTracking tracking = null!;
    private RecordStore store = null!;
    private Guid installation;
    private Guid run;
    private int slot;
    private PlayerData? newRunPlayer;

    private int pid;
    private long started;
    private DateTime nextHeartbeat;
    private FileStream? lease;

    private void Awake()
    {
        try
        {
            if (instance is not null) throw new InvalidOperationException("Silksong tracking is already initialized.");
            using var process = Process.GetCurrentProcess();
            string executable = process.MainModule?.FileName ?? throw new IOException("Silksong executable path unavailable.");
            if (!string.Equals(Path.GetFileName(executable), SilksongCompatibility.Executable, StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("Unsupported Silksong executable path.");
            SilksongCompatibility.RequireUnlinked(executable);
            string gameDirectory = Path.GetDirectoryName(executable)!;
            string pluginPath = typeof(SilksongTrackerPlugin).Assembly.Location;
            string pluginDirectory = Path.Combine(gameDirectory, "BepInEx", "plugins", "SoulsTracker.Silksong");
            if (!string.Equals(pluginPath, Path.Combine(pluginDirectory, "Soulstracker.Silksong.dll"), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Silksong tracking is not loaded from its installation directory.");
            SilksongCompatibility.RequireUnlinked(pluginPath);
            string idPath = Path.Combine(pluginDirectory, "installation.id");
            SilksongCompatibility.RequireUnlinked(idPath);
            if (new FileInfo(idPath).Length > 64 || !Guid.TryParseExact(File.ReadAllText(idPath).Trim(), "D", out installation) || installation == Guid.Empty)
                throw new IOException("Invalid tracking installation identity.");
            InstallationIdentityPath.RequireCompletedSetup(gameDirectory);
            string binding = InstallationIdentityPath.ForDirectory(InstallationIdentityPath.DefaultRoot, gameDirectory);
            SilksongCompatibility.RequireUnlinked(binding);
            if (new FileInfo(binding).Length != 36 || File.ReadAllText(binding) != installation.ToString("D"))
                throw new IOException("Silksong tracking is not registered for this game directory.");
            pid = process.Id;
            started = process.StartTime.ToUniversalTime().Ticks;

            string records = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SoulsTracker", "SilksongRecords", installation.ToString("D"));
            string? version = null;
            (lease, store) = SilksongOwnedStartup.Initialize(records, installation, pid, started,
                () => version = ValidateAndRegister(executable));
            tracking = new SilksongRunTracking(store, installation);
            SceneManager.activeSceneChanged += SceneChanged;
            sceneSubscribed = true;
            // Patch callbacks remain inert until startup has completed.
            instance = this;
            Logger.LogInfo("Silksong tracking initialized for " + version + ".");
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            ShutDown();
        }
    }

    // Keep game and patch type resolution out of the ownership and receipt-invalidation path.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private string ValidateAndRegister(string executable)
    {
        if (typeof(BaseUnityPlugin).Assembly.GetName().Version != new Version(5, 4, 23, 4))
            throw new NotSupportedException("Unsupported Silksong BepInEx version.");
        Assembly game = typeof(HeroController).Assembly;
        string version = typeof(Constants).GetField("GAME_VERSION", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            ?.GetRawConstantValue() as string ?? throw new NotSupportedException("Silksong version is unavailable.");
        SilksongCompatibility profile = SilksongCompatibility.Inspect(executable, version)
            ?? throw new NotSupportedException("Unsupported Silksong game binaries.");
        // BepInEx can load the assembly from bytes. Check the loaded module as well as the on-disk files.
        if (game.ManifestModule.ModuleVersionId != profile.ModuleId)
            throw new NotSupportedException("The loaded Silksong module does not match the qualified game files.");
        contract = SilksongHookContract.Resolve(profile.DeathSignature, typeof(HeroController),
            game.GetType("HeroControllerStates", throwOnError: true)!, typeof(GameManager),
            game.GetType("UnityEngine.UI.SaveSlotButton", throwOnError: true)!,
            game.GetType("UnityEngine.UI.RestoreSaveButton", throwOnError: true)!,
            Type.GetType("UnityEngine.EventSystems.BaseEventData, UnityEngine.UI", throwOnError: true)!,
            typeof(SaveGameData), typeof(RestorePointData));
        patches = new Harmony(PluginId);
        contract.Register(Patch, Unpatch);
        return profile.Version;
    }

    private void Patch(MethodInfo target, SilksongHook hook)
    {
        (string? Prefix, string? Postfix, string? Finalizer) callbacks = hook switch
        {
            SilksongHook.Observe => (null, nameof(Observe), null),
            SilksongHook.Selection => (nameof(StartingSelection), null, null),
            SilksongHook.NativeLoad => (nameof(BeginNativeLoad), null, nameof(EndNativeLoad)),
            SilksongHook.Loaded => (nameof(StartingSelection), nameof(Loaded), null),
            SilksongHook.NewGame => (nameof(StartingSelection), nameof(NewGame), null),
            SilksongHook.SaveSnapshot => (null, nameof(PrepareSaveData), null),
            SilksongHook.PrepareSave => (null, nameof(PrepareGameSave), null),
            _ => throw new ArgumentOutOfRangeException(nameof(hook)),
        };
        patches!.Patch(target, prefix: Callback(callbacks.Prefix), postfix: Callback(callbacks.Postfix), finalizer: Callback(callbacks.Finalizer));
        static HarmonyMethod? Callback(string? name) => name is null ? null : new HarmonyMethod(typeof(SilksongTrackerPlugin), name);
    }

    private static void Observe(object __instance, bool __0, ref IEnumerator? __result)
    {
        var plugin = instance;
        if (plugin is null) return;
        __result = SilksongHookContract.ObserveDeath(__result, __0, () => plugin.IsDead(__instance), plugin.Count);
    }

    private bool? IsDead(object hero)
    {
        try { return contract.Dead.GetValue(contract.HeroState.GetValue(hero)) as bool?; }
        catch (Exception error) { Logger.LogError(error); return null; }
    }

    private void Count() => Guard(() =>
    {
        if (instance == this && GameManager.instance is { } game && game.profileID == slot && contract.OutsideMemory(game))
        {
            tracking.AcceptedDeath();
            Publish();
        }
    });

    private static void BeginNativeLoad(string __0, int __1, out (string Json, int Slot)? __state)
    {
        __state = nativeLoad;
        if (instance is null) return;
        StartingSelection();
        nativeLoad = (__0, __1);
    }

    private static void EndNativeLoad((string Json, int Slot)? __state) => nativeLoad = __state;

    private static void StartingSelection() => instance?.Guard(() => instance?.CloseForSelection());

    private static void Loaded(GameManager __instance, SaveGameData? __0, int __1, bool __runOriginal)
    {
        var plugin = instance;
        if (plugin is null || __0 is null || __0.sceneData is not { } scene ||
            !SilksongHookContract.AppliedLoad(__runOriginal, __1, __instance.profileID, __0.playerData, scene,
                __instance.playerData, __instance.sceneData)) return;
        plugin.Guard(() => plugin.Open(scene, __1, null, nativeLoad is { } load && load.Slot == __1 ? load.Json : null));
    }

    private static void NewGame(GameManager __instance, bool __runOriginal)
    {
        var plugin = instance;
        if (plugin is null) return;
        int selectedSlot = __instance.profileID;
        // StartNewGame installs PlayerData synchronously; it can defer resetting SceneData.
        if (__instance.playerData is not { } player ||
            !SilksongHookContract.AppliedNewGame(__runOriginal, selectedSlot, player)) return;
        plugin.Guard(() => plugin.Open(null, selectedSlot, player));
    }

    private static void PrepareSaveData(SaveGameData __result, int __0) => instance?.Guard(() => instance?.ReapplyNewRunMarker(__result.playerData, __result.sceneData, __0));

    private static void PrepareGameSave(GameManager __instance, int __0) => instance?.Guard(() => instance?.ReapplyNewRunMarker(__instance.playerData, __instance.sceneData, __0));

    private void Open(SceneData? data, int selectedSlot, PlayerData? startingPlayer, string? nativeJson = null)
    {
        CloseForSelection();
        if (selectedSlot is < 1 or > 4 || (data is null && startingPlayer is null)) return;
        bool startingNew = startingPlayer is not null;
        Guid id = Guid.Empty;
        bool needsMarker = false;
        tracking.Open(selectedSlot, () =>
        {
            Guid? existing = startingNew ? null : ReadMarker(data!);
            needsMarker = existing is null;
            string? fingerprint = !startingNew && needsMarker && nativeJson is not null ? Fingerprint(nativeJson) : null;
            (Guid resolved, bool enroll) = tracking.Resolve(existing, selectedSlot, startingNew, fingerprint);
            id = resolved;
            return (id, enroll);
        });
        if (needsMarker && !startingNew) WriteMarker(data!, id);
        else if (nativeJson is not null) tracking.ConfirmEnrollment(selectedSlot, id);
        run = id;
        slot = selectedSlot;
        newRunPlayer = startingPlayer;
        Publish();
    }

    private static string Fingerprint(string nativeJson)
    {
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(nativeJson))).Replace("-", "");
    }

    private void ReapplyNewRunMarker(PlayerData player, SceneData data, int savingSlot)
    {
        // StartNewGame can precede the scene-data reset. Mark only snapshots of its new PlayerData.
        if (newRunPlayer is not null && slot == savingSlot && ReferenceEquals(newRunPlayer, player) && ReadMarker(data) != run)
            WriteMarker(data, run);
    }

    private static Guid? ReadMarker(SceneData scene) => SaveRunIdentity.Read(
        key => scene.PersistentInts.TryGetValue(SaveRunIdentity.Scene, key, out var entry) ? entry.Value : null);

    private static void WriteMarker(SceneData scene, Guid id) => SaveRunIdentity.Write(id, (key, value) =>
        scene.PersistentInts.SetValue(new PersistentItemData<int> { ID = key, SceneName = SaveRunIdentity.Scene, Value = value }));

    private void SceneChanged(Scene previous, Scene current)
    {
        if (instance == this && current.name is ("Quit_To_Menu" or "Menu_Title" or "PermaDeath")) Guard(Close);
    }

    private void Update()
    {
        if (instance != this || DateTime.UtcNow < nextHeartbeat) return;
        nextHeartbeat = DateTime.UtcNow.AddSeconds(2);
        Guard(() => { tracking.Flush(); Publish(); });
    }

    private void Close()
    {
        bool hadRun = slot != 0;
        slot = 0;
        newRunPlayer = null;
        if (hadRun) tracking.BeginSelection();
        bool published = false;
        try { Publish(); published = true; }
        finally { tracking.Close(retainForShutdown: hadRun && published); }
    }

    private void CloseForSelection()
    {
        try { Close(); }
        finally { tracking.BeginSelection(); }
    }

    private void Publish() => store.WriteSilksongStatus(installation, pid, started, slot != 0 ? tracking.PublishedRecord : null);

    private void Guard(Action operation)
    {
        lock (gate)
        {
            try { operation(); }
            catch (Exception error)
            {
                Logger.LogError(error);
                try { store.WriteSilksongStatus(installation, pid, started, null); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void OnApplicationQuit() => ShutDown();
    private void OnDestroy() => ShutDown();

    private void ShutDown()
    {
        bool wasActive = instance == this;
        if (wasActive) instance = null;
        try
        {
            if (sceneSubscribed)
            {
                SceneManager.activeSceneChanged -= SceneChanged;
                sceneSubscribed = false;
            }
            Unpatch();
            if (wasActive)
                Guard(() =>
                {
                    Close();
                    tracking.PublishShutdown(pid, started);
                });
        }
        catch (Exception error) { Logger.LogError(error); }
        finally
        {
            lease?.Dispose();
            lease = null;
        }
    }

    private void Unpatch()
    {
        patches?.UnpatchSelf();
        patches = null;
    }
}
