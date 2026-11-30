# Silksong death tracking

SoulsTracker supports the Windows Steam edition of Hollow Knight: Silksong
1.0.30000 (Steam build 22479045). Select **Hollow Knight: Silksong** in the
tracker. The app looks in Steam's library folders. Use **Choose Directory**
if Steam discovery does not find the right folder.

Install BepInExPack for Silksong 1.0.3 from its publisher, close the game,
then refresh the selected folder and choose **Install Death Tracking**.
SoulsTracker installs its own plugin only. It does not install or remove
BepInEx, adjust Steam settings, or replace game files. Open a save to start
tracking. Deaths before the plugin was installed are not imported. The
plugin continues to record while the desktop app is closed.

The count includes accepted lethal player deaths. Nonfatal damage,
ordinary hazard recovery, and nonlethal memory failures do not count.
Use the missed-death buttons or global hotkeys to add or remove manual
additions for the current tracked run. The tracker, local and hosted
overlays, and text exports use the same effective total.

A tracked save carries its own run ID. The total is stored separately under
`%LOCALAPPDATA%\SoulsTracker\SilksongRecords`. A marked save restored in the
same slot uses its existing tracked total rather than rewinding it to the
save's restore point. If a marked save's record is missing or an older
unmarked copy cannot be identified, tracking is unavailable. Restore the
matching local records from backup; do not overwrite them with a new zero.
Save normally after first opening a tracked run. Until a native save
persists the run ID, closing the game can leave a total that cannot be
matched to the unmarked save. The offline total confirms the tracker
record was written, not that the game saved. After an unexpected game
exit, reopen the tracked save to show its verified total again.

Uninstalling removes only the SoulsTracker plugin and retains all totals
and manual additions. Reinstall in the same game directory under the same
Windows user to recover that installation identity. Keep the matching
registration under `%LOCALAPPDATA%\SoulsTracker\SilksongInstallations`
with your record backups. A moved or copied game directory is treated as a
separate installation; a copied plugin does not activate there.
With the game closed, move any copied `BepInEx/plugins/SoulsTracker.Silksong`
folder out of the new game directory before installing tracking there.
