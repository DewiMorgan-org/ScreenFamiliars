# ScreenFamiliars

A Windows desktop animation viewer for local Steam installations of Horny Villa, Slut Squad and Isekai Waifu Overlord. The game can be closed. This is a viewer for adults and can display explicit artwork. Open it somewhere private.

## Start

1. Download ScreenFamiliars.exe and its checksum from [Releases](https://github.com/DewiMorgan-org/ScreenFamiliars/releases). The preview is unsigned. Check the file with Get-FileHash or build from source.
2. Open the EXE. If the .NET 10 Desktop Runtime is missing, choose **Yes** to open Microsoft’s x64 installer download in your browser. Run that installer and reopen ScreenFamiliars.
3. Steam discovery is automatic. Use **Settings** to override folders or choose a save. Play and save first if a game has no local save. Click **Refresh** after unlocking a new character.
4. Filter by game and animation type. Search words in any order, including a localized name, the original asset name or a numeric ID. A star marks a favorite. Choose a model and clip, then **Float on desktop**.

Drag the visible art to move it. Scroll over it to resize, hold Shift while scrolling to change speed, or double-click to pause. Right-click to change the animation, replace, mirror, duplicate, lock or close a pet. **Control bar** adjusts all pets. **Layouts** saves groups. **Settings** controls fullscreen hiding, edge snapping, restoring the last layout and rotating favorites.

Use the tray icon to reopen the library, recover click-through or lost pets, or exit. Closing the library leaves the tray running. Ctrl+Alt+H hides or restores the pets when that shortcut is available. A game launcher may track the viewer as a child process. Launch independently before opening the game if necessary.

## Local data and integration

When using Villa Tools, open a Villa animation in its Gallery, then refresh the viewer to use the localized Gallery names. The mod stores visible model IDs and labels in the viewer's local `villa-names.tsv` cache. This file supplies titles only. Without it, names come from the asset manifest and can differ from the game.

Choose **Check for updates** from the tray or Settings to contact GitHub. A preview can update to newer previews or a stable release. Stable builds stay on the stable channel. The viewer verifies the download against GitHub’s SHA-256 digest and opens the folder under `%LOCALAPPDATA%\ScreenFamiliars\Updates`. Exit from the tray before replacing your executable. Downloads never run automatically.

The viewer reads installed bundles and local save metadata. It writes preferences and layout identifiers under %LOCALAPPDATA%\ScreenFamiliars. It does not write to the games or export artwork. Normal playback is offline. Binary models depend on an exact recognized local Spine runtime. A game update may require a viewer update. Use only your own trusted installations. Some texture formats, effects and multi-character portraits are unsupported. This is a separate renderer and does not reproduce every in-game effect.

- `--villa 1234` requests one Villa model by numeric ID. A running instance receives the request and updates the library filter for this launch.
- `--startup` restores a saved layout without opening the browser when restoration succeeds.

### Saved pets

Pets can straddle monitors, overlap the taskbar and hang off any edge. Resizing and reopening preserve that freedom. Use **Recover all pets** from the tray to bring lost pets back to the primary work area. To keep pets within one screen, enable **Keep each pet on one monitor** in Settings. You can then choose whether to snap to nearby edges or reserve space for the taskbar. Windows may bring the taskbar or Start menu forward while you use them.

Close a pet to remove it from the active layout, or turn off automatic restoration in Settings. Animation selectors appear only when there are multiple clips.

Changes to the layout are saved automatically to `%LOCALAPPDATA%\ScreenFamiliars\desktop.json`. The viewer imports the previous settings files on first use and leaves them in place. Positions, size, playback rate, model, clip, playback position, mirror, pause, always-on-top, lock and click-through state are stored for each instance. Windows virtual desktop placement is restored when the shell supports it and the desktop still exists. Use **Recover all pets** from the tray if a monitor or desktop goes away.

**Native render** uses the installed game's Spine runtime to calculate poses by default. If a pose looks wrong, try switching it in the library preview or by right-clicking a pet. You can compare the two renderers without closing the pet. The viewer remembers your choice for the model and saves each active pet's renderer in its layout. Binary models require the installed runtime, so their checkbox stays on. Both renderers fit the animation to its poses and redraw when zoom or display scaling changes, even while paused. The longest edge is capped at about 4,032 pixels. Actual detail depends on the game's texture sheets.

## Build and check

Use PowerShell 7 and the x64 .NET 10 SDK on Windows. To build the single EXE with the download prompt, install the Visual Studio C++ x64 build tools and a Windows SDK. For a development run without the launcher, use `dotnet run --project App`. No game files are needed to build. NuGet restores the pinned libraries in [Decoders.props](Decoders.props) for BC7 and single-level Unity Crunch DXT5 textures. The viewer decodes them locally. See **Settings → Licenses** or [third-party notices](THIRD-PARTY-NOTICES.txt) for their terms.

The viewer build generates its Windows and tray icon from the original vector drawing in `Icons/ScreenFamiliars.cs`. To create the multi-size icon separately, run `dotnet run --project Icons -- artifacts/ScreenFamiliars.ico`.

```powershell
dotnet run --project Tests -c Release
dotnet run --project Smoke -c Release
pwsh -File Build-Preview.ps1
```

The packaging script checks startup with a working runtime and two incomplete installations without opening the browser. Find the finished executable under `artifacts/preview5`. The launcher adapts the author's CC0 PaperFox startup code.

For a read-only numerical rendering check on a machine with the games installed, run `dotnet run --project Tests -c Release -- --local --all`. This examines installed bundles including locked models, reports counts and unsupported entries, and saves no frames. Omit --all for a sample.

### Comparing Horny Villa renderer sizes

Run these PowerShell commands from the repository on a machine with a Steam installation. The scan includes locked models. It outputs numbers and category labels only, without saving artwork. The CSV goes under the ignored test output directory.

```powershell
dotnet build Tests -c Release
dotnet Tests/bin/Release/net10.0-windows/Tests.dll --local --compare-villa > Tests/bin/villa-sizes.csv
```

Each row identifies a category, ID, model and clip. Model and clip numbers start at one, with clips sorted by name. The test forces each renderer separately at 100% desktop scale. It samples the same 16 timestamps across the native clip duration. Width and height measure the bounding box of pixels with alpha at least 16 out of 255. The pixel count measures the area actually painted. These three columns report medians. Edges and Blank count frames touching a border or showing no visible pixels.

The test flags a frame when either width or height differs by a factor of at least 1.20, or painted area by at least 1.35. A `size` difference lasts for at least eight samples. A `transient` difference lasts for fewer. An `edge` result warrants checking for cropping. Binary models have only native readings. A `local-error` means a JSON model failed to load locally. Check the console for details. The diagnostic exits with code 1 for findings and 0 when every row is `ok` or `native-only`. A similar size alone cannot confirm matching poses.

## Windows publisher verification

You can compare `Get-FileHash .\ScreenFamiliars.exe` with the SHA-256 in the release. This checks that the file matches the published build. It does not establish publisher identity. A self-signed certificate is only trusted where its issuer is already trusted. Keep Windows security checks enabled.

For a future signed release, compare two clean **unsigned** builds first. Authenticode-sign and timestamp the final executable with a publicly trusted identity. Check the publisher and timestamp with `signtool verify /pa /v ScreenFamiliars.exe`, then test that exact file. Generate the release checksum and any installer pins **after** signing. Never re-sign a published version in place. Each installer needs its own signature.

[Microsoft’s SmartScreen guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation) explains why new builds may still show warnings. [Artifact Signing](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart) offers managed public signing in supported regions.

## License

Original contributions are dedicated under [CC0 1.0 Universal](LICENSE) (SPDX CC0-1.0). The software renderer builds on the author's CC0 Persona Desktop work. Game content, trademarks, .NET and third-party runtimes remain the property of their respective owners and are outside this dedication. No game assets or game libraries are distributed here. Unofficial project.
