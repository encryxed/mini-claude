# Mini Claude

A tiny pixel Claude that lives on your Windows desktop and keeps an eye on Claude Code for you.

![moods](docs/moods.png)

- **Tells you when Claude is done**: it jumps, throws confetti and shows a bubble with the start of Claude's last message. Click the bubble to jump to that Claude window.
- **Lets you answer permission requests from the pet**: when Claude wants to run a command, edit a file or use an MCP tool, a card pops up with **Allow / Always allow / Deny**. Claude's own prompt stays up too, so you can answer in either place. If you ignore the card, it hands back to Claude after a timeout you choose.
- **Permission modes**: ask me, auto-accept MCP tools only, auto-accept everything (asks you to confirm first), or off. Questions and plan approvals from Claude always come to you.
- **Has feelings**: idle, bored, sleepy, thinking, working, alert, question, happy, excited, angry, sad, oops, love, dizzy, dragged, falling, wave. It also does random idle tricks (dance, stretch, yawn, sneeze, hop...).
- **Moves around**: drag it anywhere across all your monitors. It falls onto the taskbar, wanders, runs, and paces while Claude thinks. Shake it while dragging and it gets dizzy.
- Works with Claude Code in the terminal, the Claude desktop app and IDE extensions, since they all read the same `~/.claude/settings.json` hooks.

## Requirements

- Windows 10/11
- [.NET 10 Desktop Runtime and ASP.NET Core Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- Claude Code 2.1.317 or newer

## Build

```bat
build.bat
```

This produces `dist\MiniClaude.exe`. Run it; the first time, click the "Not connected" bubble (or right-click the pet, then **Connect to Claude Code**) to add the hooks.

Command line:

```
MiniClaude.exe --install-hooks     add the hooks to ~/.claude/settings.json
MiniClaude.exe --uninstall-hooks   remove only Mini Claude's hooks
MiniClaude.exe --status            show whether the hooks are installed
MiniClaude.exe --render-preview D  render every mood to PNGs in folder D
```

## How it works

Mini Claude runs a small HTTP server on `127.0.0.1:47823` (loopback only; requests from browsers are rejected). Installing adds Claude Code [`http` hooks](https://code.claude.com/docs/en/hooks) for `UserPromptSubmit`, `PreToolUse`, `PermissionRequest`, `PostToolUse`, `PostToolUseFailure`, `Notification`, `Stop`, `StopFailure` and `SessionEnd` that post to it.

- Your existing hooks and settings are left untouched. A backup is saved as `settings.json.miniclaude-original` before the first change.
- When the pet isn't running, Claude simply carries on as normal.
- Settings and a log are kept in a `data` folder next to the exe.

Right-click the pet or the tray icon for options: permission mode, hand-back timeout, size, always on top, gravity, walking, sounds, start with Windows.
