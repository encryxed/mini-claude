# Mini Claude

A tiny pixel Claude that hangs out on your desktop and keeps an eye on Claude Code for you.

![moods](docs/moods.png)

## What it does

**Tells you when Claude is done.** It jumps around and shows a bubble with Claude's last message. Click the bubble to jump back to that window.

**Lets you approve stuff right from the pet.** When Claude wants to run a command or edit a file or use an MCP tool you get a little card with Allow, Always allow and Deny. Claude's own prompt still shows up too so you can answer in either one. If you ignore the card it hands the question back to Claude after a bit.

**Auto accept if you want.** Pick ask me, auto accept MCP only, auto accept everything or off. Questions and plan approvals always come to you.

**Has moods.** 17 of them. It gets bored, sleepy, excited, angry, dizzy and more. When it's chilling it dances and stretches and sneezes.

**Moves around.** Drag it to any monitor. It drops onto the taskbar and wanders around and paces while Claude thinks. Shake it and it gets dizzy.

Works with Claude Code in the terminal, the desktop app and IDE extensions.

## Install

1. Grab `MiniClaude.zip` from [Releases](https://github.com/encryxed/mini-claude/releases/latest) and unzip it anywhere.
2. Run `MiniClaude.exe` and click the "Not connected" bubble to hook it up to Claude Code.

You need Windows 10 or 11 and Claude Code 2.1.317 or newer. If it won't open you're missing .NET 10, so grab the Desktop Runtime and the ASP.NET Core Runtime from [here](https://dotnet.microsoft.com/download/dotnet/10.0).

Windows might warn you about an unknown publisher since the exe isn't signed. Hit More info and then Run anyway.

Right click the pet or the tray icon for settings.

## Build it yourself

Run `build.bat` and the exe shows up in `dist`.

```
MiniClaude.exe --install-hooks     hook it up to Claude Code
MiniClaude.exe --uninstall-hooks   unhook it
MiniClaude.exe --status            check if it's hooked up
MiniClaude.exe --render-preview D  save every mood as a PNG in folder D
```

## How it works

It runs a small server on `127.0.0.1:47823` and adds Claude Code [http hooks](https://code.claude.com/docs/en/hooks) that ping it. Only your own PC can reach it and browsers get blocked.

Your other hooks and settings stay as they are. The first time it changes anything it saves a backup at `settings.json.miniclaude-original`. If the pet isn't running Claude just works like normal.

Settings and a log live in a `data` folder next to the exe.

## License

Mini Claude is source-available under the PolyForm Noncommercial License 1.0.0.
You can use it, read the code, and change it for personal or other noncommercial
use. You can't sell it or use it commercially. See LICENSE.
