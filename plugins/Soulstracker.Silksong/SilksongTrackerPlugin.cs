using System;
using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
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
    private const string GameVersion = "1.0.30000";
    private static SilksongTrackerPlugin? instance;
    [ThreadStatic]
    private static (string Json, int Slot)? nativeLoad;
    private readonly object gate = new();
    private FieldInfo heroState = null!;
    private FieldInfo deadState = null!;
    private MethodInfo isMemory = null!;
    private Harmony? patches;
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
            if (!Equals(AccessTools.Field(typeof(Constants), "GAME_VERSION")?.GetRawConstantValue(), GameVersion) ||
                typeof(BaseUnityPlugin).Assembly.GetName().Version != new Version(5, 4, 23, 4))
                throw new NotSupportedException("Unsupported Silksong or BepInEx version.");
            string directory = Path.GetDirectoryName(typeof(SilksongTrackerPlugin).Assembly.Location)!;
            string idPath = Path.Combine(directory, "installation.id");
            RequireUnlinked(idPath);
            if (new FileInfo(idPath).Length > 64 || !Guid.TryParseExact(File.ReadAllText(idPath).Trim(), "D", out installation) || installation == Guid.Empty)
                throw new IOException("Invalid tracking installation identity.");
            using (Process process = Process.GetCurrentProcess())
            {
                string gameDirectory = Path.GetDirectoryName(process.MainModule?.FileName)
                    ?? throw new IOException("Silksong executable path unavailable.");
                InstallationIdentityPath.RequireCompletedSetup(gameDirectory);
                string binding = InstallationIdentityPath.ForDirectory(InstallationIdentityPath.DefaultRoot, gameDirectory);
                RequireUnlinked(binding);
                if (new FileInfo(binding).Length != 36 || File.ReadAllText(binding) != installation.ToString("D"))
                    throw new IOException("Silksong tracking is not registered for this game directory.");
                pid = process.Id;
                started = process.StartTime.ToUniversalTime().Ticks;
            }
            string records = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SoulsTracker", "SilksongRecords", installation.ToString("D"));
            string leasePath = Path.Combine(records, "writer.lock");
            RequireUnlinked(leasePath);
            Directory.CreateDirectory(records);
            lease = new FileStream(leasePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            store = new RecordStore(records, DeathRecordGame.Silksong);
            tracking = new SilksongRunTracking(store, installation);
            heroState = AccessTools.Field(typeof(HeroController), "cState");
            deadState = AccessTools.Field(heroState.FieldType, "dead");
            isMemory = AccessTools.Method(typeof(GameManager), "IsMemoryScene", Type.EmptyTypes);
            if (deadState is null || isMemory is null) throw new MissingMemberException("Silksong death state is unavailable.");
            Publish();
            instance = this;
            patches = new Harmony(PluginId);
            Patch(typeof(HeroController), "Die", [typeof(bool), typeof(bool)], postfix: nameof(Observe));
            Patch(typeof(GameManager), "LoadGame", [typeof(int), typeof(Action<bool>)], prefix: nameof(StartingSelection));
            Patch(typeof(GameManager), "LoadGameFromUI", [typeof(int), typeof(SaveGameData)], prefix: nameof(StartingSelection));
            // The slot menu can reject a corrupt save or replace/delete a slot without loading it.
            Type saveSlotButton = typeof(GameManager).Assembly.GetType("UnityEngine.UI.SaveSlotButton", throwOnError: true)!;
            Type baseEventData = AccessTools.TypeByName("UnityEngine.EventSystems.BaseEventData")
                ?? throw new MissingMemberException("Silksong save-menu event data is unavailable.");
            Patch(saveSlotButton, "OnSubmit", [baseEventData], prefix: nameof(StartingSelection));
            // Confirmation yields for the menu fade before the slot write is attempted.
            Type restoreButton = typeof(GameManager).Assembly.GetType("UnityEngine.UI.RestoreSaveButton", throwOnError: true)!;
            Patch(restoreButton, "RestoreSaveConfirmYes", Type.EmptyTypes, prefix: nameof(StartingSelection));
            Patch(saveSlotButton, "OverrideSaveData", [typeof(RestorePointData)], prefix: nameof(StartingSelection));
            Patch(typeof(GameManager), "ClearSaveFile", [typeof(int), typeof(Action<bool>)], prefix: nameof(StartingSelection));
            Patch(typeof(GameManager), "SetLoadedGameData", [typeof(string), typeof(int)], prefix: nameof(BeginNativeLoad), finalizer: nameof(EndNativeLoad));
            Patch(typeof(GameManager), "SetLoadedGameData", [typeof(SaveGameData), typeof(int)], prefix: nameof(StartingSelection), postfix: nameof(Loaded));
            Patch(typeof(GameManager), "StartNewGame", [typeof(bool), typeof(bool)], prefix: nameof(StartingSelection), postfix: nameof(NewGame));
            Patch(typeof(GameManager), "GetSaveGameData", [typeof(int)], postfix: nameof(PrepareSaveData));
            Patch(typeof(GameManager), "PreparePlayerDataForSave", [typeof(int)], postfix: nameof(PrepareGameSave));
            SceneManager.activeSceneChanged += SceneChanged;
            Logger.LogInfo("Silksong tracking initialized for " + GameVersion + ".");
        }
        catch (Exception error)
        {
            Logger.LogError(error);
            ShutDown();
        }
    }

    private void Patch(Type type, string method, Type[] arguments, string? prefix = null, string? postfix = null, string? finalizer = null)
    {
        var target = AccessTools.DeclaredMethod(type, method, arguments) ?? throw new MissingMethodException(type.Name, method);
        patches!.Patch(target, prefix: prefix is null ? null : new HarmonyMethod(typeof(SilksongTrackerPlugin), prefix),
            postfix: postfix is null ? null : new HarmonyMethod(typeof(SilksongTrackerPlugin), postfix),
            finalizer: finalizer is null ? null : new HarmonyMethod(typeof(SilksongTrackerPlugin), finalizer));
    }

    private static void Observe(object __instance, bool __0, ref IEnumerator __result)
    {
        var plugin = instance;
        if (plugin is null || __0) return;
        __result = new DeathObservation(__result, () => plugin.IsDead(__instance), plugin.Count);
    }

    private bool? IsDead(object hero)
    {
        try { return deadState.GetValue(heroState.GetValue(hero)) as bool?; }
        catch (Exception error) { Logger.LogError(error); return null; }
    }

    private void Count() => Guard(() =>
    {
        if (GameManager.instance is { } game && game.profileID == slot && !Equals(isMemory.Invoke(game, null), true))
        {
            tracking.AcceptedDeath();
            Publish();
        }
    });

    private static void BeginNativeLoad(string __0, int __1, out (string Json, int Slot)? __state)
    {
        StartingSelection();
        __state = nativeLoad;
        nativeLoad = (__0, __1);
    }

    private static void EndNativeLoad((string Json, int Slot)? __state) => nativeLoad = __state;

    private static void StartingSelection() => instance?.Guard(() => instance?.CloseForSelection());

    private static void Loaded(SaveGameData __0, int __1) => instance?.Guard(() =>
        instance?.Open(__0.sceneData, __1, false, nativeLoad is { } load && load.Slot == __1 ? load.Json : null));

    private static void NewGame(GameManager __instance) => instance?.Guard(() => instance?.Open(__instance.sceneData, __instance.profileID, true));

    private static void PrepareSaveData(SaveGameData __result, int __0) => instance?.Guard(() => instance?.ReapplyNewRunMarker(__result.playerData, __result.sceneData, __0));

    private static void PrepareGameSave(GameManager __instance, int __0) => instance?.Guard(() => instance?.ReapplyNewRunMarker(__instance.playerData, __instance.sceneData, __0));

    private void Open(SceneData data, int selectedSlot, bool startingNew, string? nativeJson = null)
    {
        CloseForSelection();
        if (selectedSlot is < 1 or > 4) return;
        Guid id = Guid.Empty;
        bool needsMarker = false;
        tracking.Open(selectedSlot, () =>
        {
            Guid? existing = startingNew ? null : ReadMarker(data);
            needsMarker = existing is null;
            string? fingerprint = !startingNew && needsMarker && nativeJson is not null ? Fingerprint(nativeJson) : null;
            (Guid resolved, bool enroll) = tracking.Resolve(existing, selectedSlot, startingNew, fingerprint);
            id = resolved;
            return (id, enroll);
        });
        if (needsMarker && !startingNew) WriteMarker(data, id);
        else if (nativeJson is not null) tracking.ConfirmEnrollment(selectedSlot, id);
        run = id;
        slot = selectedSlot;
        newRunPlayer = startingNew ? PlayerData.instance : null;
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
        if (current.name is "Quit_To_Menu" or "Menu_Title" or "PermaDeath") Guard(Close);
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
        if (instance == this)
        {
            instance = null;
            SceneManager.activeSceneChanged -= SceneChanged;
            patches?.UnpatchSelf();
            Guard(() =>
            {
                Close();
                tracking.PublishShutdown(pid, started);
            });
        }
        lease?.Dispose();
        lease = null;
    }

    private static void RequireUnlinked(string path)
    {
        for (string? cursor = path; cursor != null; cursor = Path.GetDirectoryName(cursor))
            if ((File.Exists(cursor) || Directory.Exists(cursor)) && (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked tracking paths are unsupported.");
    }
}
