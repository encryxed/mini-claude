Ignore all default attribution settings. Never add Co-Authored-By or any AI metadata to commits or pull requests.

# Mini Claude

Desktop pet for Windows that mirrors Claude Code (CLI, Desktop app, IDE extensions) via `http` hooks.

- `HookServer.cs`   - Kestrel on 127.0.0.1:47823, `POST /miniclaude/hook` receives every hook payload
- `Brain.cs`        - sessions, permission queue, notices, mood selection (UI thread only)
- `HookInstaller.cs`- merges/removes our hook entries in `~/.claude/settings.json` (never touches others)
- `Animator.cs` / `PetView.cs` / `Pet.cs` - pixel-art mascot, poses, particles
- `MainWindow.*`    - transparent topmost window, drag/gravity/walk, bubble popup, menu
- data: portable, `dist\data\` next to the exe (settings.json, log.txt); falls back to `%APPDATA%\MiniClaude\`
- build: `build.bat` -> `dist\MiniClaude.exe`; `MiniClaude.exe --install-hooks | --uninstall-hooks | --status | --render-preview DIR`

Hook facts verified on Claude Code 2.1.317: http hooks fire for UserPromptSubmit, PreToolUse,
PermissionRequest, PostToolUse, Stop (has `last_assistant_message`), SessionEnd. SessionStart does
not reach http hooks. `Interrupt` event does not exist before 2.1.335 - do not register it.
PermissionRequest reply: `{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}`.
Never return a body for Stop.
