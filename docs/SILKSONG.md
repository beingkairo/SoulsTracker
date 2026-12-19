# Silksong death tracking

Silksong tracking targets these Windows Steam builds:

- 1.0.30000 (Steam build 22479045)
- 1.1.33404 (Steam build 27374781, Sea of Sorrow)

Select **Hollow Knight: Silksong** in the tracker. The app looks in Steam's
library folders. Use **Choose Directory** if Steam discovery does not find
the right folder. Install the complete Steam build; mixing files from the two
builds is unsupported. Both builds use the same SoulsTracker tracking plugin.

Close Silksong and choose **Install Death Tracking**. SoulsTracker reuses a
compatible BepInEx installation or downloads the pinned BepInExPack for
Silksong 1.0.3 directly from Thunderstore and installs the required Windows
files and tracking plugin. Initial setup on a vanilla installation requires
an internet connection. Existing incompatible, incomplete, disabled, or
alternate loader files are preserved; restore a compatible setup or select a
clean supported installation. Open a save to start tracking. Deaths before setup
are not imported. Tracking continues while the desktop app is closed.

If setup is interrupted, close Silksong and select **Install Death Tracking**
again to finish. SoulsTracker verifies pending files before resuming and
never replaces conflicting files. A verified local download may be reused
for later setup without an internet connection. If you resume a verified
v2.3.0 setup, finish the pending setup first, then update tracking before
launching Silksong.

## Updating existing tracking

Updating the SoulsTracker app does not replace the plugin in the game folder.
On either Steam build, update an existing v2.3.0 tracking installation as follows:

1. Install the updated SoulsTracker desktop app.
2. Close Silksong. In SoulsTracker, select **Hollow Knight: Silksong** and refresh the original game folder.
3. Choose **Uninstall Death Tracking**.
4. Choose **Install Death Tracking** in the same folder under the same Windows user.
5. Restart Silksong and reopen your existing tracked save.

Do not uninstall the desktop app or delete your tracking records. Reinstalling
only Death Tracking in the same folder retains your tracking identity, totals,
and manual additions.

## Tracking and saved totals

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

**Uninstall Death Tracking** removes only the registered SoulsTracker plugin
and retains all totals and manual additions. Reinstall in the same game directory under the same
Windows user to recover that installation identity. Keep the matching
registration under `%LOCALAPPDATA%\SoulsTracker\SilksongInstallations`
with your record backups. A moved or copied game directory is treated as a
separate installation; a copied plugin does not activate there. SoulsTracker
will not remove an unregistered or copied plugin folder.
With the game closed, move any copied `BepInEx/plugins/SoulsTracker.Silksong`
folder out of the new game directory before installing tracking there.
