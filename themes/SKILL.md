---
name: themes
description: Browse, preview, create, save, apply, inject or undo native Codex desktop color themes across Windows chats. Use for $themes, /themes requests delivered as chat text, Hearth palettes, animated ASCII torii and snowfall, or requests to change Codex itself. Exclude project UI styling and other apps.
---

Use the bundled scripts/themes.py with Python 3.11+ in Windows PowerShell. Resolve the script relative to this skill. Set $script to the absolute path of scripts\themes.py next to this SKILL.md. The default location is $HOME\.codex\skills\themes\scripts\themes.py. If CODEX_HOME is set, use its skills\themes directory. Run commands directly for the user's requested action. Changes affect every local Codex desktop chat for this user.

- Bare $themes or a request for the picker opens the searchable window with Start-Process pythonw -ArgumentList ('"{0}" picker' -f $script) -WindowStyle Normal. Quoting keeps paths with spaces intact. The user can preview, press Enter to apply, or undo.
- For recommendations or browsing in chat use python $script list [query] and python $script show ID. Use the exact slug from list. Show a relevant shortlist.
- For a requested switch use python $script apply ID. For restore use python $script undo. Verify with python $script status. Never overwrite a conflict.
- For a new palette, translate the description into a unique lowercase slug, choose a matching --base ID, and supply quoted hex colors. Save without --apply when the user only wants a draft. When asked to use, activate or inject the result, include --apply. Use --replace only for an intentional edit of an existing custom theme.
- Example in PowerShell

    python $script create ember-glass --base gruvbox-dark --surface '#171213' --ink '#FFEADC' --accent '#FF965A' --skill '#FFC576' --added '#8ED4AA' --removed '#FF8888' --contrast 55 --apply

Custom text must reach 4.5:1 contrast. --mode dark or light sets the appearance. --code selects a built-in syntax palette. Preserve fonts and unrelated settings. Reuse saved themes across chats. A successful status verifies the saved configuration. If the running desktop keeps old colors, tell the user to reopen Codex. Do not close active chats. For animated Japanese winter, use python $script apply yukimi-live. This combines Yukimi with an ASCII torii and snow. Use python $script animation off to keep the palette and hide the scene. Other palette selections stop the Yukimi animation. Undo while Yukimi Live is active first removes animation. Verify the animation field in status. The Hearth controller provides opacity and FPS sliders.
