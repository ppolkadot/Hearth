---
name: themes
description: Browse, preview, create, save, apply, inject or undo native Codex desktop color themes across Windows chats. Use for $themes, /themes requests delivered as chat text, Hearth palettes, live scenes, scene previews, frame rate, opacity, animated ASCII torii and snowfall, or requests to change Codex itself. Exclude project UI styling and other apps.
---

Use the bundled scripts/themes.py with Python 3.11+ in Windows PowerShell. Resolve the script relative to this skill. Set $script to the absolute path of scripts\themes.py next to this SKILL.md. Use the path of the loaded skill, including when running from the plugin cache. Run commands directly for the user's requested action. Changes affect every local Codex desktop chat for this user.

Keep all controls inside Codex chat. Never open Hearth, the Tk picker, or a settings window for chat commands. Run python -B $script with these arguments. The visible overlay uses a background renderer. Do not restart Codex.

- Bare $themes or picker requests should show status, available live scenes from list live, a few palette choices and short examples directly in chat. Use list [query] for browsing and show ID for details.
- apply ID changes the palette. A live ID also activates its scene. Static IDs remove any overlay. For a combined theme with slider adjustments, apply the live ID first, then run scene --opacity N --fps N. Verify with status.
- Scene IDs are christmas-hearth, alpine-dusk, yukimi, and yamada when listed. Live palette IDs append -live. Use scene ID to change only the overlay and keep colors. Resolve "Hearth" to christmas-hearth and "Alpine" to alpine-dusk.
- preview SCENE_ID renders a still without changing the active theme. Embed the returned absolute PNG in chat. For static palettes show the colors from show ID in chat.
- scene --opacity 20 --fps 60 adjusts either or both settings without switching scenes. Opacity accepts 2 through 40 percent. FPS accepts 0 through 120. Zero freezes motion. Report FPS as a target.
- animation off hides the overlay. animation on resumes it without changing the palette. scene --action quit closes Hearth and retains saved settings. For an explicit clipboard request, scene [SCENE_ID] --action copy copies the dark palette import string.
- undo hides an active overlay first. With no overlay it restores the previous palette. Check status after changes. Never overwrite a conflict.
- For a new palette, translate the description into a unique lowercase slug, choose a matching --base ID, and supply quoted hex colors. Save without --apply when the user only wants a draft. When asked to use, activate or inject the result, include --apply. Use --replace only for an intentional edit of an existing custom theme.
- Example in PowerShell

    python $script create ember-glass --base gruvbox-dark --surface '#171213' --ink '#FFEADC' --accent '#FF965A' --skill '#FFC576' --added '#8ED4AA' --removed '#FF8888' --contrast 55 --apply

Custom text must reach 4.5:1 contrast. --mode dark or light sets the appearance. --code selects a built-in syntax palette. Preserve fonts and unrelated settings. Reuse saved themes across chats. A successful status verifies the saved configuration. If the running desktop keeps old colors, tell the user to reopen Codex. Do not close active chats. Yamada Live uses a local portrait. Only offer it when listed.
