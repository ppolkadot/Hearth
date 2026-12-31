---
name: themes
description: Browse, preview, create, save, apply, or undo Codex desktop color palettes and Hearth live background scenes on Windows. Use for $themes, $hearth:themes, /themes requests in chat, Codex desktop color themes, Hearth live overlays (Yukimi ASCII torii, Christmas Hearth, Alpine Dusk, Yamada, Noel, Autumn), scene previews, or overlay opacity/FPS/motion controls. Exclude project UI styling, non-theme Codex settings, and other apps.
---

Use the bundled `scripts/themes.py` with Python 3.11+ in Windows PowerShell. Set `$script` to the absolute path of `scripts\themes.py` next to this `SKILL.md` (including from the plugin cache). Run `python -B $script ...` directly for the user's requested action. Changes affect every local Codex desktop chat for this user.

Commands read/write user settings under `CODEX_HOME` (`~/.codex`), write previews under `%LOCALAPPDATA%\Hearth`, and access the `Hearth.Codex.Controls.v1` named pipe. Inside a workspace sandbox, request outside-workspace approval before running mutating, preview, or renderer commands. Keep controls inside chat; never open the Hearth window or restart Codex.

- Bare `$themes` / `$hearth:themes` or picker requests: run `status` and `list live`, then show current state, available live scenes, and a few palettes in chat. Use `list [query]` and `show ID` to browse.
- `apply ID` sets the palette (`-live` IDs also start the scene; static IDs stop any active overlay). Combine with `scene` flags afterward if custom sliders are requested, then verify with `status`.
- Scene IDs: `christmas-hearth` ("Hearth"), `alpine-dusk` ("Alpine"), `yukimi`, and, only when listed, `yamada`, `noel` and `autumn`. These three are listed when their local picture exists and a custom palette with the same ID is saved (`create`). `scene SCENE_ID` changes only the overlay. `preview SCENE_ID` renders an opaque PNG still; embed its absolute path in chat.
- `scene [--opacity 2..40] [--fps 0..120 | --preset efficiency|full] [--motion auto|always]` tunes the overlay (`efficiency`=60 FPS, `full`=120 FPS, `0` freezes motion; `motion auto` pauses motion on battery saver or Windows reduced-motion, `always` overrides).
- `animation off` hides the overlay; `animation on` resumes it; `scene --action quit` closes Hearth; `scene [SCENE_ID] --action copy` copies the dark import string.
- With an active overlay, `undo` only stops it. Run `undo` again to restore the previous palette. `undo --palette` restores colors while leaving the overlay alone. Never overwrite external conflicts automatically; use `undo --skip-conflicts` only on explicit user request (keeps modified fields and any altered chrome color group intact).
- `renderer` in `status` reports `state` (`off`, `waiting` when no Codex window is visible, `covered` behind opaque windows, `paused`, `frozen` at 0 FPS, `live`) and `pause` (`null`, `locked`, `display-off`, `battery-saver`, `reduced-motion`). `renderer` is `null` when Hearth is not running. `renderer.error` means it did not answer; the palette part of `status` is still correct.
- Frame rates in `renderer` are about the overlay: `fps` is the requested rate (`fpsSource`: `chosen` or `automatic`), `activeFps` the rate in force now (0 while nothing moves), `renderedFps` the measured drawing rate, `submittedFps` the frames that the native surface took. `null` means not measured yet. `drawnBy` is `gpu` or `cpu`, also when `backend` is `native`, and `fallback` says why the GPU does not draw. `displayHz` is the refresh rate of the Windows display mode, or `null` when unknown. Never present any of them as frames that the display showed. While `drawnBy` is `cpu`, an automatic 120 becomes 60 for `yamada`, `noel` and `autumn`; `--fps 120` or `--preset full` overrides that. If `note` reports an older renderer, advise restarting Hearth.
- Custom palettes need a lowercase slug, `--base ID`, quoted `#RRGGBB` colors, and `>= 4.5:1` text contrast (or the unchanged `ink`/`surface` pair of `--base`). Add `--apply` to activate, `--replace` only for intentional edits:

    python -B $script create ember-glass --base gruvbox-dark --surface '#171213' --ink '#FFEADC' --accent '#FF965A' --skill '#FFC576' --added '#8ED4AA' --removed '#FF8888' --contrast 55 --apply

Preserve fonts and unrelated settings. If Codex keeps cached colors, tell the user to reopen Codex without closing active chats.
