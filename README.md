# Hearth

Animated, click-through themes for Codex on Windows. Yukimi Live draws a snow-covered ASCII torii, lanterns and a moonlit mountain. Hearth also includes two pixel-art scenes, three scenes for pictures of your own, and a searchable palette library.

![Yukimi Live preview](Yukimi-Live.gif)

**[Install the Codex plugin](#codex-plugin-for-windows)** for chat controls without a controller window. Choose the standalone app below if you prefer sliders.

## Run on Windows x64

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for Windows x64.
2. Download the standalone `Hearth-v*-win-x64.zip` from [Releases](https://github.com/ppolkadot/Hearth/releases). Extract it into `$HOME\Hearth` so that `release\Hearth.exe` sits inside that folder. Tagged CI builds also appear as workflow artifacts; maintainers can attach a reviewed artifact to a GitHub Release.
3. Open Codex, launch Hearth, choose a scene and press **Apply to Codex**. Reopen Hearth from the taskbar to adjust opacity and frame rate. Zero FPS freezes the scene.
4. Click **Restore overlay** or close Hearth to remove the animation.

Hearth tracks the most recently focused main window of Codex. Menus, helpers and chats in smaller windows of their own do not take the scene away from it. The scene stays above that window when you work on another display. Other apps can cover the scene normally. Minimizing Codex hides it. Compact windows emphasize the gate. Hearth checks coverage every half second and pauses the overlay when opaque windows cover Codex completely. The controller preview runs independently.

If no Codex window is open, the controller stays open and says that it is waiting. The overlay appears when a Codex window opens.

Hearth stops drawing while the session is locked or the display is off. During battery saver, or when Windows animation effects are off, it shows a still image. Clear **Hold still during battery saver or when Windows animations are off** to keep the scene moving.

Each scene starts at 120 FPS and with its own opacity: 16% for Hearth and Alpine Dusk, 27% for Yukimi, 23% for Yamada, 24% for Noël and 22% for Autumn. Yamada, Noël and Autumn need a local picture and appear only when it exists. In chat, each of them also needs a saved palette with the name `yamada`, `noel` or `autumn`.

After you change a slider, that value stays when you switch scenes and when you update Hearth. Opacity and frame rate are separate here: changing one of them leaves the other with the scene. An update never changes a frame rate that was already saved. Versions before 0.2.1 did not record whether you chose it, so a saved 60 FPS stays at 60. For 120 FPS, move the slider or use the `full` preset.

Hearth sometimes draws more slowly than the slider says, without changing it. While only the controller preview is visible, it draws at most 30 FPS. While the graphics card cannot draw Yamada, Noël or Autumn and the processor has to, it draws at most 60 FPS. The second limit does not apply to a frame rate that you chose, for example with the `full` preset.

The renderer uses a separate transparent window. It can appear in screen recordings and tint content. Hearth checks the Store package path ending in `OpenAI.Codex_*\app\ChatGPT.exe`. Other windows from the same package can match. No debug port, package changes or startup task are required. The target is up to 120 FPS. Actual rates depend on Windows scheduling, visibility, GPU and display. The GIF is a 10 FPS preview.

## Verify a Windows download

The Windows executable is unsigned. The initial v0.1.0 release lists its checksum in the release notes. New builds include a SHA-256 file and an unsigned `.zip.provenance.json` file for both archives. Verify the archive hash in PowerShell:

```powershell
$zip = Get-Item .\Hearth-v*-win-x64.zip | Select-Object -First 1
$expected = ((Get-Content "$($zip.FullName).sha256" -Raw).Trim() -split '\s+')[0]
$actual = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash
if ($actual -ine $expected) { throw 'SHA-256 mismatch.' }
```

Check the provenance file for the matching tag, source commit, runner image and toolchain versions. It also lists the SHA-256 of every file in the archive, and where the native library `HearthSurface.dll` comes from. `kind` is `release` only for a build from a tag. A build for a check has `check` there, and `-check.` with a number in its version, its file names and the version that `$themes status` shows. The checksum and provenance files are not signed attestations. They help verify archive integrity and identify the build inputs when obtained with the archive.

## Codex plugin for Windows

Download the [v0.2.0 marketplace ZIP](https://github.com/ppolkadot/Hearth/releases/download/v0.2.0/hearth-marketplace-0.2.0.zip) and extract it to a permanent directory. From that directory run the following commands in PowerShell with a Codex CLI that supports local marketplaces.

~~~powershell
codex plugin marketplace add .
codex plugin add hearth@hearth-local
~~~

Start a new chat and try `$hearth:themes preview yukimi` or `$hearth:themes apply yukimi-live`. Python 3.11+ and the .NET 10 Desktop Runtime for Windows x64 must be installed. The package contains the renderer, palette catalog, and chat skill. It uses the same user settings as the standalone skill. The pictures for Yamada, Noël and Autumn are local and excluded from the package.

Before uninstalling, ask $hearth:themes to quit the renderer. Run codex plugin remove hearth@hearth-local to uninstall. This keeps saved palettes and Codex appearance settings.

To build the plugin, publish the Windows app into release as described below, then run python -B build_plugin.py. This needs git and a checkout without changes: the app must have the version in plugin/plugin.json and must be built from the commit that is checked out. The marketplace directory, ZIP, checksum and provenance file appear under dist. An existing package stays unchanged if the build fails. If Windows also blocks putting an old file back, the error names the folder that keeps it.

## Standalone chat controls

Install Python 3.11 or newer. Chat controls run the renderer in the background without opening the Hearth window. From the extracted Hearth directory, run this in PowerShell. The commands stop if a themes skill already exists.

```powershell
$root = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $HOME '.codex' }
$dest = Join-Path $root 'skills\themes'
if (Test-Path $dest) { throw 'A themes skill already exists. Back it up before replacing it.' }
New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
Copy-Item .\themes $dest -Recurse
```

Start a new Codex chat and try any of these prompts.

- `$themes` shows choices in chat.
- `$themes apply yukimi-live` applies the palette and starts the overlay. Until you change them, it uses 27% opacity and a 120 FPS target.
- $themes preview alpine-dusk shows a still in chat.
- $themes scene christmas-hearth changes the overlay while preserving colors.
- $themes scene --opacity 18 --fps 60 sets opacity (2–40%) and target FPS (0–120).
- $themes scene --preset efficiency sets 60 FPS. The full preset sets 120 FPS.
- $themes scene --motion always keeps the scene moving during battery saver and with Windows animations off. Use auto to go back.
- $themes status reports the palette and what the overlay does: off, waiting, covered, paused, frozen or live, with the pause reason, whether the graphics card or the processor draws, and the requested, active and measured frame rate.
- $themes animation on resumes the current scene.
- $themes scene --action quit closes the background renderer.
- `$themes animation off` keeps the colors and stops the scene.
- `$themes create and apply an indigo theme with copper accents` saves a custom palette.
- `$themes undo` removes the live scene first, then restores previous palette changes on subsequent calls.
- `$themes undo --palette` restores the colors and leaves the scene alone. It works when Hearth does not respond.
- `$themes undo --skip-conflicts` restores only settings that nobody changed since. It never overwrites newer values.

The skill edits desktop color settings in the local Codex config. It saves custom palettes and up to 50 undo entries under `hearth-themes` in the Codex home directory. It refuses to undo over conflicting edits. Theme commands run one at a time. A second one waits up to 20 seconds, then reports that Hearth is busy. Reopen Codex if the palette stays cached. Hearth itself stores sliders and scene selection under `%LOCALAPPDATA%\Hearth`.

## Build and test

Clone into `$HOME\Hearth` for chat integration. Install the .NET 10 SDK and Visual Studio C++ x64 build tools with a Windows SDK. Run from the repository root.

```powershell
.\build-native.cmd
dotnet publish -c Release -r win-x64 --self-contained false -o release
dotnet run --project tests\Hearth.Checks -c Release
dotnet run --project tests\Hearth.Tests -c Release -- drawing
dotnet run --project tests\Hearth.Tests -c Release -- pixels
python -B test_themes.py
python -B test_control.py
python -B test_packaging.py
dotnet .\release\Hearth.dll --verify-render-gate
dotnet .\release\Hearth.dll --benchmark --duration-seconds 5 --output .\benchmark.json
Get-Content .\benchmark.json
```

The tests use temporary folders and private pipe names. They do not reach an installed Hearth or your Codex settings. To run the app or `themes.py` the same way, set `HEARTH_TEST_ROOT` to an absolute path of an empty folder. In that mode Hearth ignores real Codex windows.

`Hearth.Checks` has no WPF and cannot open a window. `drawing` uses WPF for pictures and for the layout of the controller, and shows no window. It also measures how long WPF takes for the overlay of Hearth and Alpine Dusk without a graphics card, so run it while the PC is not busy. The overlay itself has tests that open real windows:

```powershell
dotnet run --project tests\Hearth.Tests -c Release -- windows --stop $env:TEMP\stop-hearth-tests
```

These windows are far outside of every display. Programs that change how windows look, such as the animation mods of Windhawk, can still draw on a display while they run. Create the stop file to end the run at once. If the run does not finish, it creates that file itself, and nothing starts again until you delete it.

The `pixels` run compares the GPU versions of Yukimi, Yamada, Noël and Autumn with their C# references and needs a graphics device. See [rendering checks](RENDERING.md#scenes-on-the-gpu) for PCs without one.

The native library draws Yukimi, Yamada, Noël and Autumn on the GPU and shows them through DirectComposition. Without that library, or after a graphics failure, Hearth uses WPF. The headless benchmark runs nine cases: visible scene rendering, covered idle gating and minimized idle gating at 30, 60 and 120 FPS. It records process CPU time and rendered frames without opening a desktop window or changing settings. GPU fields are null because this harness cannot measure physical GPU load, DWM composition, monitor refresh or interaction with a real Codex window. Use `--render` followed by `python render_loop.py` with Pillow installed to regenerate the GIF.

See [rendering checks and local measurements](RENDERING.md) for benchmark scope and results.

## License and credits

Hearth’s original code and artwork use the [MIT License](LICENSE). See [third-party notices](NOTICE.md).

The library adapts RGB palettes from [claude-themes](https://github.com/matcra587/claude-themes). See [sources](themes/assets/SOURCE.md) and [family licenses](themes/assets/licenses). The skill bundles [tomlkit 0.13.3](themes/scripts/vendor/LICENSE-tomlkit.txt).
