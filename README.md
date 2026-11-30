# SoulsTracker

A simple death counter for supported games.

[Download the latest release](https://github.com/beingkairo/SoulsTracker/releases/latest).

## Compatible games

- Demon's Souls
- Dark Souls Remastered
- Dark Souls II: Scholar of the First Sin
- Dark Souls III
- Bloodborne
- Sekiro: Shadows Die Twice
- Elden Ring
- Black Myth: Wukong
- Lies of P
- Hollow Knight
- Hollow Knight: Silksong

## Features

- Track total deaths across supported games
- Hosted Death Counter Overlay
- Overlay customization and preview
- TXT export
- Global hotkeys

Hollow Knight uses the included persistent death tracking plugin and the [Hollow Knight Modding API](https://github.com/hk-modding/api). Select Hollow Knight, choose the game folder and click **Install Death Tracking**. Counts continue while SoulsTracker is closed and are separated by save. Windows profiles cover 1.5.78.11833 with official API v77 and the verified Steam 1.5.12620 build with a pinned source build of API 78 from upstream PR #164. API 78 remains unreleased and requires live gameplay validation before release. See [Hollow Knight tracking](docs/HOLLOW-KNIGHT.md) for installation, limitations and uninstallation.

Silksong supports Windows Steam version 1.0.30000 (build 22479045). Install BepInExPack for Silksong 1.0.3 separately; SoulsTracker discovers the game and installs its own tracking plugin. See [Silksong tracking](docs/SILKSONG.md) for setup and recovery.

## Getting started

1. Install and open SoulsTracker.
2. Select your game and choose a save or character if prompted.
3. Start playing.
4. If you're streaming, enable hosted Overlay in the Overlay tab, then copy your URL there. New installations start with hosted publication off.

See the [getting-started guide](docs/RELEASE-GETTING-STARTED.md) for additional setup.

Minimize the window to keep tracking from the Windows notification area. In Settings,
enable **Minimize to tray on close** if you also want Close to keep tracking there.
Otherwise Close exits the app.
Click the SoulsTracker icon or choose **Open SoulsTracker** from its menu to restore
the window. Choose **Exit** in that menu to stop
tracking and quit. You can reach notification-area icons with Win+B, then use
the arrow keys and Enter or Space to open the icon and its menu.
