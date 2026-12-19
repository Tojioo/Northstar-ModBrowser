# Development

A few things to know if you want to help.

## What you need

- [Git](https://git-scm.com)
- [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows)
- [.NET SDK 10.0.405](https://dotnet.microsoft.com/download/dotnet/10.0) or newer
- [Visual Studio](https://visualstudio.microsoft.com/downloads/) or [Build Tools](https://visualstudio.microsoft.com/visual-cpp-build-tools/) with C++ ("Desktop development with C++" workload, the native plugin build needs it)

## Repo at a glance

| Folder | What's there |
|---|---|
| `mods/Tojioo.ModBrowser` | The Northstar mod: menu, catalog and request channel, written in Squirrel |
| `plugin` | The native plugin (`ModBrowserPlugin.cs`) and a console host for tests (`ReceiverHost.cs`) |
| `plugin/Core` | Receiver logic both of them share: requests, install, update, uninstall |
| `tests` | Test suite that runs against the console host |
| `tools` | Scripts to deploy the plugin into the game and to build the release package |
| `assets` | The package icon as SVG. The package build renders it to `icon.png` with Microsoft Edge |
| `docs/specs` | Design specs |
| `.local` | Not in the repo. Create it if you need a place for your own notes, plans and todo lists. Git ignores this folder |

## Building and trying it locally

1. Run [`tools\Enable-DevSetup.ps1`](tools/Enable-DevSetup.ps1) in PowerShell 7. It builds the plugin and copies it into `R2Northstar\plugins`, moves an installed ModBrowser release out of `R2Northstar\packages`, and links the repo's mod folder into `R2Northstar\mods`. It finds a Steam install by itself; for other installs, pass `-GameFolder "<path to Titanfall2>"`.
2. Start the game.

After changes:

- Squirrel scripts: "Reload Mods" in the game is enough. New `.menu` files need a game restart.
- Plugin: run [`tools\Deploy-Plugin.ps1`](tools/Deploy-Plugin.ps1) and restart the game. Northstar can't unload the plugin while the game runs.

[`tools\Disable-DevSetup.ps1`](tools/Disable-DevSetup.ps1) puts the game back: it removes the link and the dev plugin and moves the release back.

## Tests

[`tests\Test-Receiver.ps1`](tests/Test-Receiver.ps1) runs the receiver logic through the console host against a temporary game folder. It downloads real packages from Thunderstore, so it needs internet. `-Only 1-Status,2-Install` runs single case files.

The plugin's game-side code and the Squirrel UI only run inside the game, so check those there.

Squirrel scripts follow Northstar's format. The test workflow checks them with [sqformat](https://github.com/Bobbyperson/sqformat) 1.2.1, the version Northstar uses. Locally, `sqformat -dr mods` shows what would change and `sqformat -ir mods` fixes it.

## Branches and releases

- Branch off `dev` and open pull requests against `dev`. The tests run on every pull request and have to pass.
- Leave the version as it is. A release raises it in [`mod.json`](mods/Tojioo.ModBrowser/mod.json) when `dev` is merged into `main`, and the plugin build takes it from there. The release pipeline then builds the package with [`tools\Build-Package.ps1`](tools/Build-Package.ps1) and drafts the GitHub release.

## Debugging

- Add `-modbrowser-debug` to `ns_startup_args.txt` in the Titanfall 2 folder for detailed `[MODBROWSR]` lines in `R2Northstar\logs\nslog*.txt`. The NorthstarLauncher console window shows them live.
- Don't select text in that console window while testing. A selection pauses all console output, and Northstar with it. Press Esc to end it.
- The deploy script copies the PDB next to the DLL, so a native debugger such as Visual Studio can attach to `NorthstarLauncher.exe` with symbols.