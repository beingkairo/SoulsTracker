# Development runs

Source builds normally use the same local state folder as the installed app. To test a source build without reading or changing your normal SoulsTracker state, start it with a separate data root.

Close every SoulsTracker window first, then run this from the repository root:

```powershell
$developmentDataRoot = Join-Path $env:TEMP "SoulsTracker-development"
$previousWebViewRoot = $env:WEBVIEW2_USER_DATA_FOLDER
try {
    $env:WEBVIEW2_USER_DATA_FOLDER = Join-Path $developmentDataRoot "AppearancePreview"
    dotnet run --project .\src\SoulsTracker.Desktop\SoulsTracker.Desktop.csproj -- --data-root $developmentDataRoot
} finally {
    $env:WEBVIEW2_USER_DATA_FOLDER = $previousWebViewRoot
}
```

The override must be an absolute folder path and cannot be the normal SoulsTracker data folder. It creates a separate database and local settings. Legacy-settings import is disabled in this mode so a development run does not inspect normal legacy state either.

The WebView environment variable keeps the embedded preview profile separate for this run. The data root does not redirect online services: use a fresh directory for local smoke tests, and use controlled test responses for hosted pairing and update checks.

To reset the development instance, close it and delete the folder chosen for `$developmentDataRoot`. Do not use `--data-root` for normal use or release builds; without it, SoulsTracker keeps its normal installed-app behavior.

## Silksong installer regression fixtures

The interrupted-upgrade cases need two unmodified, read-only inputs: the
`Silksong/Soulstracker.Silksong.dll` from the released v2.3.0 portable package,
and the pinned `silksong_modding-BepInExPack_Silksong-1.0.3.zip` (also available
as `loader.zip` in the plugin project's build reference cache). Set the input
paths and run the installer tests from the repository root:

```powershell
$env:SOULSTRACKER_TEST_SILKSONG_V230_PAYLOAD = 'C:\fixtures\v2.3.0\Silksong\Soulstracker.Silksong.dll'
$env:SOULSTRACKER_TEST_SILKSONG_LOADER_ZIP = 'C:\fixtures\loader.zip'
dotnet test tests/SoulsTracker.Infrastructure.Tests/SoulsTracker.Infrastructure.Tests.csproj -c Release --filter FullyQualifiedName~SilksongPluginInstallerTests
```

Without those inputs the released-payload cases are skipped. The tests use
temporary directories and do not launch or require the game.
